# O arquivo gerado leva o SHA-256 do corpo no cabeçalho; se o corpo mudar à mão o hash deixa de bater
# e o plugin não sobrescreve sem pedido (mesma regra do ADR-001 do BetterMapEditor).
import hashlib
import re

_BARE_KEY_RX = re.compile(r"^[A-Za-z0-9_-]+$")
_HASH_PREFIX = "# pbsx-sha256 = "
_HEADER = "# Gerado pelo plugin de Blender do PBSLoaderExtra. Edite à vontade; o plugin só\n" \
          "# sobrescreve este arquivo se você marcar a opção ou se o corpo estiver como ele gerou.\n"


def key(name):
    return name if _BARE_KEY_RX.match(name) else string(name)


def string(text):
    out = ['"']
    for ch in text:
        if ch in '"\\':
            out.append("\\" + ch)
        elif ch == "\n":
            out.append("\\n")
        elif ch == "\t":
            out.append("\\t")
        elif ord(ch) < 0x20 or ord(ch) == 0x7F:
            out.append(f"\\u{ord(ch):04x}")
        else:
            out.append(ch)
    out.append('"')
    return "".join(out)


def number(value):
    # Sem notação científica: o carregador do Extra só reconhece decimal simples.
    text = f"{float(value):.6f}".rstrip("0")
    return text + "0" if text.endswith(".") else text


def value(item):
    if isinstance(item, bool):
        return "true" if item else "false"
    if isinstance(item, int):
        return str(item)
    if isinstance(item, float):
        return number(item)
    if isinstance(item, str):
        return string(item)
    if isinstance(item, (list, tuple)):
        return "[" + ", ".join(value(x) for x in item) + "]"
    raise TypeError(f"valor TOML não suportado: {type(item).__name__}")


class TomlBody:

    def __init__(self):
        self._root = []
        self._sections = []

    def set(self, name, item, comment=None):
        self._root.append((name, item, comment))

    def section(self, *path):
        entries = []
        self._sections.append((path, entries))
        return _Section(entries)

    def text(self):
        lines = [self._line(*e) for e in self._root]
        for path, entries in self._sections:
            lines.append("")
            lines.append("[" + ".".join(key(p) for p in path) + "]")
            lines.extend(self._line(*e) for e in entries)
        return "\n".join(lines) + "\n"

    @staticmethod
    def _line(name, item, comment):
        suffix = f"  # {comment}" if comment else ""
        return f"{key(name)} = {value(item)}{suffix}"


class _Section:
    def __init__(self, entries):
        self._entries = entries

    def set(self, name, item, comment=None):
        self._entries.append((name, item, comment))


def _normalize(text):
    return text.replace("\r\n", "\n")


def _digest(body):
    return hashlib.sha256(_normalize(body).encode("utf-8")).hexdigest()


def with_header(body):
    return _HEADER + _HASH_PREFIX + _digest(body) + "\n" + body


def is_hand_edited(existing_text):
    lines = _normalize(existing_text).split("\n")
    for index, line in enumerate(lines):
        if line.startswith(_HASH_PREFIX):
            recorded = line[len(_HASH_PREFIX):].strip()
            return recorded != _digest("\n".join(lines[index + 1:]))
    return True
