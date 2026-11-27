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
    tela_script: StringProperty(name="Script", subtype="FILE_PATH", description="Arquivo .lua da tela; a exportação o copia para scripts/ do pacote")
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


class ExtraFisica(bpy.types.PropertyGroup):
    """Espelha fisica.Fisica (mesmos nomes); os padrões são os do O-500U de teste."""
    marcha_lenta_rpm: FloatProperty(name="Marcha lenta (rpm)", min=300, max=1500, default=600)
    corte_rpm: FloatProperty(name="Corte (rpm)", min=800, max=8000, default=2450)
    inercia_kgm2: FloatProperty(name="Inércia (kg·m²)", min=0.1, max=50, default=2.2)
    torque: StringProperty(name="Curva de torque", description='Pares "rpm:N·m" separados por espaço',
                           default="600:420 800:580 1000:810 1200:950 1600:950 1800:915 2000:875 2200:830 2400:740 2500:650")
    cambio: EnumProperty(name="Câmbio", items=[("automatico", "Automático", ""), ("manual", "Manual", "")])
    relacoes: StringProperty(name="Relações", description="Da 1ª à última, separadas por espaço", default="3.43 2.01 1.42 1.00 0.83 0.59")
    re: FloatProperty(name="Ré", min=0.1, max=20, default=4.84)
    troca_s: FloatProperty(name="Tempo de troca (s)", min=0, max=3, default=0.4)
    sobe_leve_kmh: StringProperty(name="Sobe com pé leve (km/h)", description="Uma velocidade por troca", default="13 22 32 45 55")
    sobe_fundo_kmh: StringProperty(name="Sobe com pé no fundo (km/h)", description="Uma velocidade por troca", default="18 33 48 68 84")
    histerese: FloatProperty(name="Histerese", min=0.3, max=0.95, default=0.7)
    kickdown: BoolProperty(name="Kickdown", default=True)
    multiplicacao_estol: FloatProperty(name="Multiplicação no estol", min=1, max=4, default=2.4)
    rpm_estol: FloatProperty(name="Rotação de estol", min=500, max=8000, default=1750)
    acoplamento: FloatProperty(name="Acoplamento", min=0.5, max=0.98, default=0.85)
    trava_desde_marcha: IntProperty(name="Trava do conversor desde a marcha", min=1, max=16, default=2)
    embreagem_torque_nm: FloatProperty(name="Embreagem (N·m)", min=100, max=20000, default=1400)
    retarder: BoolProperty(name="Retarder", default=True)
    retarder_niveis: IntProperty(name="Níveis", min=1, max=8, default=4)
    retarder_torque_nm: FloatProperty(name="Torque máximo (N·m)", min=100, max=20000, default=2500)
    diferencial: FloatProperty(name="Diferencial", min=1, max=20, default=5.857)
    freio_torque_nm: FloatProperty(name="Freio por roda (N·m, 0 = do jogo)", min=0, max=200000, default=0)
    freio_de_mao_nm: FloatProperty(name="Freio de mão (N·m, 0 = do jogo)", min=0, max=200000, default=0)
    suspensao: EnumProperty(name="Suspensão", items=[("ar", "A ar", ""), ("mola", "Mola", ""), ("jogo", "A do jogo", "")])
    mola_rigidez_kn_m: FloatProperty(name="Rigidez (kN/m)", min=10, max=2000, default=250)
    mola_amortecedor_kns_m: FloatProperty(name="Amortecedor (kN·s/m)", min=0.5, max=500, default=25)
    ar_frequencia_hz: FloatProperty(name="Frequência (Hz)", min=0.6, max=3, default=1.2)
    ar_amortecimento: FloatProperty(name="Amortecimento", min=0.05, max=1, default=0.3)
    ar_nivelamento_mm_s: FloatProperty(name="Nivelamento (mm/s)", min=1, max=200, default=15)
    ajoelhar_mm: FloatProperty(name="Ajoelhar (mm)", min=0, max=200, default=70)
    ajoelhar_lado: EnumProperty(name="Lado que ajoelha", items=[("direito", "Direito", ""), ("esquerdo", "Esquerdo", "")])
    ajoelhar_eixos: EnumProperty(name="Eixos que ajoelham", items=[("dianteiro", "Dianteiro", ""), ("todos", "Todos", "")])
    elevar_mm: FloatProperty(name="Elevar (mm)", min=0, max=200, default=60)
    articulacao_amortecimento_knms_rad: FloatProperty(name="Amortecimento da junta", min=0, max=300, default=40)
    articulacao_limite_graus: FloatProperty(name="Limite da junta (°)", min=5, max=55, default=45)
    arrefecimento: BoolProperty(name="Arrefecimento", default=True)
    radiador_kw_c: FloatProperty(name="Radiador (kW/°C)", min=0.1, max=20, default=2.8)
    ambiente_c: FloatProperty(name="Ambiente (°C)", min=-30, max=50, default=25)
    eletrico: BoolProperty(name="Elétrico", default=True)
    tensao_v: EnumProperty(name="Tensão", items=[("24", "24 V", ""), ("12", "12 V", "")])
    bateria_ah: FloatProperty(name="Bateria (Ah)", min=20, max=1000, default=170)
    alternador_a: FloatProperty(name="Alternador (A)", min=20, max=1000, default=150)
    combustivel: BoolProperty(name="Combustível", default=True)
    tanque_l: FloatProperty(name="Tanque (L)", min=20, max=2000, default=275)
    consumo_g_kwh: FloatProperty(name="Consumo específico (g/kWh)", min=150, max=400, default=205)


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
    gerar_fisica: BoolProperty(name="Gerar o fisica.toml pelo plugin", default=True,
                               description="Desligado, o plugin não mexe no fisica.toml que estiver na pasta")
    fisica: PointerProperty(type=ExtraFisica)
    som_guids: BoolProperty(name="Levar os arquivos de GUIDs", default=True,
                            description="Copia GUIDs.txt e .bank.guids junto com os bancos; dão nome aos eventos quando falta o Master.strings.bank")
    pasta_som: StringProperty(name="Bancos do FMOD", subtype="DIR_PATH",
                              description="Pasta de build do FMOD Studio (Build/Desktop); os .bank são copiados para som/ do pacote")
    valores: CollectionProperty(type=ExtraValor)
    valor_ativo: IntProperty()
    partes: CollectionProperty(type=ExtraParte)
    parte_ativa: IntProperty()
    clipes: CollectionProperty(type=ExtraClipe)
    clipe_ativo: IntProperty()


CLASSES = (ExtraObjeto, ExtraValor, ExtraParte, ExtraClipe, ExtraFisica, ExtraCena)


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
