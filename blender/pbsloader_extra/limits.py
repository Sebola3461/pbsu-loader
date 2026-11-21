"""Limites e opções do pacote.toml, lidos do JSON Schema gerado pelo `extra schema`.

O schema é a fonte única do carregador, do extra doctor e do plugin. Para atualizar:
`extra schema schema/pacote.schema.json`.
"""
import json
from pathlib import Path

_SCHEMA_FILE = Path(__file__).with_name("schema") / "pacote.schema.json"
_schema = json.loads(_SCHEMA_FILE.read_text(encoding="utf-8"))


def _node(path):
    node = _schema
    for part in path:
        node = node["additionalProperties"] if part == "*" else node["properties"][part]
    return node


def number_range(*path):
    """(mínimo, máximo, padrão) de uma chave numérica; o caminho aceita '*' para seções com nome livre."""
    node = _node(path)
    return node["minimum"], node["maximum"], node.get("default")


def choices(*path):
    return list(_node(path)["enum"])


def default(*path):
    return _node(path).get("default")


def sdk_minimum():
    return default("sdkMinimo")


def extra_minimum():
    return default("extraMinimo")
