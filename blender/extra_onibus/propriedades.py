"""Propriedades guardadas no .blend: o papel de cada objeto e os dados do pacote na cena."""
import bpy
from bpy.props import (BoolProperty, CollectionProperty, EnumProperty, FloatProperty, FloatVectorProperty, IntProperty,
                       PointerProperty, StringProperty)

PAPEIS = [
    ("NENHUM", "Nenhum", "Só aparece no modelo"),
    ("RODA", "Roda", "Uma roda do ônibus"),
    ("VOLANTE", "Volante", "Gira com a direção"),
    ("PORTA", "Folha de porta", "Uma folha de uma porta de passageiros"),
    ("BANCO", "Banco", "Lugar de passageiro sentado"),
    ("JUNTA", "Junta", "Pivô da articulação entre duas partes"),
    ("BOTAO", "Botão", "Botão clicável do painel"),
    ("ANIMAR", "Animação", "Ponteiro, alavanca ou luz que segue o estado"),
    ("TELA", "Tela", "Tela do painel desenhada por script Lua"),
]
POSICOES_RODA = [
    ("dianteira_esquerda", "Dianteira esquerda", ""), ("dianteira_direita", "Dianteira direita", ""),
    ("traseira_esquerda", "Traseira esquerda", ""), ("traseira_direita", "Traseira direita", ""),
    ("parte_esquerda", "Parte: esquerda", "Eixo de uma parte do articulado"), ("parte_direita", "Parte: direita", "Eixo de uma parte do articulado"),
]
EIXOS = [(e, e, "") for e in ("x", "y", "z", "-x", "-y", "-z")]


class ExtraObjeto(bpy.types.PropertyGroup):
    papel: EnumProperty(name="Papel no Extra", items=PAPEIS, default="NENHUM")
    roda_posicao: EnumProperty(name="Posição", items=POSICOES_RODA)
    parte: IntProperty(name="Parte", description="1 = primeira parte depois da frente", min=1, max=2, default=1)
    voltas: FloatProperty(name="Voltas de batente a batente", min=0.5, max=8, default=2.5)
    porta_lado: EnumProperty(name="Lado", items=[("direito", "Direito", ""), ("esquerdo", "Esquerdo", "")])
    porta_numero: IntProperty(name="Porta nº", description="Ordem da porta no lado, da frente para trás", min=1, max=6, default=1)
    porta_folha: IntProperty(name="Folha", min=1, max=2, default=1)
    porta_uso: EnumProperty(name="Uso", items=[("entrada", "Entrada", ""), ("saida", "Saída", ""), ("ambas", "Ambas", "")])
    botao_nome: StringProperty(name="Nome na dica")
    botao_tipo: EnumProperty(name="Tipo", items=[("alternar", "Alternar", "Cada clique inverte"), ("pressionar", "Pressionar", "Ativo enquanto segura")])
    botao_estado: StringProperty(name="Estado", description="Estado do ônibus que o botão liga e desliga")
    botao_acao: EnumProperty(name="Ação do jogo", items=[("", "Nenhuma", ""), ("partida", "Partida", ""), ("eletrica", "Elétrica", ""), ("freio_de_mao", "Freio de mão", "")])
    botao_requer: StringProperty(name="Trava (requer)", description="Expressão; o botão só funciona com ela verdadeira")
    botao_bloqueado: StringProperty(name="Texto da trava")
    botao_evento: StringProperty(name="Evento", description="Entregue a ao_evento() dos scripts das telas")
    botao_curso_mm: FloatProperty(name="Afunda (mm)", min=0, max=50, default=3)
    botao_curso_eixo: EnumProperty(name="Afunda no eixo", items=EIXOS, default="-y")
    anim_tipo: EnumProperty(name="Tipo", items=[("girar", "Girar", ""), ("mover", "Mover", ""), ("mostrar", "Mostrar", "")])
    anim_eixo: EnumProperty(name="Eixo local", items=EIXOS, default="y")
    anim_valor: StringProperty(name="Valor", description="Expressão do estado, ex.: jogo.rpm")
    anim_de: FloatVectorProperty(name="Entrada de/até", size=2, default=(0.0, 1.0))
    anim_para: FloatVectorProperty(name="Saída de/até", size=2, default=(0.0, 1.0), description="Graus (girar) ou mm (mover)")
    anim_suavizar: FloatProperty(name="Suavizar (s)", min=0, max=10, default=0.2)
    tela_largura: IntProperty(name="Largura (px)", min=16, max=1024, default=256)
    tela_altura: IntProperty(name="Altura (px)", min=16, max=1024, default=128)
    tela_script: StringProperty(name="Script", description="Caminho do .lua dentro da pasta do pacote", default="scripts/tela.lua")
    tela_hz: FloatProperty(name="Atualizações por segundo", min=1, max=30, default=10)


