"""Núcleo do plugin, sem bpy: descrição do ônibus, conferência e o texto do pacote.toml.

A camada do Blender preenche as dataclasses a partir dos papéis dos objetos; aqui só há regras e texto, para os
testes rodarem fora do Blender. As regras repetem as do leitor do Extra (PackageManifestReader) que dá para conferir
antes de exportar; o `extra validar` continua sendo a palavra final.
"""
from __future__ import annotations

import math
import re
from dataclasses import dataclass, field

ID_PATTERN = re.compile(r"^[a-z0-9][a-z0-9-]{1,62}[a-z0-9]$")
VERSION_PATTERN = re.compile(r"^\d+\.\d+\.\d+$")
VALUE_NAME_PATTERN = re.compile(r"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)*$")
MAX_DOORS_PER_SIDE = 6

# Valores que o Extra já fornece (BuiltInValues em PBSLoaderCommonExtra.Core/State/ValueDefinition.cs); o teste
# test_embutidos_batem_com_o_extra confere esta lista contra aquele arquivo.
EMBUTIDOS = frozenset({
    "jogo.motor", "jogo.rpm", "jogo.velocidade_kmh", "jogo.marcha", "jogo.re", "jogo.acelerador", "jogo.freio",
    "jogo.freio_de_mao", "jogo.eletrica", "jogo.portas_abertas", "jogo.farol", "jogo.farol_alto", "jogo.seta_esquerda",
    "jogo.seta_direita", "jogo.pisca_aceso", "jogo.parada_solicitada", "motor.temperatura_c", "motor.superaquecido",
    "motor.ventoinha", "eletrica.tensao_v", "eletrica.carga", "eletrica.carregando", "combustivel.nivel",
    "combustivel.litros", "combustivel.consumo_l_h", "combustivel.reserva", "onibus.odometro_km",
})
PALAVRAS_DA_EXPRESSAO = frozenset({"e", "ou", "nao", "não", "verdadeiro", "falso"})
NOME_NA_EXPRESSAO = re.compile(r"[^\W\d][\w.]*")


def nomes_desconhecidos(expressao: str, conhecidos) -> list[str]:
    """Nomes da expressão que não são palavras dela, nem valores do Extra, nem do pacote."""
    nomes = (n for n in NOME_NA_EXPRESSAO.findall(expressao) if n.lower() not in PALAVRAS_DA_EXPRESSAO)
    return sorted({n for n in nomes if n not in conhecidos and n not in EMBUTIDOS})
WHEEL_POSITIONS = ("dianteira_esquerda", "dianteira_direita", "traseira_esquerda", "traseira_direita")
PARTS_BY_CHASSIS = {"rigido": 0, "articulado": 1, "biarticulado": 2}


@dataclass
class Porta:
    lado: str
    numero: int
    folha: int
    uso: str
    no: str


@dataclass
class Parte:
    indice: int
    massa_kg: float
    prefixo: str
    roda_esquerda: str | None = None
    roda_direita: str | None = None
    junta: str | None = None


@dataclass
class Valor:
    nome: str
    tipo: str
    salvar: bool = False
    inicial: float | bool | None = None
    unidade: str = ""
    minimo: float | None = None
    maximo: float | None = None


@dataclass
class Botao:
    no: str
    nome: str
    tipo: str
    estado: str = ""
    acao: str = ""
    requer: str = ""
    bloqueado: str = ""
    evento: str = ""
    curso_mm: float = 3.0
    curso_eixo: str = "-y"


@dataclass
class Animacao:
    no: str
    tipo: str
    valor: str
    eixo: str = "z"
    de: tuple[float, float] = (0.0, 1.0)
    para: tuple[float, float] = (0.0, 1.0)
    suavizar_s: float = 0.2


@dataclass
class Tela:
    no: str
    largura_px: int
    altura_px: int
    script: str
    atualizar_hz: float = 10.0


@dataclass
class Clipe:
    nome: str
    quando: str
    velocidade: float = 1.0


