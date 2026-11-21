import bpy
from bpy.props import (
    BoolProperty, CollectionProperty, EnumProperty, FloatProperty, IntProperty, PointerProperty, StringProperty,
)
from bpy.types import PropertyGroup

from . import game_names, limits

MATERIAL_TYPES = (
    ("AUTO", "Automático", "Deduz do Principled BSDF: emissão, transmissão ou verniz"),
    ("padrao", "Padrão", "Extra/Standard"),
    ("plastico", "Plástico", "Extra/Standard com normal de detalhe"),
    ("pintura", "Pintura", "Extra/Paint: verniz, flocos e camadas"),
    ("vidro", "Vidro", "Extra/Glass"),
    ("emissivo", "Emissivo", "Extra/Standard com emissão em nits"),
)


def _range(*path):
    low, high, default = limits.number_range(*path)
    return {"min": low, "max": high}, default


def _float(name, description, *path, **extra):
    bounds, default = _range(*path)
    return FloatProperty(name=name, description=description, default=default, **bounds, **extra)


class ReportLine(PropertyGroup):
    level: StringProperty()
    text: StringProperty()


class ExcludedLine(PropertyGroup):
    name: StringProperty()
    reason: StringProperty()


class PbsxSettings(PropertyGroup):
    package_dir: StringProperty(
        name="Pasta", subtype="DIR_PATH",
        description="Pasta do ônibus dentro de buses do jogo; o extra build grava o .ini ao lado dela",
    )
    bus_collection: PointerProperty(
        name="Coleção", type=bpy.types.Collection,
        description="Só os objetos dela vão para o GLB. Vazio: tudo o que está visível na cena",
    )
    package_id: StringProperty(name="Id", default="autor.onibus", description="autor.nome: minúsculas, números, ponto e hífen")
    display_name: StringProperty(name="Nome", default="Meu ônibus", description="Nome que aparece para o jogador")
    author: StringProperty(name="Autor", default="")
    version: StringProperty(name="Versão", default=limits.default("versao"), description="Semver, por exemplo 1.0.0")
    template: EnumProperty(
        name="Chassi", items=[(t, t, "") for t in limits.choices("chassi", "template")],
        default=limits.default("chassi", "template"),
    )
    mass_kg: _float("Massa (kg)", "Massa do veículo", "chassi", "massaKg")
    wheel_mass_kg: _float("Massa da roda (kg)", "Massa de cada roda", "rodas", "massaKg")
    suspension_travel_m: _float("Curso da suspensão (m)", "Curso da suspensão", "rodas", "suspensaoM")
    steering_tilt_degrees: _float("Inclinação da coluna (graus)", "Em torno do X", "volante", "inclinacaoGraus")
    steering_turns: _float("Voltas do volante", "De batente a batente", "volante", "voltasTotais")
    steering_axis: EnumProperty(
        name="Eixo do volante", items=[(a, a.upper(), "") for a in limits.choices("volante", "eixo")],
        default=limits.default("volante", "eixo"),
    )
    texture_max_size: IntProperty(
        name="Lado máximo da textura", default=limits.default("texturas", "tamanhoMaximo"),
        min=limits.number_range("texturas", "tamanhoMaximo")[0], max=limits.number_range("texturas", "tamanhoMaximo")[1],
    )
    anisotropy: IntProperty(
        name="Anisotropia", default=limits.default("texturas", "anisotropia"),
        min=limits.number_range("texturas", "anisotropia")[0], max=limits.number_range("texturas", "anisotropia")[1],
    )
    normal_directx: BoolProperty(
        name="Normais DirectX", default=False,
        description="Mapas normais com o verde para baixo (Substance, 3ds Max). Blender usa o verde para cima",
    )
    front_axis: EnumProperty(
        name="Frente no Blender", default="NEG_Y",
        items=[("NEG_Y", "-Y (padrão do Blender)", "Frente do ônibus em -Y, esquerda em +X"),
               ("POS_Y", "+Y", "Frente do ônibus em +Y, esquerda em -X (modelos vindos do OMSI 2, por exemplo)")],
    )
    auto_center_wheels: BoolProperty(
        name="Centralizar rodas e volante ao exportar", default=True,
        description="O jogo gira a peça em volta da origem do nó. Com a origem fora do centro da malha a roda balança e a posição no wheels1 sai deslocada. A cena volta ao que era depois da exportação",
    )
    overwrite_edited_toml: BoolProperty(
        name="Sobrescrever TOML editado à mão", default=False,
        description="Vale para a próxima exportação só. Sem isto, o plugin não toca num pacote.toml ou materiais.toml alterado à mão; o anterior vira .bak com data",
    )
    report: CollectionProperty(type=ReportLine)
    excluded: CollectionProperty(type=ExcludedLine)


