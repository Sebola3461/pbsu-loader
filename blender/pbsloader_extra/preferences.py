import os

import bpy
from bpy.props import StringProperty
from bpy.types import AddonPreferences


class PbsxPreferences(AddonPreferences):
    bl_idname = __package__

    extra_cli_path: StringProperty(
        name="extra.exe", subtype="FILE_PATH",
        description="Ferramenta de linha de comando do Extra. Vazio: variável PBSX_EXTRA_CLI ou a pasta do repositório",
    )
    buses_dir: StringProperty(
        name="Pasta buses do jogo", subtype="DIR_PATH",
        description="Usada quando a pasta do pacote está vazia: o pacote vai para <buses>/<nome>",
    )

    def draw(self, context):
        for name in ("extra_cli_path", "buses_dir"):
            self.layout.prop(self, name)


class _Defaults:
    extra_cli_path = os.environ.get("PBSX_EXTRA_CLI", "")
    buses_dir = ""


def get():
    entry = bpy.context.preferences.addons.get(__package__)
    return entry.preferences if entry else _Defaults()


def register():
    bpy.utils.register_class(PbsxPreferences)


def unregister():
    bpy.utils.unregister_class(PbsxPreferences)
