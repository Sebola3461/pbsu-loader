"""Cobertura combinada no estilo Sonar a partir de um coverage.cobertura.xml do coverlet.

(linhas cobertas + branches cobertos) / (linhas + branches), no total e por arquivo.
uso: python -I sonar_coverage.py RELATORIO.xml [--minimo 92]
"""
import re
import sys
import xml.etree.ElementTree as ET


def file_totals(class_element):
    lines = covered_lines = branches = covered_branches = 0
    for line in class_element.iter("line"):
        lines += 1
        if int(line.get("hits", "0")) > 0:
            covered_lines += 1
        condition = line.get("condition-coverage")
        if line.get("branch") == "True" and condition:
            done, total = map(int, re.search(r"\((\d+)/(\d+)\)", condition).groups())
            branches += total
            covered_branches += done
    return lines, covered_lines, branches, covered_branches


def main():
    report = sys.argv[1]
    minimum = float(sys.argv[sys.argv.index("--minimo") + 1]) if "--minimo" in sys.argv else 0.0
    per_file = {}
    for class_element in ET.parse(report).getroot().iter("class"):
        name = class_element.get("filename")
        totals = file_totals(class_element)
        current = per_file.get(name, (0, 0, 0, 0))
        per_file[name] = tuple(a + b for a, b in zip(current, totals))

    grand = [0, 0, 0, 0]
    for name, (lines, cov_lines, branches, cov_branches) in sorted(per_file.items()):
        total = lines + branches
        percent = 100.0 * (cov_lines + cov_branches) / total if total else 100.0
        print(f"{percent:6.1f}%  linhas {cov_lines}/{lines}  branches {cov_branches}/{branches}  {name}")
        grand = [g + v for g, v in zip(grand, (lines, cov_lines, branches, cov_branches))]

    total = grand[0] + grand[2]
    percent = 100.0 * (grand[1] + grand[3]) / total if total else 100.0
    print(f"TOTAL {percent:.1f}%  (linhas {grand[1]}/{grand[0]}, branches {grand[3]}/{grand[2]})")
    sys.exit(1 if percent < minimum else 0)


if __name__ == "__main__":
    main()