class PbsxObjectMark(PropertyGroup):
    kind: EnumProperty(name="Função", items=game_names.KIND_ITEMS, default=game_names.KIND_NONE)
    wheel_position: EnumProperty(name="Roda", items=game_names.WHEEL_POSITIONS, default="fl")
    door_side: EnumProperty(name="Lado", items=game_names.DOOR_SIDES, default="RIGHT")
    door_number: IntProperty(name="Número da porta", default=1, min=1, max=game_names.MAX_DOOR_NUMBER)
    door_leaf: IntProperty(name="Folha", default=1, min=1, max=game_names.MAX_DOOR_LEAF, description="Folha 1 gira na borda dianteira, folha 2 na traseira")
    door_entrance: BoolProperty(name="Entrada", default=limits.default("portas", "*", "entrada"), description="Passageiros entram por ela (vale a folha 1)")
    door_exit: BoolProperty(name="Saída", default=limits.default("portas", "*", "saida"), description="Passageiros saem por ela (vale a folha 1)")
    door_open_degrees: _float("Abertura (graus)", "Quanto a folha gira (vale a folha 1)", "portas", "*", "aberturaGraus")
    door_open_seconds: _float("Tempo para abrir (s)", "Vale a folha 1", "portas", "*", "tempoAberturaS")
    door_close_seconds: _float("Tempo para fechar (s)", "Vale a folha 1", "portas", "*", "tempoFechamentoS")


class PbsxMaterial(PropertyGroup):
    kind: EnumProperty(name="Tipo", items=MATERIAL_TYPES, default="AUTO")
    normal_directx: BoolProperty(name="Normal DirectX", default=False, description="Só este material tem o verde para baixo")
    interior: BoolProperty(name="Peça do salão", default=False, description="Reflete a sonda interior, não a de fora")
    detail_normal: StringProperty(name="Normal de detalhe", subtype="FILE_PATH", description="PNG dentro da pasta do pacote (plástico)")
    detail_scale: FloatProperty(name="Força do detalhe", default=1.0, min=0.0, max=4.0)
    detail_tiling: FloatProperty(name="Repetição do detalhe", default=8.0, min=0.01, max=1000.0)
    flake_amount: FloatProperty(name="Flocos", default=0.0, min=0.0, max=1.0)
    flake_scale: FloatProperty(name="Escala dos flocos", default=1.0, min=0.01, max=100.0)
    layer_0: StringProperty(name="Camada 1", subtype="FILE_PATH", description="Máscara RGBA dentro da pasta do pacote")
    layer_1: StringProperty(name="Camada 2", subtype="FILE_PATH")
    layer_2: StringProperty(name="Camada 3", subtype="FILE_PATH")
    layer_3: StringProperty(name="Camada 4", subtype="FILE_PATH")
    dirt_map: StringProperty(name="Mapa de sujeira", subtype="FILE_PATH")
    dirt_amount: FloatProperty(name="Sujeira", default=0.0, min=0.0, max=1.0)
    rain_amount: FloatProperty(name="Chuva", default=0.0, min=0.0, max=1.0)
    coat_amount: FloatProperty(name="Verniz", default=0.9, min=0.0, max=1.0, description="Usado quando o material não tem Principled BSDF")
    coat_roughness: FloatProperty(name="Rugosidade do verniz", default=0.05, min=0.0, max=1.0, description="Usado quando o material não tem Principled BSDF")
    glass_transmission: FloatProperty(name="Transmissão", default=0.6, min=0.0, max=1.0, description="Usado quando o material não tem Principled BSDF")
    use_surface_override: BoolProperty(
        name="Forçar metal e rugosidade", default=False,
        description="Vale só na exportação; o material do Blender não muda. Útil em modelo de outro jogo, que vem com metal 0 e rugosidade 0,5",
    )
    surface_metal: FloatProperty(name="Metal", default=1.0, min=0.0, max=1.0)
    surface_roughness: FloatProperty(name="Rugosidade", default=0.3, min=0.0, max=1.0)
    nits_override: FloatProperty(name="Nits", default=0.0, min=0.0, max=1000000.0, description="0: não grava nits e o Extra usa o emissiveFactor do GLB")


CLASSES = (ReportLine, ExcludedLine, PbsxSettings, PbsxObjectMark, PbsxMaterial)


def register():
    for cls in CLASSES:
        bpy.utils.register_class(cls)
    bpy.types.Scene.pbsx = PointerProperty(type=PbsxSettings)
    bpy.types.Object.pbsx = PointerProperty(type=PbsxObjectMark)
    bpy.types.Material.pbsx = PointerProperty(type=PbsxMaterial)


def unregister():
    del bpy.types.Material.pbsx
    del bpy.types.Object.pbsx
    del bpy.types.Scene.pbsx
    for cls in reversed(CLASSES):
        bpy.utils.unregister_class(cls)
