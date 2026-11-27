import os
import re
import sys
import tomllib

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "extra_onibus"))
import pacote  # noqa: E402
from pacote import Animacao, Botao, Clipe, Onibus, Parte, Porta, Tela, Valor  # noqa: E402


def onibus(**mudancas) -> Onibus:
    base = Onibus(
        id="painel-e9", nome="Painel E9", autor="Fase Extra", versao="0.1.0", raio_m=0.52,
        rodas={"dianteira_esquerda": "Roda.DE", "dianteira_direita": "Roda.DD", "traseira_esquerda": "Roda.TE", "traseira_direita": "Roda.TD"},
        volante=("Volante", 2.5),
        portas=[Porta("direito", 1, 2, "entrada", "Porta1.B"), Porta("direito", 1, 1, "entrada", "Porta1.A"), Porta("esquerdo", 1, 1, "saida", "PortaE")],
        bancos_prefixo="ExtraBanco",
        valores=[Valor("painel.chave", "estado", salvar=True), Valor("computador.km", "parametro", unidade="km", minimo=0, maximo=1e6, inicial=0.5, salvar=True),
                 Valor("painel.luz", "estado", inicial=True)],
        botoes=[Botao("Chave", "Chave geral", "alternar", estado="painel.chave"),
                Botao("Partida", "Partida", "pressionar", acao="partida", requer="jogo.eletrica", bloqueado='Ligue a "ignição"', curso_mm=4.5)],
        animacoes=[Animacao("Ponteiro", "girar", "jogo.rpm", "y", (0, 3000), (-120, 120)), Animacao("Luz", "mostrar", "painel.chave")],
        telas=[Tela("Tela", 192, 96, "scripts/computador.lua")],
        clipes=[Clipe("AbrirTampa", "painel.chave", 2)],
    )
    for chave, valor in mudancas.items():
        setattr(base, chave, valor)
    return base


def test_valid_bus_has_no_problems_and_round_trips_as_toml():
    bus = onibus()

    assert pacote.problemas(bus) == []
    data = tomllib.loads(pacote.pacote_toml(bus))
    assert data["id"] == "painel-e9" and data["formato"] == 1
    assert data["chassi"] == {"tipo": "rigido", "massa_kg": 11000}
    assert data["rodas"]["raio_m"] == 0.52 and data["rodas"]["traseira_direita"] == "Roda.TD"
    assert data["volante"] == {"no": "Volante", "voltas": 2.5}
    assert data["portas"] == [{"lado": "direito", "folhas": ["Porta1.A", "Porta1.B"], "uso": "entrada"},
                              {"lado": "esquerdo", "folhas": ["PortaE"], "uso": "saida"}]
    assert data["bancos"] == {"prefixo": "ExtraBanco"}
    assert data["estado"] == [{"nome": "painel.chave", "salvar": True}, {"nome": "painel.luz", "inicial": True}]
    assert data["parametro"] == [{"nome": "computador.km", "unidade": "km", "minimo": 0, "maximo": 1000000, "inicial": 0.5, "salvar": True}]
    assert data["botao"][1] == {"no": "Partida", "nome": "Partida", "tipo": "pressionar", "acao": "partida", "requer": "jogo.eletrica",
                                "bloqueado": 'Ligue a "ignição"', "curso_mm": 4.5, "curso_eixo": "-y"}
    assert data["animar"][0]["de"] == [0, 3000] and data["animar"][1] == {"no": "Luz", "tipo": "mostrar", "valor": "painel.chave"}
    assert data["tela"][0]["largura_px"] == 192
    assert data["clipe"] == [{"nome": "AbrirTampa", "quando": "painel.chave", "velocidade": 2}]


def test_articulated_writes_parts_and_traction():
    bus = onibus(chassi="articulado", tracao="empurrador",
                 partes=[Parte(1, 7000, "ExtraParte1.", "Reboque.E", "Reboque.D", "Junta")])

    assert pacote.problemas(bus) == []
    data = tomllib.loads(pacote.pacote_toml(bus))
    assert data["chassi"]["tracao"] == "empurrador"
    assert data["parte"] == [{"massa_kg": 7000, "prefixo": "ExtraParte1.", "roda_esquerda": "Reboque.E", "roda_direita": "Reboque.D", "junta": "Junta"}]


def test_strings_are_escaped():
    text = pacote.pacote_toml(onibus(nome='Ônibus "C:\\x"\ttab'))

    assert tomllib.loads(text)["nome"] == 'Ônibus "C:\\x"\ttab'


def test_minimal_bus_without_optional_sections():
    bus = onibus(volante=None, portas=[], bancos_prefixo=None, valores=[], botoes=[], animacoes=[], telas=[], clipes=[])

    data = tomllib.loads(pacote.pacote_toml(bus))
    assert "volante" not in data and "portas" not in data and "bancos" not in data