@dataclass
class Onibus:
    id: str
    nome: str
    autor: str
    versao: str
    chassi: str = "rigido"
    massa_kg: float = 11000.0
    tracao: str = "empurrador"
    raio_m: float = 0.5
    rodas: dict[str, str] = field(default_factory=dict)
    volante: tuple[str, float] | None = None
    portas: list[Porta] = field(default_factory=list)
    bancos_prefixo: str | None = None
    partes: list[Parte] = field(default_factory=list)
    valores: list[Valor] = field(default_factory=list)
    botoes: list[Botao] = field(default_factory=list)
    animacoes: list[Animacao] = field(default_factory=list)
    telas: list[Tela] = field(default_factory=list)
    clipes: list[Clipe] = field(default_factory=list)
    arquivo_modelo: str = "modelo.glb"


def problemas(onibus: Onibus) -> list[str]:
    """O que impede o pacote de ser aceito, em frases para o criador. Lista vazia: pode exportar."""
    erros: list[str] = []
    if not ID_PATTERN.match(onibus.id):
        erros.append(f'O id "{onibus.id}" precisa ter de 3 a 64 letras minúsculas, dígitos ou hífen (ex.: "o500u-1726").')
    if not onibus.nome.strip() or any(ord(c) < 32 for c in onibus.nome):
        erros.append("Dê um nome ao ônibus, em uma linha.")
    if not onibus.autor.strip():
        erros.append("Preencha o autor.")
    if not VERSION_PATTERN.match(onibus.versao):
        erros.append(f'A versão "{onibus.versao}" precisa estar no formato 1.0.0.')
    if not 1000 <= onibus.massa_kg <= 60000:
        erros.append("A massa da frente precisa ficar entre 1.000 e 60.000 kg.")
    erros += _problemas_rodas(onibus)
    erros += _problemas_portas(onibus.portas)
    erros += _problemas_partes(onibus)
    erros += _problemas_valores(onibus.valores)
    erros += _problemas_botoes(onibus)
    for animacao in onibus.animacoes:
        if animacao.tipo != "mostrar" and math.isclose(animacao.de[0], animacao.de[1]):
            erros.append(f'Animação de "{animacao.no}": os dois valores de "de" precisam ser diferentes.')
        if not animacao.valor.strip():
            erros.append(f'Animação de "{animacao.no}": falta a expressão do valor.')
    erros += _problemas_expressoes(onibus)
    for tela in onibus.telas:
        if not tela.script.lower().endswith(".lua"):
            erros.append(f'Tela "{tela.no}": o script precisa ser um arquivo .lua.')
    return erros


def _problemas_expressoes(onibus: Onibus) -> list[str]:
    conhecidos = {v.nome for v in onibus.valores}
    erros = []
    for clipe in onibus.clipes:
        if not clipe.quando.strip():
            erros.append(f'Clipe "{clipe.nome}": falta o "Toca quando" (ex.: jogo.portas_abertas).')
        elif desconhecidos := nomes_desconhecidos(clipe.quando, conhecidos):
            erros.append(f'Clipe "{clipe.nome}": "Toca quando" usa {", ".join(desconhecidos)}, que não é estado do Extra nem do '
                         'pacote. Ali vai a condição (ex.: jogo.portas_abertas); a animação se escolhe no campo "Ação".')
    for animacao in onibus.animacoes:
        if desconhecidos := nomes_desconhecidos(animacao.valor, conhecidos):
            erros.append(f'Animação de "{animacao.no}": o valor usa {", ".join(desconhecidos)}, que não é estado do Extra nem do pacote.')
    for botao in onibus.botoes:
        if desconhecidos := nomes_desconhecidos(botao.requer, conhecidos):
            erros.append(f'Botão "{botao.nome}": "requer" usa {", ".join(desconhecidos)}, que não é estado do Extra nem do pacote.')
    return erros


def _problemas_rodas(onibus: Onibus) -> list[str]:
    erros = [f'Falta marcar a roda "{p.replace("_", " ")}".' for p in WHEEL_POSITIONS if p not in onibus.rodas]
    if not 0.2 <= onibus.raio_m <= 1.5:
        erros.append("O raio das rodas precisa ficar entre 0,2 e 1,5 m.")
    return erros


