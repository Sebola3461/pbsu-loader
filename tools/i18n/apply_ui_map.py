"""Como apply_map.py, mais literais interpolados.

MAP = {arquivo: [(literal, chave, en, es), ...]}: literal como está no fonte (com escapes C#).
Se o literal começa com '$', é o miolo de um $"..." : cada {expr} ou {expr:fmt} vira argumento de UiText.Format.
CODE = [(arquivo, antes, depois)], ROWS = [(chave, pt, en, es)].
"""
import importlib.util
import os
import re
import sys

root, tsv, map_path, section = sys.argv[1:5]
spec = importlib.util.spec_from_file_location("m", map_path)
m = importlib.util.module_from_spec(spec)
spec.loader.exec_module(m)

USING = "using PBSLoaderCommonInterface.Localization;"
keys, key_by_pt = set(), {}
for l in open(tsv, encoding="utf-8"):
    c = l.rstrip("\n").split("\t")
    if l.startswith("#") or len(c) < 2:
        continue
    keys.add(c[0])
    key_by_pt.setdefault(c[1].strip(), c[0])
rows, total = [], 0
PH = re.compile(r"\{(\d+)(?::[^}]*)?\}")


def esc(s):
    return s.replace("\\", "\\\\").replace("\t", "\\t").replace("\n", "\\n")


def cs_unescape(s):
    return s.replace('\\"', '"').replace("\\n", "\n").replace("\\t", "\t").replace("\\\\", "\\")


def resolve_key(key, pt):
    return key_by_pt.get(esc(pt).strip(), key)


def add_row(key, pt, en, es):
    want = sorted(set(PH.findall(pt)))
    for lang, t in (("en", en), ("es", es)):
        if sorted(set(PH.findall(t))) != want:
            sys.exit(f"{key}: marcadores de {lang} diferentes do pt: {t!r} x {pt!r}")
    if key not in keys:
        rows.append("\t".join([key, esc(pt), "", esc(en), esc(es)]))
        keys.add(key)
        key_by_pt.setdefault(esc(pt).strip(), key)


def split_interp(body):
    """Devolve (padrão com {i}, [expr]) do miolo de um $"..."."""
    out, args, i = [], [], 0
    while i < len(body):
        c = body[i]
        if c == "{" and body.startswith("{{", i):
            out.append("{{"); i += 2; continue
        if c == "}" and body.startswith("}}", i):
            out.append("}}"); i += 2; continue
        if c == "{":
            depth, j = 1, i + 1
            while depth:
                if body[j] == "{": depth += 1
                elif body[j] == "}": depth -= 1
                elif body[j] == '"': sys.exit(f"buraco com aspas, use CODE: {body}")
                j += 1
            hole = body[i + 1:j - 1]
            fmt = ""
            mm = re.match(r"^(.*?)(:[^:?()]*)$", hole)
            if mm and "?" not in hole:
                hole, fmt = mm.group(1), mm.group(2)
            out.append("{" + str(len(args)) + fmt + "}")
            args.append(hole.strip())
            i = j
            continue
        out.append(c); i += 1
    return "".join(out), args


files = set(getattr(m, "MAP", {})) | {c[0] for c in getattr(m, "CODE", [])}
for f in sorted(files):
    p = os.path.join(root, f)
    s = open(p, encoding="utf-8-sig").read()
    for before, after in [(b, a) for (ff, b, a) in getattr(m, "CODE", []) if ff == f]:
        if s.count(before) != 1:
            sys.exit(f"{f}: trecho não único ({s.count(before)}): {before[:70]}")
        s = s.replace(before, after)
    for lit, key, en, es in m.MAP.get(f, []):
        if lit.startswith("$"):
            body = lit[1:]
            pattern, args = split_interp(body)
            src = '$"' + body + '"'
            n = s.count(src)
            if n == 0:
                sys.exit(f"{f}: interpolado não encontrado: {body}")
            pt = cs_unescape(pattern)
            key = resolve_key(key, pt)
            s = s.replace(src, f'UiText.Format("{key}", ' + ", ".join(args) + ")" if args else f'UiText.Get("{key}")')
        else:
            pt = cs_unescape(lit)
            key = resolve_key(key, pt)
            pat = re.compile(r'(?<![$@\w])' + re.escape('"' + lit + '"'))
            s, n = pat.subn(f'UiText.Get("{key}")', s)
            if n == 0:
                sys.exit(f"{f}: literal não encontrado: {lit}")
        total += n
        add_row(key, pt, en, es)
    if USING not in s:
        lines = s.split("\n")
        last = max((i for i, l in enumerate(lines) if l.startswith("using ")), default=-1)
        lines.insert(last + 1, USING + ("\r" if lines[0].endswith("\r") else ""))
        s = "\n".join(lines)
    open(p, "w", encoding="utf-8", newline="").write(s)

for key, pt, en, es in getattr(m, "ROWS", []):
    add_row(key, pt, en, es)
with open(tsv, "a", encoding="utf-8", newline="\n") as out:
    out.write(f"# {section}\n" + "\n".join(rows) + "\n")
print(total, "trocas;", len(rows), "linhas novas")
