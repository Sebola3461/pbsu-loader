import re

import bpy
from bpy.props import EnumProperty
from bpy.types import Operator

from . import rig_properties, signals

DEFAULT_CONDITION = {rig_properties.KIND_LIGHT: "veiculo.eletrica", rig_properties.KIND_VISIBLE: "veiculo.eletrica", rig_properties.KIND_PART: "portas.porta1"}
DEFAULT_ANGLE_SPAN = 270.0


def _unique_section(obj, base, kind=None):
    """Seção única por tipo no arquivo todo: confere as ligações de todos os objetos da cena."""
    used = {b.section for o in bpy.data.objects for b in o.pbsx_rig if kind is None or b.kind == kind}
    name, number = base, 2
    while name in used:
        name, number = f"{base}{number}", number + 1
    return name


def _section_base(obj):
    cleaned = re.sub(r"[^A-Za-z0-9_-]+", "_", obj.name).strip("_").lower()
    return cleaned or "peca"


def _default_curve(binding):
    low, high = signals.numeric_range(binding.signal_name) or (0.0, 1.0)
    ends = (0.0, 1.0) if binding.kind == rig_properties.KIND_CLIP else (-DEFAULT_ANGLE_SPAN / 2, DEFAULT_ANGLE_SPAN / 2)
    for value, output in ((low, ends[0]), (high, ends[1])):
        point = binding.points.add()
        point.signal_value, point.output = value, output


class PBSX_OT_rig_add(Operator):
    bl_idname = "pbsx.rig_add"
    bl_label = "Adicionar ao rig"
    bl_description = "Acrescenta uma ligação do objeto ativo a um sinal do jogo"
    bl_options = {"REGISTER", "UNDO"}

    kind: EnumProperty(items=rig_properties.KIND_ITEMS, default=rig_properties.KIND_POINTER)

    @classmethod
    def poll(cls, context):
        return context.active_object is not None

    def execute(self, context):
        obj = context.active_object
        binding = obj.pbsx_rig.add()
        binding.kind = self.kind
        binding.section = _unique_section(obj, _section_base(obj), self.kind)
        if self.kind in rig_properties.CURVE_KINDS:
            _default_curve(binding)
        elif self.kind in DEFAULT_CONDITION:
            binding.condition = DEFAULT_CONDITION[self.kind]
        elif self.kind == rig_properties.KIND_MATERIAL:
            binding.value = "se(veiculo.eletrica, 1, 0)"
        obj.pbsx_rig_index = len(obj.pbsx_rig) - 1
        return {"FINISHED"}


class PBSX_OT_rig_remove(Operator):
    bl_idname = "pbsx.rig_remove"
    bl_label = "Remover ligação"
    bl_options = {"REGISTER", "UNDO"}

    @classmethod
    def poll(cls, context):
        obj = context.active_object
        return obj is not None and len(obj.pbsx_rig) > 0

    def execute(self, context):
        obj = context.active_object
        obj.pbsx_rig.remove(obj.pbsx_rig_index)
        obj.pbsx_rig_index = max(0, min(obj.pbsx_rig_index, len(obj.pbsx_rig) - 1))
        return {"FINISHED"}


class PBSX_OT_rig_point_add(Operator):
    bl_idname = "pbsx.rig_point_add"
    bl_label = "Ponto"
    bl_description = "Acrescenta um ponto à curva, depois do último"
    bl_options = {"REGISTER", "UNDO"}

    @classmethod
    def poll(cls, context):
        obj = context.active_object
        return obj is not None and len(obj.pbsx_rig) > 0

    def execute(self, context):
        binding = context.active_object.pbsx_rig[context.active_object.pbsx_rig_index]
        last = binding.points[-1] if len(binding.points) else None
        point = binding.points.add()
        if last is not None:
            point.signal_value, point.output = last.signal_value + 1.0, last.output
        binding.points_index = len(binding.points) - 1
        return {"FINISHED"}


class PBSX_OT_rig_point_remove(Operator):
    bl_idname = "pbsx.rig_point_remove"
    bl_label = "Tirar ponto"
    bl_options = {"REGISTER", "UNDO"}

    @classmethod
    def poll(cls, context):
        obj = context.active_object
        return obj is not None and len(obj.pbsx_rig) > 0 and len(obj.pbsx_rig[obj.pbsx_rig_index].points) > 0

    def execute(self, context):
        binding = context.active_object.pbsx_rig[context.active_object.pbsx_rig_index]
        binding.points.remove(binding.points_index)
        binding.points_index = max(0, min(binding.points_index, len(binding.points) - 1))
        return {"FINISHED"}


class PBSX_OT_rig_curve_reset(Operator):
    bl_idname = "pbsx.rig_curve_reset"
    bl_label = "Curva da faixa do sinal"
    bl_description = "Refaz a curva com dois pontos: início e fim da faixa típica do sinal"
    bl_options = {"REGISTER", "UNDO"}

    @classmethod
    def poll(cls, context):
        obj = context.active_object
        return obj is not None and len(obj.pbsx_rig) > 0

    def execute(self, context):
        binding = context.active_object.pbsx_rig[context.active_object.pbsx_rig_index]
        binding.points.clear()
        _default_curve(binding)
        return {"FINISHED"}


class PBSX_OT_rig_light_per_material(Operator):
    bl_idname = "pbsx.rig_light_per_material"
    bl_label = "Uma luz por material"
    bl_description = "Cria uma ligação de luz para cada material do objeto (a lanterna de um objeto só com vários materiais)"
    bl_options = {"REGISTER", "UNDO"}

    @classmethod
    def poll(cls, context):
        obj = context.active_object
        return obj is not None and obj.type == "MESH" and any(s.material for s in obj.material_slots)

    def execute(self, context):
        obj = context.active_object
        created = 0
        with_faces = {p.material_index for p in obj.data.polygons}   # slot sem faces não existe no GLB
        for name in dict.fromkeys(s.material.name for i, s in enumerate(obj.material_slots) if s.material and i in with_faces):
            if any(b.kind == rig_properties.KIND_LIGHT and b.material == name for b in obj.pbsx_rig):
                continue
            binding = obj.pbsx_rig.add()
            binding.kind = rig_properties.KIND_LIGHT
            binding.material = name
            binding.light_node = False
            binding.condition = DEFAULT_CONDITION[rig_properties.KIND_LIGHT]
            binding.section = _unique_section(obj, re.sub(r"[^A-Za-z0-9_-]+", "_", name).strip("_").lower() or "luz", rig_properties.KIND_LIGHT)
            created += 1
        self.report({"INFO"}, f"{created} luz(es) criada(s); ajuste a condição de cada uma")
        return {"FINISHED"}


CLASSES = (PBSX_OT_rig_light_per_material, PBSX_OT_rig_add, PBSX_OT_rig_remove, PBSX_OT_rig_point_add, PBSX_OT_rig_point_remove, PBSX_OT_rig_curve_reset)


def register():
    for cls in CLASSES:
        bpy.utils.register_class(cls)


def unregister():
    for cls in reversed(CLASSES):
        bpy.utils.unregister_class(cls)