def _problemas_portas(portas: list[Porta]) -> list[str]:
    erros: list[str] = []
    for lado in ("direito", "esquerdo"):
        numeros = sorted({p.numero for p in portas if p.lado == lado})
        if len(numeros) > MAX_DOORS_PER_SIDE:
            erros.append(f"O jogo aceita no máximo {MAX_DOORS_PER_SIDE} portas do lado {lado}.")
        if numeros and numeros != list(range(1, len(numeros) + 1)):
            erros.append(f"As portas do lado {lado} precisam ser numeradas 1, 2, 3... sem pular (há {numeros}).")
        for numero in numeros:
            folhas = sorted(p.folha for p in portas if p.lado == lado and p.numero == numero)
            usos = {p.uso for p in portas if p.lado == lado and p.numero == numero}
            if folhas not in ([1], [1, 2]):
                erros.append(f"A porta {numero} do lado {lado} precisa da folha 1 (e, se tiver, da 2), uma de cada (há {folhas}).")
            if len(usos) > 1:
                erros.append(f"As folhas da porta {numero} do lado {lado} têm usos diferentes.")
    return erros


def _problemas_partes(onibus: Onibus) -> list[str]:
    esperado = PARTS_BY_CHASSIS.get(onibus.chassi)
    if esperado is None:
        return [f'Chassi "{onibus.chassi}" desconhecido.']
    erros: list[str] = []
    if len(onibus.partes) != esperado:
        erros.append(f'O chassi "{onibus.chassi}" precisa de {esperado} parte(s) depois da frente; há {len(onibus.partes)}.')
    for parte in onibus.partes:
        faltam = [nome for nome, valor in (("roda esquerda", parte.roda_esquerda), ("roda direita", parte.roda_direita), ("junta", parte.junta)) if not valor]
        if faltam:
            erros.append(f"Parte {parte.indice}: falta marcar {', '.join(faltam)}.")
        if not 500 <= parte.massa_kg <= 40000:
            erros.append(f"Parte {parte.indice}: a massa precisa ficar entre 500 e 40.000 kg.")
    if onibus.chassi == "biarticulado" and onibus.tracao != "puxador":
        erros.append("O biarticulado do jogo é puxador.")
    return erros


def _problemas_valores(valores: list[Valor]) -> list[str]:
    erros: list[str] = []
    vistos: set[str] = set()
    for valor in valores:
        if not VALUE_NAME_PATTERN.match(valor.nome):
            erros.append(f'O nome "{valor.nome}" precisa ser minúsculo, com partes separadas por ponto (ex.: "painel.chave").')
        elif valor.nome in vistos:
            erros.append(f'"{valor.nome}" foi declarado duas vezes.')
        vistos.add(valor.nome)
    return erros


def _problemas_botoes(onibus: Onibus) -> list[str]:
    estados = {v.nome for v in onibus.valores if v.tipo == "estado"}
    erros: list[str] = []
    for botao in onibus.botoes:
        if not (botao.estado or botao.acao or botao.evento):
            erros.append(f'Botão "{botao.nome}": escolha um estado, uma ação do jogo ou um evento.')
        if botao.estado and botao.estado not in estados:
            erros.append(f'Botão "{botao.nome}": o estado "{botao.estado}" não está na lista de estados do ônibus.')
        if botao.acao == "partida" and botao.tipo != "pressionar":
            erros.append(f'Botão "{botao.nome}": a partida precisa do tipo "pressionar".')
    return erros


