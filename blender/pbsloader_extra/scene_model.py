# Frente do ônibus em -Y, esquerda em +X, alto em +Z. O exportador glTF converte para +Y para cima e o extra build
# gira a frente, então o plugin não gira nada.
from contextlib import contextmanager
from dataclasses import dataclass
from uuid import uuid4

import bpy
from mathutils import Matrix, Vector

from . import game_names

MODEL_TYPES = {"MESH", "EMPTY", "ARMATURE"}
MAX_BODY_HEIGHT_M = 4.5


@dataclass
class Bounds:
    low: Vector
    high: Vector

    @property
    def center(self):
        return (self.low + self.high) / 2

    @property
    def size(self):
        return self.high - self.low


@dataclass
class GamePart:
    obj: object
    node_name: str
    marked: bool       # False quando o objeto já tinha o nome do jogo à mão


def front_sign(settings):
    """+1 quando a frente do ônibus aponta para +Y no Blender, -1 para -Y."""
    return 1 if settings.front_axis == "POS_Y" else -1


def left_sign(settings):
    """Sinal de X do lado esquerdo: oposto ao da frente em Y (mão direita, Z para cima)."""
    return -front_sign(settings)


def _has_game_role(obj):
    return node_name_for_mark(obj) is not None or game_names.is_exact_game_name(obj.name)


def classify(context):
    """Separa os objetos do GLB dos que ficam de fora, cada um com o motivo. hide_render sozinho não exclui."""
    settings = context.scene.pbsx
    pool = settings.bus_collection.all_objects if settings.bus_collection else context.scene.objects
    in_layer = context.view_layer.objects
    depsgraph = context.evaluated_depsgraph_get()
    ground = _ground_level(pool, depsgraph)
    included, excluded = [], []
    for obj in pool:
        if obj.type not in MODEL_TYPES:
            continue
        if obj.name not in in_layer or not obj.visible_get(view_layer=context.view_layer):
            excluded.append((obj, "oculto na viewport"))
        elif obj.pbsx.kind == game_names.KIND_EXCLUDE:
            excluded.append((obj, "marca Excluir do GLB"))
        elif obj.type == "EMPTY" and not obj.children and not _has_game_role(obj):
            excluded.append((obj, "vazio sem filhos"))
        elif _above_body(obj, depsgraph, ground):
            excluded.append((obj, f"fora do volume do ônibus (acima de {MAX_BODY_HEIGHT_M:g} m)"))
        else:
            included.append(obj)
    return included, excluded


def _ground_level(pool, depsgraph):
    """Chão do ônibus: a base das rodas, marcadas ou com nome do jogo; sem rodas, z = 0."""
    lows = []
    for obj in pool:
        name = node_name_for_mark(obj) or (obj.name if game_names.is_exact_game_name(obj.name) else "")
        if not game_names.WHEEL_RX.fullmatch(name):
            continue
        members = {o.as_pointer() for o in (obj, *obj.children_recursive)}
        box = tree_bounds(obj, members, depsgraph)
        if box is not None:
            lows.append(box.low.z)
    return min(lows) if lows else 0.0


def _above_body(obj, depsgraph, ground):
    box = tree_bounds(obj, {obj.as_pointer()}, depsgraph) if obj.type == "MESH" else None
    return box is not None and box.low.z - ground > MAX_BODY_HEIGHT_M


def export_objects(context):
    return classify(context)[0]


def node_name_for_mark(obj):
    mark = obj.pbsx
    if mark.kind == game_names.KIND_WHEEL:
        return game_names.wheel_node_name(mark.wheel_position)
    if mark.kind == game_names.KIND_STEERING:
        return game_names.STEERING_NODE
    if mark.kind == game_names.KIND_SPEED_POINTER:
        return game_names.SPEED_POINTER_NODE
    if mark.kind == game_names.KIND_RPM_POINTER:
        return game_names.RPM_POINTER_NODE
    if mark.kind == game_names.KIND_DOOR:
        return game_names.door_node_name(mark.door_side, mark.door_number, mark.door_leaf)
    return None


def game_parts(objects):
    parts = []
    for obj in objects:
        name = node_name_for_mark(obj)
        if name:
            parts.append(GamePart(obj, name, True))
        elif game_names.is_exact_game_name(obj.name):
            parts.append(GamePart(obj, obj.name, False))
    return parts


def tree_bounds(obj, members, depsgraph):
    low = Vector((float("inf"),) * 3)
    high = Vector((float("-inf"),) * 3)
    found = False
    for item in (obj, *obj.children_recursive):
        if item.type != "MESH" or item.as_pointer() not in members:
            continue
        evaluated = item.evaluated_get(depsgraph)
        for corner in evaluated.bound_box:
            point = evaluated.matrix_world @ Vector(corner)
            for axis in range(3):
                low[axis] = min(low[axis], point[axis])
                high[axis] = max(high[axis], point[axis])
            found = True
    return Bounds(low, high) if found else None


