"""Troca literais de tela por UiText.Get("chave") e acrescenta as linhas em strings.tsv.

Entrada (TSV, uma decisão por linha; '#' comenta):
    arquivo  linha  literal  chave  en  es
"literal" é o conteúdo entre aspas como está no código C# (com os escapes do C#). A mesma chave pode aparecer em
várias decisões; a linha da tabela é escrita uma vez. Chave já presente na tabela não é reescrita.
"""

import argparse
import os
import re
import sys

USING = "using PBSLoaderCommonInterface.Localization;"


def csharp_unescape(s):
    out, i = [], 0
    while i < len(s):
        c = s[i]
        if c == "\\" and i + 1 < len(s):
            n = s[i + 1]
            out.append({"n": "\n", "t": "\t", '"': '"', "\\": "\\"}.get(n, n))
            i += 2
            continue
        out.append(c)
        i += 1
    return "".join(out)


def tsv_escape(s):
    return s.replace("\\", "\\\\").replace("\t", "\\t").replace("\n", "\\n")


def existing_keys(table_path):
    keys = set()
    for line in open(table_path, encoding="utf-8"):
        if line and not line.startswith("#"):
            keys.add(line.split("\t", 1)[0].strip())
    return keys


def ensure_using(lines):
    if any(l.strip() == USING for l in lines):
        return lines
    last_using = max((i for i, l in enumerate(lines) if l.startswith("using ")), default=-1)
    newline = "\r\n" if lines and lines[0].endswith("\r\n") else "\n"
    lines.insert(last_using + 1, USING + newline)
    return lines


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("decisions")
    parser.add_argument("--root", required=True)
    parser.add_argument("--table", required=True)
    parser.add_argument("--section", required=True)
    args = parser.parse_args()

    by_file = {}
    rows = {}
    for number, raw in enumerate(open(args.decisions, encoding="utf-8"), 1):
        raw = raw.rstrip("\r\n")
        if not raw or raw.startswith("#"):
            continue
        cells = raw.split("\t")
        if len(cells) != 6:
            sys.exit(f"decisão {number}: {len(cells)} colunas")
        path, line, literal, key, en, es = cells
        by_file.setdefault(path, []).append((int(line), literal, key))
        pt = csharp_unescape(literal)
        if key in rows and rows[key][0] != pt:
            sys.exit(f"decisão {number}: chave {key} com dois textos")
        rows.setdefault(key, (pt, en, es))

    for path, changes in by_file.items():
        full = os.path.join(args.root, path)
        lines = open(full, encoding="utf-8-sig").readlines()
        offset = 0
        if changes:
            before = len(lines)
            lines = ensure_using(lines)
            offset = len(lines) - before
        for line, literal, key in changes:
            idx = line - 1 + offset
            quoted = '"' + literal + '"'
            pattern = re.compile(r'(?<![$@\w])' + re.escape(quoted))
            new, count = pattern.subn(f'UiText.Get("{key}")', lines[idx], count=1)
            if count == 0:
                sys.exit(f"{path}:{line}: literal não encontrado: {quoted}")
            lines[idx] = new
        with open(full, "w", encoding="utf-8", newline="") as f:
            f.writelines(lines)

    known = existing_keys(args.table)
    new_rows = [(k, v) for k, v in rows.items() if k not in known]
    with open(args.table, "a", encoding="utf-8", newline="\n") as f:
        f.write(f"# {args.section}\n")
        for key, (pt, en, es) in new_rows:
            f.write("\t".join([key, tsv_escape(pt), "", en, es]) + "\n")
    print(f"{sum(len(c) for c in by_file.values())} trocas em {len(by_file)} arquivos, {len(new_rows)} linhas novas")


if __name__ == "__main__":
    main()
