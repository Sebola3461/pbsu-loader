import os
import sys
import tomllib

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "extra_onibus"))
import fisica  # noqa: E402
from fisica import Fisica  # noqa: E402


def test_default_is_the_o500u_and_round_trips():
    f = Fisica()

    assert fisica.problemas(f) == []
    data = tomllib.loads(fisica.fisica_toml(f))
    assert data["motor"]["torque"][0] == [600, 420] and data["motor"]["corte_rpm"] == 2450
    assert data["cambio"] == {"tipo": "automatico", "relacoes": [3.43, 2.01, 1.42, 1, 0.83, 0.59], "re": 4.84, "troca_s": 0.4,
                              "sobe_leve_kmh": [13, 22, 32, 45, 55], "sobe_fundo_kmh": [18, 33, 48, 68, 84], "histerese": 0.7, "kickdown": True}
    assert data["conversor"]["trava_desde_marcha"] == 2
    assert data["retarder"] == {"niveis": 4, "torque_max_nm": 2500}
    assert data["suspensao"]["tipo"] == "ar" and data["suspensao"]["ajoelhar_lado"] == "direito"
    assert data["arrefecimento"]["radiador_kw_c"] == 2.8 and data["eletrico"]["tensao_v"] == 24 and data["combustivel"]["tanque_l"] == 275
    assert "freios" not in data and "articulacao" not in data and "embreagem" not in data


def test_manual_spring_articulated_without_systems():
    f = Fisica(cambio="manual", relacoes="7.5, 4.2; 2.5 1.6 1.0 0,8", retarder=False, suspensao="mola", freio_torque_nm=9000,
               arrefecimento=False, eletrico=False, combustivel=False)

    assert fisica.problemas(f, "articulado") == []
    data = tomllib.loads(fisica.fisica_toml(f, "articulado"))
    assert data["cambio"] == {"tipo": "manual", "relacoes": [7.5, 4.2, 2.5, 1.6, 1, 0.8], "re": 4.84}
    assert data["embreagem"] == {"torque_max_nm": 1400}
    assert data["suspensao"] == {"tipo": "mola", "rigidez_kn_m": 250, "amortecedor_kns_m": 25}
    assert data["freios"] == {"torque_max_nm": 9000}
    assert data["articulacao"] == {"amortecimento_knms_rad": 40, "limite_graus": 45}
    for secao in ("conversor", "retarder", "arrefecimento", "eletrico", "combustivel"):
        assert secao not in data


def test_game_suspension_writes_nothing():
    assert "suspensao" not in tomllib.loads(fisica.fisica_toml(Fisica(suspensao="jogo")))


def test_parsers():
    assert fisica.ler_pares("600:420, 800:580;1000:810") == [(600, 420), (800, 580), (1000, 810)]
    assert fisica.ler_pares("600-420") is None and fisica.ler_pares("a:b") is None
    assert fisica.ler_numeros("1 2,5") == [1, 2.5] and fisica.ler_numeros("1 x") is None


def frases(f, chassi="rigido"):
    return "\n".join(fisica.problemas(f, chassi))


def test_problems_are_explained():
    assert "pelo menos dois pares" in frases(Fisica(torque="600:420"))
    assert "pelo menos dois pares" in frases(Fisica(torque="nada"))
    assert "precisam crescer" in frases(Fisica(torque="800:500 600:400"))
    assert "200 rpm acima" in frases(Fisica(corte_rpm=700))
    assert "Relações do câmbio" in frases(Fisica(relacoes="3 0"))
    assert '"sobe com o pé leve" precisa de 5' in frases(Fisica(sobe_leve_kmh="13 22"))
    assert '"sobe com o pé no fundo" precisa de 5' in frases(Fisica(sobe_fundo_kmh="x"))
    assert "desconhecida" in frases(Fisica(suspensao="hidraulica"))
    assert "entre 5° e 55°" in frases(Fisica(articulacao_limite_graus=80), "biarticulado")
    assert "12 ou 24 V" in frases(Fisica(tensao_v=48))
