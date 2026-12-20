"""Lista os literais de texto de tela num conjunto de arquivos C#, para migrar para UiText.

Fica de fora o que claramente não é texto para o jogador: logs, caminhos de objeto do jogo, nomes de componentes,
chaves já migradas. O resultado é para revisão manual, não para reescrita automática.
"""

import re
import sys

LITERAL = re.compile(r'(\$?)"((?:[^"\\]|\\.)*)"')
SKIP_LINE = re.compile(
    r"Logger\.|LoggerInstance|\.Msg\(|\.Warning\(|\.Error\(|Log\(|throw |\[assembly|UiText\.|"
    r"GetComponent|nameof|CreateCategory|LogicalName|Registrar\(\"|"
    r"Atalhos\.Registrar|Il2Cpp|DllImport|GetManifestResource"
)


DISPLAY_CONTEXT = re.compile(
    r"Kit\.|Secao\(|Botao|Rotulo|Texto\(|\.text\s*=|Valor\(|Dica|Chave|Item\(|Aba\(|Titulo|Grupo|=>\s*\"|"
    r"Acao\(|Aviso|Mensagem|Confirmar|string\[\]|new\[\]"
)


def is_ui_text(text, line):
    if len(text) < 2 or ("/" in text and " " not in text) or "\\\\" in text:
        return False
    if not re.search(r"[A-Za-zÀ-ú]", text):
        return False
    if re.fullmatch(r"[A-Za-z_][A-Za-z0-9_.]*", text) and not re.search(r"[À-ú]", text):
        # identificador, nome de objeto ou chave; rótulo de uma palavra só entra em linha de montagem de tela
        return text[0].isupper() and "_" not in text and bool(DISPLAY_CONTEXT.search(line))
    return True


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    for path in sys.argv[1:]:
        in_comment = False
        for number, line in enumerate(open(path, encoding="utf-8-sig"), 1):
            stripped = line.strip()
            if stripped.startswith("//") or stripped.startswith("///"):
                continue
            if SKIP_LINE.search(line):
                continue
            code = line.split("//")[0] if '"' not in line.split("//")[0][-1:] else line
            for m in LITERAL.finditer(code):
                if is_ui_text(m.group(2), line):
                    print(f"{path}:{number}: {m.group(1)}\"{m.group(2)}\"")


if __name__ == "__main__":
    main()
