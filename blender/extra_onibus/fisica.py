"""Núcleo do formulário de física, sem bpy: descrição, conferência e o texto do fisica.toml.

As faixas repetem as do leitor do Extra (PhysicsManifestReader); o `extra validar` continua sendo a palavra final.
"""
from __future__ import annotations

import re
from dataclasses import dataclass

try:
    from .pacote import _n, _s
except ImportError:  # nos testes, fora do Blender, o módulo é importado solto
    from pacote import _n, _s


@dataclass
class Fisica:
    marcha_lenta_rpm: float = 600
    corte_rpm: float = 2450
    inercia_kgm2: float = 2.2
    torque: str = "600:420 800:580 1000:810 1200:950 1600:950 1800:915 2000:875 2200:830 2400:740 2500:650"
    cambio: str = "automatico"
    relacoes: str = "3.43 2.01 1.42 1.00 0.83 0.59"
    re: float = 4.84
    troca_s: float = 0.4
    sobe_leve_kmh: str = "13 22 32 45 55"
    sobe_fundo_kmh: str = "18 33 48 68 84"
    histerese: float = 0.7
    kickdown: bool = True
    multiplicacao_estol: float = 2.4
    rpm_estol: float = 1750
    acoplamento: float = 0.85
    trava_desde_marcha: int = 2
    embreagem_torque_nm: float = 1400
    retarder: bool = True
    retarder_niveis: int = 4
    retarder_torque_nm: float = 2500
    diferencial: float = 5.857
    freio_torque_nm: float = 0
    freio_de_mao_nm: float = 0
    suspensao: str = "ar"
    mola_rigidez_kn_m: float = 250
    mola_amortecedor_kns_m: float = 25
    ar_frequencia_hz: float = 1.2
    ar_amortecimento: float = 0.3
    ar_nivelamento_mm_s: float = 15
    ajoelhar_mm: float = 70
    ajoelhar_lado: str = "direito"
    ajoelhar_eixos: str = "dianteiro"
    elevar_mm: float = 60
    articulacao_amortecimento_knms_rad: float = 40
    articulacao_limite_graus: float = 45
    arrefecimento: bool = True
    radiador_kw_c: float = 2.8
    ambiente_c: float = 25
    eletrico: bool = True
    tensao_v: int = 24
    bateria_ah: float = 170
    alternador_a: float = 150
    combustivel: bool = True
    tanque_l: float = 275
    consumo_g_kwh: float = 205


def ler_pares(texto: str) -> list[tuple[float, float]] | None:
    """'600:420 800:580' ou '600:420, 800:580' -> [(600, 420), (800, 580)]; None se mal escrito."""
    itens = [i for i in re.split(r"[\s,;]+", texto.strip()) if i]
    pares = []
    for item in itens:
        partes = item.split(":")
        if len(partes) != 2:
            return None
        try:
            pares.append((float(partes[0]), float(partes[1])))
        except ValueError:
            return None
    return pares


def ler_numeros(texto: str) -> list[float] | None:
    """'3.43 2.01 1,42' -> [3.43, 2.01, 1.42] (vírgula decimal só sem espaço depois); None se mal escrito."""
    try:
        return [float(i.replace(",", ".")) for i in re.split(r"[\s;]+|,(?=\s)", texto.strip()) if i]
    except ValueError:
        return None


def problemas(f: Fisica, chassi: str = "rigido") -> list[str]:
    erros: list[str] = []
    torque = ler_pares(f.torque)
    if torque is None or len(torque) < 2:
        erros.append('Curva de torque: escreva pelo menos dois pares "rpm:N·m", ex.: 600:420 1200:950.')
    elif any(b[0] <= a[0] for a, b in zip(torque, torque[1:])):
        erros.append("Curva de torque: as rotações precisam crescer da esquerda para a direita.")
    if f.corte_rpm < f.marcha_lenta_rpm + 200:
        erros.append("O corte precisa ficar pelo menos 200 rpm acima da marcha lenta.")
    relacoes = ler_numeros(f.relacoes)
    if not relacoes or any(r <= 0 for r in relacoes):
        erros.append("Relações do câmbio: escreva os números das marchas, ex.: 3.43 2.01 1.42 1.00.")
    elif f.cambio == "automatico":
        trocas = len(relacoes) - 1
        for nome, texto in (("sobe com o pé leve", f.sobe_leve_kmh), ("sobe com o pé no fundo", f.sobe_fundo_kmh)):
            valores = ler_numeros(texto)
            if valores is None or len(valores) != trocas:
                erros.append(f'Câmbio: "{nome}" precisa de {trocas} velocidade(s), uma por troca.')
    if f.suspensao not in ("jogo", "mola", "ar"):
        erros.append(f'Suspensão "{f.suspensao}" desconhecida.')
    if chassi in ("articulado", "superarticulado", "biarticulado") and not 5 <= f.articulacao_limite_graus <= 55:
        erros.append("O limite da articulação precisa ficar entre 5° e 55°.")
    if f.tensao_v not in (12, 24):
        erros.append("A tensão elétrica é 12 ou 24 V.")
    return erros


