import bpy
import textwrap

from bpy.types import Panel

from . import game_names
from .materials import principled_node, resolve_type
from .scene_model import node_name_for_mark

REPORT_ICONS = {"erro": "CANCEL", "aviso": "ERROR", "dica": "INFO", "info": "CHECKMARK"}
REPORT_LINES_SHOWN = 30
WRAP_COLUMNS = 38


class _SidebarPanel(Panel):
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "PBSU Extra"


class PBSX_PT_package(_SidebarPanel):
    bl_idname = "PBSX_PT_package"
    bl_label = "Pacote"

    def draw(self, context):
        settings = context.scene.pbsx
        layout = self.layout
        for name in ("package_dir", "bus_collection", "front_axis", "auto_center_wheels", "package_id", "display_name", "author", "version", "template", "mass_kg"):
            layout.prop(settings, name)
        layout.separator()
        layout.operator("pbsx.apply_scales", icon="FIXED_SIZE")
        layout.operator("pbsx.center_origins", icon="PIVOT_BOUNDBOX")
        layout.operator("pbsx.validate", icon="CHECKMARK")
        layout.operator("pbsx.export_package", icon="EXPORT")
        layout.operator("pbsx.send_to_game", icon="PLAY")
        layout.prop(settings, "overwrite_edited_toml")


class PBSX_PT_settings(_SidebarPanel):
    bl_idname = "PBSX_PT_settings"
    bl_label = "Chassi e texturas"
    bl_parent_id = "PBSX_PT_package"
    bl_options = {"DEFAULT_CLOSED"}

    def draw(self, context):
        settings = context.scene.pbsx
        for name in ("wheel_mass_kg", "suspension_travel_m", "steering_tilt_degrees", "steering_turns", "steering_axis",
                     "texture_max_size", "anisotropy", "normal_directx"):
            self.layout.prop(settings, name)


class PBSX_PT_report(_SidebarPanel):
    bl_idname = "PBSX_PT_report"
    bl_label = "Relatório"

    def draw(self, context):
        lines = context.scene.pbsx.report
        if not len(lines):
            self.layout.label(text="Nada ainda. Valide ou exporte.")
            return
        column = self.layout.column(align=True)
        for line in list(lines)[:REPORT_LINES_SHOWN]:
            for index, chunk in enumerate(textwrap.wrap(line.text, WRAP_COLUMNS) or [""]):
                column.label(text=chunk, icon=REPORT_ICONS.get(line.level, "INFO") if index == 0 else "BLANK1")
        if len(lines) > REPORT_LINES_SHOWN:
            column.label(text=f"... e mais {len(lines) - REPORT_LINES_SHOWN} (veja o console)")


class PBSX_PT_excluded(_SidebarPanel):
    bl_idname = "PBSX_PT_excluded"
    bl_label = "Fora do GLB"
    bl_options = {"DEFAULT_CLOSED"}

    def draw(self, context):
        lines = context.scene.pbsx.excluded
        if not len(lines):
            self.layout.label(text="Nada fora (valide para atualizar).")
            return
        column = self.layout.column(align=True)
        for line in list(lines)[:REPORT_LINES_SHOWN]:
            for index, chunk in enumerate(textwrap.wrap(f"{line.name}: {line.reason}", WRAP_COLUMNS)):
                column.label(text=chunk, icon="HIDE_ON" if index == 0 else "BLANK1")
        if len(lines) > REPORT_LINES_SHOWN:
            column.label(text=f"... e mais {len(lines) - REPORT_LINES_SHOWN}")


class PBSX_PT_mark(_SidebarPanel):
    bl_idname = "PBSX_PT_mark"
    bl_label = "Marca do jogo (objeto ativo)"

    @classmethod
    def poll(cls, context):
        return context.active_object is not None

    def draw(self, context):
        obj = context.active_object
        mark = obj.pbsx
        layout = self.layout
        layout.prop(mark, "kind")
        if mark.kind == game_names.KIND_WHEEL:
            layout.prop(mark, "wheel_position")
        elif mark.kind in (game_names.KIND_SPEED_POINTER, game_names.KIND_RPM_POINTER):
            layout.label(text="Ponteiro do jogo (pelo .ini): o rig não manda aqui.", icon="INFO")
        elif mark.kind == game_names.KIND_DOOR:
            for name in ("door_side", "door_number", "door_leaf"):
                layout.prop(mark, name)
            if mark.door_leaf == 1:
                for name in ("door_entrance", "door_exit", "door_open_degrees", "door_open_seconds", "door_close_seconds"):
                    layout.prop(mark, name)
        name = node_name_for_mark(obj)
        if name:
            layout.label(text=f"Nome no jogo: {name}", icon="LINKED")
        elif game_names.is_exact_game_name(obj.name):
            layout.label(text="O nome do objeto já é do jogo", icon="LINKED")


class PBSX_PT_material(Panel):
    bl_idname = "PBSX_PT_material"
    bl_label = "Material do Extra"
    bl_space_type = "PROPERTIES"
    bl_region_type = "WINDOW"
    bl_context = "material"

    @classmethod
    def poll(cls, context):
        return context.material is not None

    def draw(self, context):
        material = context.material
        settings = material.pbsx
        layout = self.layout
        layout.prop(settings, "kind")
        layout.prop(settings, "normal_directx")
        layout.prop(settings, "interior")
        layout.prop(settings, "use_surface_override")
        if settings.use_surface_override:
            layout.prop(settings, "surface_metal")
            layout.prop(settings, "surface_roughness")
        kind = resolve_type(material, principled_node(material))
        layout.label(text=f"Vai como: {kind}")
        fields = {
            "plastico": ("detail_normal", "detail_scale", "detail_tiling"),
            "pintura": ("coat_amount", "coat_roughness", "flake_amount", "flake_scale", "layer_0", "layer_1", "layer_2", "layer_3"),
            "vidro": ("glass_transmission", "dirt_map", "dirt_amount", "rain_amount"),
            "emissivo": ("nits_override",),
        }.get(kind, ())
        for name in fields:
            layout.prop(settings, name)


CLASSES = (PBSX_PT_package, PBSX_PT_settings, PBSX_PT_report, PBSX_PT_excluded, PBSX_PT_mark, PBSX_PT_material)


def register():
    for cls in CLASSES:
        bpy.utils.register_class(cls)


def unregister():
    for cls in reversed(CLASSES):
        bpy.utils.unregister_class(cls)