@contextmanager
def triangulated_for_export(objects):
    """Polígonos de mais de 4 lados com UV não ganham tangentes no exportador; um Triangulate temporário resolve."""
    added = []
    try:
        for obj in objects:
            if obj.type == "MESH" and obj.data.uv_layers and not obj.data.shape_keys and any(len(p.vertices) > 4 for p in obj.data.polygons):
                modifier = obj.modifiers.new("pbsx-triangulate", "TRIANGULATE")
                modifier.keep_custom_normals = True
                added.append((obj, modifier))
        yield len(added)
    finally:
        for obj, modifier in added:
            obj.modifiers.remove(modifier)


def _scale_is_unit(obj):
    return all(abs(c - 1.0) < 1e-6 for c in obj.scale)


def _cannot_apply(obj):
    if obj.type != "MESH" or obj.children or obj.data.shape_keys:
        return "tem filhos, shape keys ou não é malha"
    if any(m.type == "ARMATURE" for m in obj.modifiers) or obj.find_armature():
        return "está ligada a um rig (armature)"
    return None


def _flip_faces(mesh):
    """Mesh.flip_normals não existe em todas as versões do Blender; o bmesh serve em qualquer uma."""
    if hasattr(mesh, "flip_normals"):
        mesh.flip_normals()
        return
    import bmesh
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.reverse_faces(bm, faces=bm.faces)
    bm.to_mesh(mesh)
    bm.free()


def apply_scale(obj):
    """Aplica a escala local à malha. Escala negativa inverte a ordem dos vértices; flip_normals() devolve as faces para fora.
    Malha compartilhada: se todos os usuários têm a mesma escala, aplica uma vez e preserva o instanciamento.
    Devolve 'ok', 'flipped' ou um texto com o motivo de não ter aplicado."""
    if _scale_is_unit(obj):
        return "ok"
    reason = _cannot_apply(obj)
    if reason:
        return reason
    users = [o for o in bpy.data.objects if o.type == "MESH" and o.data == obj.data]
    same_scale = all(tuple(round(c, 6) for c in o.scale) == tuple(round(c, 6) for c in obj.scale) for o in users)
    if len(users) > 1 and not same_scale:
        obj.data = obj.data.copy()
        users = [obj]
    elif len(users) > 1 and any(_cannot_apply(o) for o in users):
        return "a malha é compartilhada com objeto que não aceita aplicar"
    scale = obj.scale.copy()
    negative = scale[0] * scale[1] * scale[2] < 0
    obj.data.transform(Matrix.Diagonal((*scale, 1.0)))
    for user in users:
        user.scale = (1.0, 1.0, 1.0)
    if negative:
        _flip_faces(obj.data)
    return "flipped" if negative else "ok"


def center_origin(obj, members, depsgraph):
    """Põe a origem no centro da caixa da peça sem mover a malha; devolve a distância andada, ou None se não deu."""
    if obj.children or obj.modifiers:
        return None
    box = tree_bounds(obj, members, depsgraph)
    if box is None:
        return None
    delta = box.center - obj.matrix_world.translation
    if delta.length < 1e-4:
        return 0.0
    if obj.data.users > 1:
        obj.data = obj.data.copy()
    obj.data.transform(Matrix.Translation(-(obj.matrix_world.to_3x3().inverted() @ delta)))
    world = obj.matrix_world.copy()
    world.translation += delta
    obj.matrix_world = world
    return delta.length


def needs_centered_origin(node_name):
    return bool(game_names.WHEEL_RX.fullmatch(node_name)) or node_name == game_names.STEERING_NODE


def can_center(obj):
    return not obj.children and not obj.modifiers


@contextmanager
def centered_for_export(context, parts):
    """Roda e volante exportam com a origem no centro da malha; o desenho do .blend não muda."""
    saved = []
    try:
        for part in parts:
            obj = part.obj
            if not needs_centered_origin(part.node_name) or not can_center(obj):
                continue
            original = obj.data
            saved.append((obj, original, obj.matrix_basis.copy(), original.copy()))
            obj.data = saved[-1][3]
            context.view_layer.update()
            center_origin(obj, {obj.as_pointer()}, context.evaluated_depsgraph_get())
        context.view_layer.update()
        yield len(saved)
    finally:
        for obj, original, basis, copy in saved:
            obj.data = original
            obj.matrix_basis = basis
            bpy.data.meshes.remove(copy)
        context.view_layer.update()


def pointers(objects):
    return {o.as_pointer() for o in objects}


@contextmanager
def game_node_names(parts):
    renamed = [p for p in parts if p.marked]
    originals = [(p.obj, p.obj.name) for p in renamed]
    try:
        # Nome temporário primeiro: se dois objetos trocassem entre si, o Blender acrescentaria .001.
        for part in renamed:
            part.obj.name = "pbsx-" + uuid4().hex
        for part in renamed:
            part.obj.name = part.node_name
        for part in renamed:
            if part.obj.name != part.node_name:
                raise RuntimeError(f"não consegui nomear {part.obj.name!r} como {part.node_name!r}: outro objeto já usa o nome")
        yield
    finally:
        for obj, _ in originals:
            obj.name = "pbsx-" + uuid4().hex
        for obj, original in originals:
            obj.name = original