def pacote_toml(onibus: Onibus) -> str:
    """Texto do pacote.toml (chame depois de problemas() vazio)."""
    linhas = [
        "# Gerado pelo plugin do Blender (Extra). Edite pelo Blender; mudanças à mão somem na próxima exportação.",
        "formato = 1",
        f"id = {_s(onibus.id)}",
        f"nome = {_s(onibus.nome)}",
        f"autor = {_s(onibus.autor)}",
        f"versao = {_s(onibus.versao)}",
        "",
        "[modelo]",
        f"arquivo = {_s(onibus.arquivo_modelo)}",
        "",
        "[chassi]",
        f"tipo = {_s(onibus.chassi)}",
        f"massa_kg = {_n(onibus.massa_kg)}",
    ]
    if onibus.chassi == "articulado":
        linhas.append(f"tracao = {_s(onibus.tracao)}")
    linhas += ["", "[rodas]", f"raio_m = {_n(onibus.raio_m)}"]
    linhas += [f"{posicao} = {_s(onibus.rodas[posicao])}" for posicao in WHEEL_POSITIONS]
    if onibus.volante:
        linhas += ["", "[volante]", f"no = {_s(onibus.volante[0])}", f"voltas = {_n(onibus.volante[1])}"]
    for lado in ("direito", "esquerdo"):
        for numero in sorted({p.numero for p in onibus.portas if p.lado == lado}):
            folhas = sorted((p for p in onibus.portas if p.lado == lado and p.numero == numero), key=lambda p: p.folha)
            linhas += ["", "[[portas]]", f"lado = {_s(lado)}", f"folhas = [{', '.join(_s(p.no) for p in folhas)}]", f"uso = {_s(folhas[0].uso)}"]
    if onibus.bancos_prefixo:
        linhas += ["", "[bancos]", f"prefixo = {_s(onibus.bancos_prefixo)}"]
    for parte in sorted(onibus.partes, key=lambda p: p.indice):
        linhas += ["", "[[parte]]", f"massa_kg = {_n(parte.massa_kg)}", f"prefixo = {_s(parte.prefixo)}",
                   f"roda_esquerda = {_s(parte.roda_esquerda or '')}", f"roda_direita = {_s(parte.roda_direita or '')}", f"junta = {_s(parte.junta or '')}"]
    for valor in onibus.valores:
        linhas += _valor(valor)
    for botao in onibus.botoes:
        linhas += _botao(botao)
    for animacao in onibus.animacoes:
        linhas += ["", "[[animar]]", f"no = {_s(animacao.no)}", f"tipo = {_s(animacao.tipo)}", f"valor = {_s(animacao.valor)}"]
        if animacao.tipo != "mostrar":
            linhas += [f"eixo = {_s(animacao.eixo)}", f"de = [{_n(animacao.de[0])}, {_n(animacao.de[1])}]",
                       f"para = [{_n(animacao.para[0])}, {_n(animacao.para[1])}]", f"suavizar_s = {_n(animacao.suavizar_s)}"]
    for tela in onibus.telas:
        linhas += ["", "[[tela]]", f"no = {_s(tela.no)}", f"largura_px = {tela.largura_px}", f"altura_px = {tela.altura_px}",
                   f"script = {_s(tela.script)}", f"atualizar_hz = {_n(tela.atualizar_hz)}"]
    for clipe in onibus.clipes:
        linhas += ["", "[[clipe]]", f"nome = {_s(clipe.nome)}", f"quando = {_s(clipe.quando)}", f"velocidade = {_n(clipe.velocidade)}"]
    return "\n".join(linhas) + "\n"


def _valor(valor: Valor) -> list[str]:
    if valor.tipo == "estado":
        linhas = ["", "[[estado]]", f"nome = {_s(valor.nome)}"]
        if valor.inicial:
            linhas.append("inicial = true")
    else:
        linhas = ["", "[[parametro]]", f"nome = {_s(valor.nome)}"]
        if valor.unidade:
            linhas.append(f"unidade = {_s(valor.unidade)}")
        linhas += [f"{chave} = {_n(numero)}" for chave, numero in (("minimo", valor.minimo), ("maximo", valor.maximo), ("inicial", valor.inicial))
                   if numero is not None]
    if valor.salvar:
        linhas.append("salvar = true")
    return linhas


def _botao(botao: Botao) -> list[str]:
    linhas = ["", "[[botao]]", f"no = {_s(botao.no)}", f"nome = {_s(botao.nome)}", f"tipo = {_s(botao.tipo)}"]
    for chave in ("estado", "acao", "requer", "bloqueado", "evento"):
        if getattr(botao, chave):
            linhas.append(f"{chave} = {_s(getattr(botao, chave))}")
    linhas += [f"curso_mm = {_n(botao.curso_mm)}", f"curso_eixo = {_s(botao.curso_eixo)}"]
    return linhas


def _s(texto: str) -> str:
    """String básica do TOML, com escapes."""
    saida = []
    for c in texto:
        if c == "\\":
            saida.append("\\\\")
        elif c == '"':
            saida.append('\\"')
        elif ord(c) < 32 or ord(c) == 127:
            saida.append(f"\\u{ord(c):04X}")
        else:
            saida.append(c)
    return '"' + "".join(saida) + '"'


def _n(numero: float | bool) -> str:
    """Número do TOML: inteiro sem casas, decimal com ponto; booleano em minúsculas."""
    if isinstance(numero, bool):
        return "true" if numero else "false"
    # O Blender guarda float de 32 bits (0.52 vira 0.5199999809); seis casas bastam para metros, graus e quilos.
    numero = round(float(numero), 6)
    if numero.is_integer():
        return str(int(numero))
    return repr(numero)
