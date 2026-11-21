import difflib
import json
from pathlib import Path

# Atualizar com: extra signals schema/sinais.json (a saída do CLI é a fonte; o zip leva a cópia).
_DATA = json.loads((Path(__file__).with_name("schema") / "sinais.json").read_text(encoding="utf-8"))
_BY_NAME = {s["nome"]: s for s in _DATA["sinais"]}
# dados.<Mod>.<chave> (número) e estado.<parte> (texto) valem fora da lista (contrato-rig v1).
_FREE_PREFIXES = ("estado.", "dados.")


def names(kind=None):
    return [s["nome"] for s in _DATA["sinais"] if kind is None or s["tipo"] == kind]


def get(name):
    return _BY_NAME.get(name)


def is_known(name):
    return name in _BY_NAME or name.startswith(_FREE_PREFIXES)


def numeric_range(name):
    """(mínimo, máximo) típicos de um sinal numérico, ou None."""
    signal = _BY_NAME.get(name)
    if signal and signal["tipo"] == "numero" and "minimo" in signal:
        return signal["minimo"], signal["maximo"]
    return None


def suggest(name):
    close = difflib.get_close_matches(name, names(), n=1, cutoff=0.6)
    return close[0] if close else None


def enum_items(kind=None):
    wanted = (kind,) if isinstance(kind, str) else kind
    items = [(s["nome"], s["nome"], s.get("descricao", "")) for s in _DATA["sinais"] if wanted is None or s["tipo"] in wanted]
    items.append(("CUSTOM", "Outro (estado.* ou dados.*)", "Sinal do pacote ou de outro mod: digite o nome"))
    return items
