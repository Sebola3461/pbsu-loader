import bpy
from bpy.types import Operator

from . import exporter, game_names, scene_model, validation


def publish(context, issues, info=()):
    lines = context.scene.pbsx.report
    lines.clear()
    for text in info:
        item = lines.add()
        item.level, item.text = exporter.INFO_LEVEL, text
    for issue in issues.sorted():
        item = lines.add()
        item.level, item.text = issue.level, issue.text()


class PBSX_OT_validate(Operator):
    bl_idname = "pbsx.validate"
    bl_label = "Validar"
    bl_description = "Confere o modelo com os mesmos limites do extra doctor"

    def execute(self, context):
        issues = validation.validate(context)
        publish(context, issues, ["Validação: " + issues.summary()])
        self.report({"ERROR" if issues.has_errors else "INFO"}, issues.summary())
        return {"FINISHED"}


class _ExportBase:
    runner = None

    def execute(self, context):
        result = type(self).runner(context)
        publish(context, result.issues, result.info)
        self.report({"INFO" if result.ok else "ERROR"}, (result.info[0] if result.ok and result.info else result.issues.summary()))
        return {"FINISHED" if result.ok else "CANCELLED"}


class PBSX_OT_export_package(_ExportBase, Operator):
    bl_idname = "pbsx.export_package"
    bl_label = "Exportar pacote"
    bl_description = "Grava modelo.glb, pacote.toml e materiais.toml na pasta do pacote"
    runner = staticmethod(exporter.export_package)


class PBSX_OT_send_to_game(_ExportBase, Operator):
    bl_idname = "pbsx.send_to_game"
    bl_label = "Enviar ao jogo"
    bl_description = "Exporta o pacote e roda o extra build na pasta do ônibus"
    runner = staticmethod(exporter.send_to_game)


class PBSX_OT_center_origins(Operator):
    bl_idname = "pbsx.center_origins"
    bl_label = "Centralizar origens (rodas e volante)"
    bl_description = "Põe a origem de cada roda e do volante no centro da malha, sem mover o desenho"
    bl_options = {"REGISTER", "UNDO"}

    def execute(self, context):
        objects = scene_model.export_objects(context)
        members = scene_model.pointers(objects)
        depsgraph = context.evaluated_depsgraph_get()
        moved, skipped = [], []
        for part in scene_model.game_parts(objects):
            if not (game_names.WHEEL_RX.fullmatch(part.node_name) or part.node_name == game_names.STEERING_NODE):
                continue
            distance = scene_model.center_origin(part.obj, members, depsgraph)
            (skipped if distance is None else moved).append(part.obj.name)
        if skipped:
            self.report({"WARNING"}, f"Sem ajuste (tem filhos, modificadores ou malha): {', '.join(skipped)}")
        self.report({"INFO"}, f"{len(moved)} peça(s) com a origem no centro")
        return {"FINISHED"}


class PBSX_OT_apply_scales(Operator):
    bl_idname = "pbsx.apply_scales"
    bl_label = "Aplicar escalas"
    bl_description = "Aplica a escala dos objetos do ônibus; escala negativa também desvira as faces"
    bl_options = {"REGISTER", "UNDO"}

    def execute(self, context):
        done, flipped, refused = [], [], []
        for obj in scene_model.export_objects(context):
            result = scene_model.apply_scale(obj)
            if result == "flipped":
                flipped.append(obj.name)
            elif result == "ok":
                done.append(obj.name)
            else:
                refused.append(f"{obj.name} ({result})")
        from_parent = [o.name for o in scene_model.export_objects(context) if o.type == "MESH" and any(abs(c - 1.0) > 1e-4 for c in o.matrix_world.to_scale())]
        if from_parent:
            self.report({"WARNING"}, f"Escala vem do pai (aplique no pai): {', '.join(from_parent)}")
        if flipped:
            self.report({"WARNING"}, f"Escala negativa aplicada, faces desviradas: {', '.join(flipped)}")
        if refused:
            self.report({"WARNING"}, f"Sem aplicar: {', '.join(refused)}")
        self.report({"INFO"}, "Escalas aplicadas")
        return {"FINISHED"}


CLASSES = (PBSX_OT_apply_scales, PBSX_OT_center_origins, PBSX_OT_validate, PBSX_OT_export_package, PBSX_OT_send_to_game)


def register():
    for cls in CLASSES:
        bpy.utils.register_class(cls)


def unregister():
    for cls in reversed(CLASSES):
        bpy.utils.unregister_class(cls)