class ExtraValor(bpy.types.PropertyGroup):
    nome: StringProperty(name="Nome", default="painel.estado")
    tipo: EnumProperty(name="Tipo", items=[("estado", "Estado (sim/não)", ""), ("parametro", "Parâmetro (número)", "")])
    salvar: BoolProperty(name="Salvar entre sessões")
    inicial_ligado: BoolProperty(name="Começa ligado")
    inicial: FloatProperty(name="Inicial")
    unidade: StringProperty(name="Unidade")


class ExtraParte(bpy.types.PropertyGroup):
    massa_kg: FloatProperty(name="Massa (kg)", min=500, max=40000, default=7000)
    colecao: PointerProperty(name="Coleção", type=bpy.types.Collection, description="Tudo que se move com esta parte")


class ExtraClipe(bpy.types.PropertyGroup):
    acao: PointerProperty(name="Ação", type=bpy.types.Action)
    quando: StringProperty(name="Toca quando", description="Expressão; para a frente quando fica verdadeira, volta quando fica falsa")
    velocidade: FloatProperty(name="Velocidade", min=0.05, max=20, default=1)


class ExtraCena(bpy.types.PropertyGroup):
    id: StringProperty(name="Id", default="meu-onibus")
    nome: StringProperty(name="Nome", default="Meu ônibus")
    autor: StringProperty(name="Autor")
    versao: StringProperty(name="Versão", default="1.0.0")
    chassi: EnumProperty(name="Chassi", items=[("rigido", "Rígido", ""), ("articulado", "Articulado", ""), ("biarticulado", "Biarticulado", "")])
    massa_kg: FloatProperty(name="Massa da frente (kg)", min=1000, max=60000, default=11000)
    tracao: EnumProperty(name="Tração", items=[("empurrador", "Empurrador", ""), ("puxador", "Puxador", "")])
    raio_m: FloatProperty(name="Raio das rodas (m)", min=0.2, max=1.5, default=0.5)
    pasta: StringProperty(name="Pasta do pacote", subtype="DIR_PATH", description="Pasta do ônibus em mods/buses")
    valores: CollectionProperty(type=ExtraValor)
    valor_ativo: IntProperty()
    partes: CollectionProperty(type=ExtraParte)
    parte_ativa: IntProperty()
    clipes: CollectionProperty(type=ExtraClipe)
    clipe_ativo: IntProperty()


CLASSES = (ExtraObjeto, ExtraValor, ExtraParte, ExtraClipe, ExtraCena)


def registrar():
    for classe in CLASSES:
        bpy.utils.register_class(classe)
    bpy.types.Object.extra_onibus = PointerProperty(type=ExtraObjeto)
    bpy.types.Scene.extra_onibus = PointerProperty(type=ExtraCena)


def desregistrar():
    del bpy.types.Scene.extra_onibus
    del bpy.types.Object.extra_onibus
    for classe in reversed(CLASSES):
        bpy.utils.unregister_class(classe)