def frases(bus: Onibus) -> str:
    return "\n".join(pacote.problemas(bus))


def test_basic_fields_are_checked():
    texto = frases(onibus(id="X", nome=" ", autor="", versao="1.0", massa_kg=500, raio_m=3))

    for trecho in ('id "X"', "Dê um nome", "autor", "1.0.0", "massa da frente", "raio das rodas"):
        assert trecho in texto


def test_missing_wheel_is_named():
    bus = onibus()
    del bus.rodas["traseira_direita"]

    assert frases(bus) == 'Falta marcar a roda "traseira direita".'


def test_doors_need_sequence_leaves_and_one_use():
    portas = [Porta("direito", 1, 1, "entrada", "A"), Porta("direito", 1, 1, "saida", "B"), Porta("direito", 3, 2, "saida", "C")]
    texto = frases(onibus(portas=portas))

    assert "sem pular (há [1, 3])" in texto
    assert "porta 1 do lado direito precisa da folha 1" in texto
    assert "usos diferentes" in texto
    assert "porta 3 do lado direito precisa da folha 1" in texto


def test_too_many_doors():
    portas = [Porta("esquerdo", n, 1, "ambas", f"P{n}") for n in range(1, 8)]

    assert "no máximo 6 portas do lado esquerdo" in frases(onibus(portas=portas))


def test_parts_must_match_the_chassis_and_be_complete():
    texto = frases(onibus(chassi="biarticulado", tracao="empurrador", partes=[Parte(1, 100, "P1.")]))

    assert "precisa de 2 parte(s)" in texto
    assert "falta marcar roda esquerda, roda direita, junta" in texto
    assert "entre 500 e 40.000 kg" in texto
    assert "biarticulado do jogo é puxador" in texto
    assert "desconhecido" in frases(onibus(chassi="trem"))


def test_values_need_valid_unique_names():
    texto = frases(onibus(valores=[Valor("Painel", "estado"), Valor("a.b", "estado"), Valor("a.b", "parametro")]))

    assert '"Painel" precisa ser minúsculo' in texto
    assert '"a.b" foi declarado duas vezes' in texto


def test_buttons_are_checked():
    botoes = [Botao("A", "Vazio", "alternar"), Botao("B", "Chave", "alternar", estado="nada"), Botao("C", "Partida", "alternar", acao="partida")]
    texto = frases(onibus(botoes=botoes))

    assert 'Botão "Vazio": escolha' in texto
    assert 'o estado "nada" não está na lista' in texto
    assert 'Botão "Partida": a partida precisa do tipo "pressionar"' in texto


def test_animations_and_screens_are_checked():
    texto = frases(onibus(animacoes=[Animacao("P", "girar", "", "y", (1, 1), (0, 1))], telas=[Tela("T", 64, 32, "a.txt")]))

    assert '"de" precisam ser diferentes' in texto
    assert "falta a expressão" in texto
    assert "precisa ser um arquivo .lua" in texto


def test_numbers_are_written_plainly():
    assert pacote._n(3.0) == "3" and pacote._n(0.25) == "0.25" and pacote._n(True) == "true" and pacote._n(False) == "false"


def test_embutidos_batem_com_o_extra():
    import pathlib
    fonte = (pathlib.Path(__file__).parents[2] / "PBSLoaderCommonExtra.Core" / "State" / "ValueDefinition.cs").read_text(encoding="utf-8")
    trecho = fonte[fonte.index("public static class BuiltInValues"):]
    assert set(re.findall(r'"([a-z_]+\.[a-z_0-9]+)"', trecho)) == set(pacote.EMBUTIDOS)


def test_expressoes_com_nomes_desconhecidos_sao_explicadas():
    bus = onibus()
    bus.valores.append(pacote.Valor("painel.luz", "estado", True))
    bus.clipes = [pacote.Clipe("PortaD1_Folha", "PortaD1_Folha", 1), pacote.Clipe("Ok", "jogo.portas_abertas e nao painel.luz", 1),
                     pacote.Clipe("Vazio", " ", 1)]
    bus.animacoes = [pacote.Animacao("Ponteiro", "girar", "jogo.rpm / 10 + rpm_errado", "z", (0, 1), (0, 90), 0.2)]
    bus.botoes = [pacote.Botao("Painel.B", "B", "alternar", "painel.luz", requer="eletrica.carga > 0.2 e chave_x")]

    texto = "\n".join(pacote.problemas(bus))

    assert 'Clipe "PortaD1_Folha": "Toca quando" usa PortaD1_Folha' in texto and 'campo "Ação"' in texto
    assert 'Clipe "Ok"' not in texto
    assert 'Clipe "Vazio": falta o "Toca quando"' in texto
    assert "o valor usa rpm_errado" in texto
    assert '"requer" usa chave_x' in texto
