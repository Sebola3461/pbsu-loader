import bpy
from bpy.types import Panel, UIList

from . import game_names, rig_writer
from . import rig_properties as rp

KIND_ICONS = {
    rp.KIND_POINTER: "DRIVER_ROTATIONAL_DIFFERENCE", rp.KIND_LIGHT: "LIGHT", rp.KIND_VISIBLE: "HIDE_OFF",
    rp.KIND_MATERIAL: "MATERIAL", rp.KIND_CLIP: "ACTION", rp.KIND_PART: "ARMATURE_DATA",
}
KIND_LABELS = {kind: label for kind, label, _ in rp.KIND_ITEMS}


class PBSX_UL_rig(UIList):
    def draw_item(self, context, layout, data, item, icon, active_data, active_propname, index):
        layout.label(text=item.section or "(sem nome)", icon=KIND_ICONS[item.kind])
        layout.label(text=KIND_LABELS[item.kind])


class PBSX_UL_rig_points(UIList):
    def draw_item(self, context, layout, data, item, icon, active_data, active_propname, index):
        row = layout.row(align=True)
        row.prop(item, "signal_value", text="Entrada")
        row.prop(item, "output", text="Saída")


class PBSX_PT_rig(Panel):
    bl_idname = "PBSX_PT_rig"
    bl_label = "Rig (objeto ativo)"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "PBSU Extra"

    @classmethod
    def poll(cls, context):
        return context.active_object is not None

    def draw(self, context):
        layout = self.layout
        obj = context.active_object
        node = rig_writer.node_name(obj)
        layout.label(text="Nó no GLB: " + node, icon="OBJECT_DATA")
        if game_names.is_game_pointer(node):
            layout.label(text="Ponteiro do jogo: o rig não manda aqui.", icon="ERROR")
        row = layout.row()
        row.template_list("PBSX_UL_rig", "", obj, "pbsx_rig", obj, "pbsx_rig_index", rows=3)
        column = row.column(align=True)
        for kind, label, _ in rp.KIND_ITEMS:
            column.operator("pbsx.rig_add", text="", icon=KIND_ICONS[kind]).kind = kind
        column.operator("pbsx.rig_remove", text="", icon="REMOVE")
        layout.operator("pbsx.rig_light_per_material", icon="LIGHT")
        if not len(obj.pbsx_rig):
            layout.label(text="Use os botões ao lado: ponteiro, luz, visível, material, clipe ou parte.")
            return
        binding = obj.pbsx_rig[obj.pbsx_rig_index]
        layout.prop(binding, "kind")
        layout.prop(binding, "section")
        getattr(self, "_draw_" + binding.kind.lower())(layout, binding)

    @staticmethod
    def _signal(layout, binding):
        layout.prop(binding, "signal_choice")
        if binding.signal_choice == "CUSTOM":
            layout.prop(binding, "signal_custom")

    @staticmethod
    def _curve(layout, binding, label):
        layout.label(text=label)
        row = layout.row()
        row.template_list("PBSX_UL_rig_points", "", binding, "points", binding, "points_index", rows=3)
        column = row.column(align=True)
        column.operator("pbsx.rig_point_add", text="", icon="ADD")
        column.operator("pbsx.rig_point_remove", text="", icon="REMOVE")
        column.operator("pbsx.rig_curve_reset", text="", icon="FILE_REFRESH")
        row = layout.row(align=True)
        row.prop(binding, "smooth")
        row.prop(binding, "spring")

    def _draw_pointer(self, layout, binding):
        self._signal(layout, binding)
        row = layout.row(align=True)
        row.prop(binding, "action", text="")
        row.prop(binding, "axis", text="")
        self._curve(layout, binding, "Curva (entrada -> saída); vazia = saída igual à entrada")
        layout.prop(binding, "interior")

    def _draw_light(self, layout, binding):
        layout.prop(binding, "condition")
        layout.prop(binding, "light_node")
        layout.prop_search(binding, "material", bpy.data, "materials", text="Material")
        if binding.material:
            layout.prop(binding, "intensity")

    def _draw_visible(self, layout, binding):
        layout.prop(binding, "condition")

    def _draw_material(self, layout, binding):
        layout.prop_search(binding, "material", bpy.data, "materials", text="Material")
        layout.prop(binding, "material_property")
        layout.prop(binding, "value")

    def _draw_clip(self, layout, binding):
        self._signal(layout, binding)
        layout.prop_search(binding, "clip", bpy.data, "actions", text="Clipe")
        self._curve(layout, binding, "Curva (entrada -> tempo do clipe, 0 a 1)")

    def _draw_part(self, layout, binding):
        layout.prop_search(binding, "clip", bpy.data, "actions", text="Clipe")
        layout.prop(binding, "condition")
        row = layout.row(align=True)
        row.prop(binding, "state_start", text="")
        row.prop(binding, "state_end", text="")
        layout.prop(binding, "duration_s")


CLASSES = (PBSX_UL_rig, PBSX_UL_rig_points, PBSX_PT_rig)


def register():
    for cls in CLASSES:
        bpy.utils.register_class(cls)


def unregister():
    for cls in reversed(CLASSES):
        bpy.utils.unregister_class(cls)
