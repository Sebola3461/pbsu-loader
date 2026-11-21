import bpy
from bpy.props import BoolProperty, CollectionProperty, EnumProperty, FloatProperty, IntProperty, StringProperty
from bpy.types import PropertyGroup

from . import signals

KIND_POINTER = "POINTER"
KIND_LIGHT = "LIGHT"
KIND_VISIBLE = "VISIBLE"
KIND_MATERIAL = "MATERIAL"
KIND_CLIP = "CLIP"
KIND_PART = "PART"

KIND_ITEMS = (
    (KIND_POINTER, "Ponteiro", "Gira, move ou escala o nó conforme um número, com curva por pontos"),
    (KIND_LIGHT, "Luz (emissivo)", "Liga o nó e/ou a emissão de um material por uma condição"),
    (KIND_VISIBLE, "Visível", "Mostra ou esconde as peças do nó por uma condição"),
    (KIND_MATERIAL, "Material", "Anima a emissão ou o deslocamento de textura de um material"),
    (KIND_CLIP, "Clipe", "Action do Blender: o sinal escolhe o tempo do clipe, de 0 a 1"),
    (KIND_PART, "Parte", "Estados com clipe: porta, tampa, janela"),
)
# Seção do rig.toml de cada tipo (contrato-rig v1).
SECTION_OF_KIND = {
    KIND_POINTER: "ponteiros", KIND_LIGHT: "luzes", KIND_VISIBLE: "visiveis",
    KIND_MATERIAL: "materiais", KIND_CLIP: "clipes", KIND_PART: "partes",
}
CURVE_KINDS = (KIND_POINTER, KIND_CLIP)

ACTION_ITEMS = (
    ("girar", "Girar", "Graus, regra da mão direita do Blender"),
    ("mover", "Mover", "Metros"),
    ("escalar", "Escalar", "Fator (1 = tamanho do modelo)"),
)
AXIS_ITEMS = tuple((a, a.upper(), "Eixo local do objeto" if len(a) == 1 else "Eixo local invertido") for a in ("x", "y", "z", "-x", "-y", "-z"))
MATERIAL_PROPERTY_ITEMS = (
    ("emissao", "Emissão", "Multiplica a emissão do material"),
    ("uvX", "UV em X", "Desloca a textura base em X, em repetições"),
    ("uvY", "UV em Y", "Desloca a textura base em Y, em repetições"),
)

# Lógico entra na curva como 0 ou 1.
_CURVE_SIGNAL_ITEMS = signals.enum_items(("numero", "logico"))


class RigPoint(PropertyGroup):
    signal_value: FloatProperty(name="Entrada", description="Valor do sinal neste ponto da curva")
    output: FloatProperty(name="Saída", description="Graus, metros, escala ou tempo do clipe neste ponto")


class RigBinding(PropertyGroup):
    kind: EnumProperty(name="Tipo", items=KIND_ITEMS, default=KIND_POINTER)
    section: StringProperty(name="Nome", description="Nome da seção no rig.toml; único por tipo")
    signal_choice: EnumProperty(name="Sinal", items=_CURVE_SIGNAL_ITEMS, default="veiculo.velocidadeKmh")
    signal_custom: StringProperty(name="Expressão", description="Sinal ou expressão numérica, por exemplo estado.tampa ou veiculo.velocidadeKmh / 3.6")
    action: EnumProperty(name="Ação", items=ACTION_ITEMS, default="girar")
    axis: EnumProperty(name="Eixo", items=AXIS_ITEMS, default="z")
    points: CollectionProperty(type=RigPoint)
    points_index: IntProperty()
    spring: FloatProperty(name="Mola (s)", min=0.0, max=5.0, default=0.0, description="Agulha com inércia: 2ª ordem, passa ~10% e volta. Exclui Suavizar")
    smooth: FloatProperty(name="Suavizar (s)", min=0.0, max=5.0, default=0.0, description="Resposta de 1ª ordem, constante de tempo. Exclui Mola")
    interior: BoolProperty(name="Só no interior", default=False, description="Só avalia com a câmera dentro ou a menos de 15 m (economiza CPU)")
    condition: StringProperty(name="Quando", description="Condição lógica, por exemplo: pedais.freioDeMaoPuxado e veiculo.eletrica")
    light_node: BoolProperty(name="Liga e desliga o nó", default=True, description="Modo objeto: liga e desliga o nó e os filhos")
    material: StringProperty(name="Material", description="Alvo por material: pega todas as peças que usam o material")
    intensity: StringProperty(name="Intensidade", description="Expressão numérica de 0 a 1 que multiplica a emissão acesa (só com material); vazio = 1")
    material_property: EnumProperty(name="Propriedade", items=MATERIAL_PROPERTY_ITEMS, default="emissao")
    value: StringProperty(name="Valor", description="Expressão numérica")
    clip: StringProperty(name="Clipe", description="Nome da action do Blender")
    state_start: StringProperty(name="Estado inicial", default="fechada")
    state_end: StringProperty(name="Estado final", default="aberta")
    duration_s: FloatProperty(name="Duração (s)", min=0.0, max=60.0, default=0.0, description="Tempo para ir de um estado ao outro; 0 = duração do clipe")

    @property
    def signal_name(self):
        return self.signal_custom if self.signal_choice == "CUSTOM" else self.signal_choice


CLASSES = (RigPoint, RigBinding)


def register():
    for cls in CLASSES:
        bpy.utils.register_class(cls)
    bpy.types.Object.pbsx_rig = CollectionProperty(type=RigBinding)
    bpy.types.Object.pbsx_rig_index = IntProperty()


def unregister():
    del bpy.types.Object.pbsx_rig_index
    del bpy.types.Object.pbsx_rig
    for cls in reversed(CLASSES):
        bpy.utils.unregister_class(cls)