def fisica_toml(f: Fisica, chassi: str = "rigido") -> str:
    """Texto do fisica.toml (chame depois de problemas() vazio)."""
    torque = ler_pares(f.torque) or []
    linhas = [
        "# Gerado pelo plugin do Blender (Extra). Edite pelo Blender; mudanças à mão somem na próxima exportação.",
        "formato = 1", "", "[motor]",
        f"marcha_lenta_rpm = {_n(f.marcha_lenta_rpm)}", f"corte_rpm = {_n(f.corte_rpm)}", f"inercia_kgm2 = {_n(f.inercia_kgm2)}",
        "torque = [" + ", ".join(f"[{_n(r)}, {_n(t)}]" for r, t in torque) + "]",
        "", "[cambio]", f"tipo = {_s(f.cambio)}",
        "relacoes = [" + ", ".join(_n(r) for r in ler_numeros(f.relacoes) or []) + "]",
        f"re = {_n(f.re)}",
    ]
    if f.cambio == "automatico":
        linhas += [f"troca_s = {_n(f.troca_s)}",
                   "sobe_leve_kmh = [" + ", ".join(_n(v) for v in ler_numeros(f.sobe_leve_kmh) or []) + "]",
                   "sobe_fundo_kmh = [" + ", ".join(_n(v) for v in ler_numeros(f.sobe_fundo_kmh) or []) + "]",
                   f"histerese = {_n(f.histerese)}", f"kickdown = {_n(f.kickdown)}",
                   "", "[conversor]", f"multiplicacao_estol = {_n(f.multiplicacao_estol)}", f"rpm_estol = {_n(f.rpm_estol)}",
                   f"acoplamento = {_n(f.acoplamento)}", f"trava_desde_marcha = {f.trava_desde_marcha}"]
    else:
        linhas += ["", "[embreagem]", f"torque_max_nm = {_n(f.embreagem_torque_nm)}"]
    if f.retarder:
        linhas += ["", "[retarder]", f"niveis = {f.retarder_niveis}", f"torque_max_nm = {_n(f.retarder_torque_nm)}"]
    linhas += ["", "[diferencial]", f"relacao = {_n(f.diferencial)}"]
    freios = [(c, v) for c, v in (("torque_max_nm", f.freio_torque_nm), ("freio_de_mao_nm", f.freio_de_mao_nm)) if v > 0]
    if freios:
        linhas += ["", "[freios]"] + [f"{c} = {_n(v)}" for c, v in freios]
    linhas += _suspensao(f)
    if chassi in ("articulado", "superarticulado", "biarticulado"):
        linhas += ["", "[articulacao]", f"amortecimento_knms_rad = {_n(f.articulacao_amortecimento_knms_rad)}",
                   f"limite_graus = {_n(f.articulacao_limite_graus)}"]
    if f.arrefecimento:
        linhas += ["", "[arrefecimento]", f"radiador_kw_c = {_n(f.radiador_kw_c)}", f"ambiente_c = {_n(f.ambiente_c)}"]
    if f.eletrico:
        linhas += ["", "[eletrico]", f"tensao_v = {f.tensao_v}", f"bateria_ah = {_n(f.bateria_ah)}", f"alternador_a = {_n(f.alternador_a)}"]
    if f.combustivel:
        linhas += ["", "[combustivel]", f"tanque_l = {_n(f.tanque_l)}", f"consumo_g_kwh = {_n(f.consumo_g_kwh)}"]
    return "\n".join(linhas) + "\n"


def _suspensao(f: Fisica) -> list[str]:
    if f.suspensao == "mola":
        return ["", "[suspensao]", 'tipo = "mola"', f"rigidez_kn_m = {_n(f.mola_rigidez_kn_m)}", f"amortecedor_kns_m = {_n(f.mola_amortecedor_kns_m)}"]
    if f.suspensao == "ar":
        return ["", "[suspensao]", 'tipo = "ar"', f"frequencia_hz = {_n(f.ar_frequencia_hz)}", f"amortecimento = {_n(f.ar_amortecimento)}",
                f"nivelamento_mm_s = {_n(f.ar_nivelamento_mm_s)}", f"ajoelhar_mm = {_n(f.ajoelhar_mm)}", f"ajoelhar_lado = {_s(f.ajoelhar_lado)}",
                f"ajoelhar_eixos = {_s(f.ajoelhar_eixos)}", f"elevar_mm = {_n(f.elevar_mm)}"]
    return []
