"""Cruza a coleta de textos nativos (pt-BR e en-US) e gera as linhas da tabela de traduções.

Entrada: UserData/PBSLoaderCommonInterface/textos-nativos.tsv, gravado pela Interface com a opção
ColetarTextosNativos ligada (colunas: idioma do jogo, cena, caminho do objeto, texto).

Saída: um TSV no formato de strings.tsv (key, pt, en_author, en, es) com o espanhol em branco, e um relatório do
que ficou de fora. Textos iguais nos dois idiomas (nomes de ônibus, mapas, números) não são tradução e saem.
"""

import argparse
import re
import sys
import unicodedata
from collections import OrderedDict, defaultdict

HEADER = "key\tpt\ten_author\ten\tes"
NATIVE_PT = "pt-BR"
NATIVE_EN = "en-US"


def read_collection(path):
    texts = defaultdict(dict)
    with open(path, encoding="utf-8-sig") as f:
        for number, raw in enumerate(f, 1):
            cells = raw.rstrip("\n").split("\t")
            if len(cells) != 4:
                print(f"linha {number}: {len(cells)} colunas, ignorada", file=sys.stderr)
                continue
            language, scene, obj_path, text = cells
            texts[(scene, obj_path)][language] = text
    return texts


def slug(text, limit=40):
    ascii_text = unicodedata.normalize("NFKD", text).encode("ascii", "ignore").decode()
    s = re.sub(r"[^a-z0-9]+", "_", ascii_text.lower()).strip("_")
    return s[:limit].rstrip("_") or "texto"


def is_dynamic(text):
    return bool(re.search(r"\d", text))


def build_rows(texts):
    rows = OrderedDict()
    report = []
    for (scene, obj_path), by_language in sorted(texts.items()):
        pt = by_language.get(NATIVE_PT)
        en = by_language.get(NATIVE_EN)
        where = f"{scene} {obj_path}"
        if pt is None:
            report.append(f"sem pt-BR: {where} = {en!r}")
            continue
        if en is None:
            report.append(f"sem en-US: {where} = {pt!r}")
            continue
        if pt == en:
            continue
        if is_dynamic(pt):
            report.append(f"tem número (precisa de padrão): {where} = {pt!r} / {en!r}")
            continue
        if pt in rows:
            if rows[pt]["en_author"] != en:
                report.append(f"mesmo pt com dois en: {pt!r} -> {rows[pt]['en_author']!r} e {en!r} ({where})")
            continue
        rows[pt] = {"key": f"native.{slug(scene, 20)}.{slug(pt)}", "pt": pt, "en_author": en}
    used = defaultdict(int)
    for row in rows.values():
        used[row["key"]] += 1
        if used[row["key"]] > 1:
            row["key"] = f"{row['key']}_{used[row['key']]}"
    return list(rows.values()), report


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("collection")
    parser.add_argument("output")
    parser.add_argument("--report")
    args = parser.parse_args()

    rows, report = build_rows(read_collection(args.collection))
    with open(args.output, "w", encoding="utf-8", newline="\n") as f:
        f.write(HEADER + "\n")
        for row in rows:
            f.write("\t".join([row["key"], row["pt"], row["en_author"], "", ""]) + "\n")
    if args.report:
        with open(args.report, "w", encoding="utf-8", newline="\n") as f:
            f.write("\n".join(report) + "\n")
    print(f"{len(rows)} linhas, {len(report)} itens no relatório")


if __name__ == "__main__":
    main()
