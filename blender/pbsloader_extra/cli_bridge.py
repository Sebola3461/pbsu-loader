import os
import subprocess
import sys
from pathlib import Path

from . import preferences
from .report import IssueList, parse_cli_line

BUILD_TIMEOUT_SECONDS = 600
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
