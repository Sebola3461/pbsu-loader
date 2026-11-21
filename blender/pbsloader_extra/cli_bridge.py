import os
import re
import subprocess
import sys
from pathlib import Path

from . import preferences
from .report import IssueList, parse_cli_line

BUILD_TIMEOUT_SECONDS = 600
CHECK_TIMEOUT_SECONDS = 15
INFO_PREFIXES = ("Gerado em", "Rodas ", "Nada gerado")
_REPO_CLI = Path(__file__).resolve().parents[2] / "ExtraCli" / "bin" / "Release" / "net8.0" / "extra.exe"


def find_cli():
    configured = preferences.get().extra_cli_path
    candidates = [bpy_path(configured), os.environ.get("PBSX_EXTRA_CLI", ""), str(_REPO_CLI)]
    return next((c for c in candidates if c and os.path.isfile(c)), None)


def bpy_path(path):
    if not path:
        return ""
    import bpy
    return bpy.path.abspath(path)


def build(folder):
    issues, info = IssueList(), []
    cli = find_cli()
    if cli is None:
        issues.error("extra", "não achei o extra.exe",
                     "Aponte o caminho nas preferências do plugin ou defina PBSX_EXTRA_CLI (ExtraCli/bin/Release/net8.0/extra.exe).")
        return 2, issues, info
    flags = subprocess.CREATE_NO_WINDOW if sys.platform == "win32" else 0
    try:
        done = subprocess.run([cli, "build", folder], capture_output=True, timeout=BUILD_TIMEOUT_SECONDS,
                              creationflags=flags, cwd=os.path.dirname(cli))
    except (OSError, subprocess.TimeoutExpired) as error:
        issues.error("extra", f"o extra build não rodou: {error}")
        return 2, issues, info
    for line in done.stdout.decode("utf-8", errors="replace").splitlines():
        parsed = parse_cli_line(line)
        if parsed:
            issues.append(parsed)
        elif line.startswith(INFO_PREFIXES):
            info.append(line)
    if done.returncode not in (0, 1) and done.stderr:
        issues.error("extra", done.stderr.decode("utf-8", errors="replace").strip()[:500])
    return done.returncode, issues, info


_CHECK_CACHE = {}


def check_expression(text, tipo=None):
    """Com cache por (CLI, texto, tipo): cada chamada abre um processo .NET, e o Validar confere dezenas de expressões."""
    cli = find_cli()
    key = (cli, os.path.getmtime(cli) if cli else 0, text, tipo)
    if key not in _CHECK_CACHE:
        _CHECK_CACHE[key] = _check_expression_uncached(cli, text, tipo)
    return _CHECK_CACHE[key]


def _check_expression_uncached(cli, text, tipo):
    """Pergunta ao extra check-expr se a expressão é válida (gramática única, do Ferrolho).
    Devolve (True, tipo) se ok, (False, "coluna N: mensagem") se inválida, ou None quando não há CLI ou ele não tem o comando."""
    if cli is None:
        return None
    command = [cli, "check-expr", text] + (["--tipo", tipo] if tipo else [])
    flags = subprocess.CREATE_NO_WINDOW if sys.platform == "win32" else 0
    try:
        done = subprocess.run(command, capture_output=True, timeout=CHECK_TIMEOUT_SECONDS, creationflags=flags, cwd=os.path.dirname(cli))
    except (OSError, subprocess.TimeoutExpired):
        return None
    out = done.stdout.decode("utf-8", errors="replace").strip()
    if out.startswith("extra —"):   # o CLI antigo imprime o uso quando não conhece o comando
        return None
    if done.returncode == 0 and out.lower().startswith("ok"):
        return True, out[2:].strip()
    return False, re.sub(r"^erro\s*", "", out.splitlines()[0]) if out else "coluna ?: expressão inválida"


BATCH_TIMEOUT_SECONDS = 60
_WHITESPACE = ("\n", "\t", "\r")


def check_expressions(items):
    """Confere várias expressões numa chamada só (extra check-expr --stdin). items: [(texto, tipo)].
    Devolve uma resposta por item, no formato de check_expression; None onde não deu para conferir."""
    cli = find_cli()
    if cli is None:
        return [None] * len(items)
    stamp = os.path.getmtime(cli)
    answers, pending = {}, []
    for text, tipo in items:
        key = (cli, stamp, text, tipo)
        if key in _CHECK_CACHE:
            answers[(text, tipo)] = _CHECK_CACHE[key]
        elif not any(c in text for c in _WHITESPACE) and (text, tipo) not in pending:
            pending.append((text, tipo))
    if pending:
        batch = _run_batch(cli, pending)
        for item, answer in zip(pending, batch if batch is not None else [None] * len(pending)):
            answers[item] = answer
            _CHECK_CACHE[(cli, stamp, item[0], item[1])] = answer
    return [answers[item] if item in answers else check_expression(*item) for item in items]


def _run_batch(cli, pending):
    flags = subprocess.CREATE_NO_WINDOW if sys.platform == "win32" else 0
    stdin = "".join(f"{tipo}\t{text}\n" if tipo else f"{text}\n" for text, tipo in pending)
    try:
        done = subprocess.run([cli, "check-expr", "--stdin"], input=stdin.encode("utf-8"), capture_output=True,
                              timeout=BATCH_TIMEOUT_SECONDS, creationflags=flags, cwd=os.path.dirname(cli))
    except (OSError, subprocess.TimeoutExpired):
        return None
    lines = done.stdout.decode("utf-8", errors="replace").splitlines()
    if len(lines) < len(pending) or lines[0].startswith("extra —"):
        return None
    return [_parse_answer(line) for line in lines[:len(pending)]]


def _parse_answer(line):
    line = line.strip()
    if line.lower().startswith("ok"):
        return True, line[2:].strip()
    return False, re.sub(r"^erro\s*", "", line) or "coluna ?: expressão inválida"
