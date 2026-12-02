"""Extra: ônibus. Marca as peças do ônibus no Blender e exporta o pacote do PBSLoader Extra."""
import bpy

from . import operadores, painel, propriedades


class ExtraPreferencias(bpy.types.AddonPreferences):
    bl_idname = __package__

    extra_tool: bpy.props.StringProperty(name="ExtraTool (extra.exe)", subtype="FILE_PATH",
                                         description="Para validar o pacote ao exportar")

    def draw(self, context):
        self.layout.prop(self, "extra_tool")


CLASSES = (ExtraPreferencias, *operadores.CLASSES, *painel.CLASSES)


def register():
    propriedades.registrar()
    for classe in CLASSES:
        bpy.utils.register_class(classe)


def unregister():
    for classe in reversed(CLASSES):
        bpy.utils.unregister_class(classe)
    propriedades.desregistrar()
