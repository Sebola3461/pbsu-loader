# Mesmos limites do extra doctor (ExtraCli/Doctor.cs), que mede o modelo já convertido (+Y para cima, frente em +Z).
# Aqui valem nos eixos do Blender: frente em -Y, esquerda em +X, alto em +Z.
import re
from collections import Counter

from mathutils import Vector

from . import game_names, materials, scene_model
from .report import IssueList

MODEL_FILE = "modelo.glb"
PIVOT_TOLERANCE_M = 0.05
WHEEL_SYMMETRY_TOLERANCE_M = 0.05
WHEEL_RADIUS_RANGE_M = (0.2, 0.8)
GROUND_TOLERANCE_M = 0.1
LENGTH_RANGE_M = (4.0, 30.0)
MAX_PRIMITIVES_HINT = 400
TEXTURE_HARD_LIMIT = 4096
SCALE_TOLERANCE = 1e-4
LIST_LIMIT = 5

PACKAGE_ID_RX = re.compile(r"^[a-z0-9]([a-z0-9.-]*[a-z0-9])?$")
SEMVER_RX = re.compile(r"^\d+\.\d+\.\d+$")


def validate(context, require_folder=False):
    issues = IssueList()
    settings = context.scene.pbsx
    objects, excluded = scene_model.classify(context)
    _publish_excluded(settings, excluded, issues)
    members = scene_model.pointers(objects)
    depsgraph = context.evaluated_depsgraph_get()
    parts = scene_model.game_parts(objects)

    _package_fields(settings, issues, require_folder)
    _scene_units(context, issues)
    meshes = [o for o in objects if o.type == "MESH"]
    body = _body_bounds(meshes, members, depsgraph)
    if body is None:
        issues.error(MODEL_FILE, "o modelo não tem nenhuma malha", "Confira a coleção do ônibus e se os objetos estão visíveis.")
    else:
        length = body.size.y
        if length < LENGTH_RANGE_M[0] or length > LENGTH_RANGE_M[1]:
            issues.warning(MODEL_FILE, f"o modelo mede {length:.3g} m de comprimento", "Confira a escala (1 unidade = 1 metro) e a frente (-Y).")

    _game_names(objects, parts, issues)
    _wheels(parts, members, depsgraph, issues, settings)
    _steering(parts, members, depsgraph, issues, settings)
    _doors(parts, issues)
    _transforms(meshes, issues)
    _primitives(meshes, issues)
    _textures(materials.used_materials(objects), settings.texture_max_size, issues)
    return issues


def _package_fields(settings, issues, require_folder):
    if require_folder and not settings.package_dir:
        issues.error("pacote.toml", "escolha a pasta do pacote", "É a pasta do ônibus dentro de buses do jogo.")
    if not PACKAGE_ID_RX.match(settings.package_id):
        issues.error("pacote.toml", f"id \"{settings.package_id}\" inválido", "Use só minúsculas, números, ponto e hífen (autor.nome).")
    elif "." not in settings.package_id:
        issues.hint("pacote.toml", f"id \"{settings.package_id}\" sem o autor", "O formato é autor.nome, por exemplo fulano.torino2014.")
    if not settings.display_name.strip():
        issues.error("pacote.toml", "o nome do pacote está vazio")
    if not SEMVER_RX.match(settings.version):
        issues.error("pacote.toml", f"versão \"{settings.version}\" não é semver", "Use três números, por exemplo 1.0.0.")


def _scene_units(context, issues):
    if abs(context.scene.unit_settings.scale_length - 1.0) > SCALE_TOLERANCE:
        issues.error(MODEL_FILE, "a escala da unidade da cena não é 1", "O Extra espera 1 unidade = 1 metro (Cena > Unidades).")


def _body_bounds(meshes, members, depsgraph):
    boxes = [b for b in (scene_model.tree_bounds(o, members, depsgraph) for o in meshes) if b is not None]
    if not boxes:
        return None
    low = Vector(tuple(min(b.low[i] for b in boxes) for i in range(3)))
    high = Vector(tuple(max(b.high[i] for b in boxes) for i in range(3)))
    return scene_model.Bounds(low, high)


def _game_names(objects, parts, issues):
    counts = Counter(p.node_name for p in parts)
    for name, total in counts.items():
        if total > 1:
            issues.error(MODEL_FILE, f"{total} objetos com o nome do jogo {name}", "Cada peça do jogo existe uma vez; troque a marca de um deles.")
    part_objects = {p.obj.as_pointer() for p in parts}
    for obj in objects:
        if obj.as_pointer() in part_objects:
            continue
        embedded = game_names.embedded_game_name(obj.name)
        if embedded:
            issues.warning(MODEL_FILE, f"o objeto \"{obj.name}\" tem \"{embedded}\" no nome, e o jogo liga peças por trecho do nome",
                           "Renomeie para o jogo não usar esta peça no lugar da marcada.")
        suffix = game_names.GAME_SUFFIX_RX.search(obj.name)
        if suffix:
            issues.warning(MODEL_FILE, f"o objeto \"{obj.name}\" tem \"{suffix.group(0)}\" no nome, que o jogo interpreta (tile, GPS ou detalhe)",
                           "Renomeie para não mudar o comportamento da peça.")


def _wheels(parts, members, depsgraph, issues, settings):
    found = {}
    for part in parts:
        match = game_names.WHEEL_RX.fullmatch(part.node_name)
        if not match:
            continue
        tag = match.group(1) + match.group(2) + match.group(3)
        box = scene_model.tree_bounds(part.obj, members, depsgraph)
        if box is None:
            issues.error(MODEL_FILE, f"a roda {part.node_name} não tem malha", "Marque o objeto que tem a malha, ou um pai dela.")
            continue
        found[tag] = (part, box)
    for tag in ("fl", "fr", "rl", "rr"):
        if tag not in found:
            issues.error(MODEL_FILE, f"falta a roda {game_names.wheel_node_name(tag)}", "O jogo liga as rodas pelo nome; sem ela a roda some.")
    for tag, (part, box) in found.items():
        center = box.center
        offset = (part.obj.matrix_world.translation - center).length
        _pivot_issue(issues, part.obj, offset, "da roda", settings)
        radius = max(box.size.y, box.size.z) / 2
        if radius < WHEEL_RADIUS_RANGE_M[0] or radius > WHEEL_RADIUS_RANGE_M[1]:
            issues.warning(MODEL_FILE, f"a roda {part.node_name} tem raio {radius:.3g} m", "Confira a escala.")
    if found:
        ground = min(box.center.z - max(box.size.y, box.size.z) / 2 for _, box in found.values())
        if abs(ground) > GROUND_TOLERANCE_M:
            issues.warning(MODEL_FILE, f"o chão (base das rodas) está em z = {ground:.3g} m", "O jogo espera o chão em z = 0.")
    _wheel_layout(found, issues, settings)


def _wheel_layout(found, issues, settings):
    front_left, front_right, rear_left = (found.get(t) for t in ("fl", "fr", "rl"))
    ahead, left = scene_model.front_sign(settings), scene_model.left_sign(settings)
    axis = "+Y" if ahead > 0 else "-Y"
    if front_left and rear_left and (front_left[1].center.y - rear_left[1].center.y) * ahead < 0:
        issues.error(MODEL_FILE, "as rodas dianteiras estão atrás das traseiras: o ônibus está de ré",
                     f"A cena está com a frente em {axis}; confira \"Frente no Blender\" no painel.")
    if front_left and front_right:
        left_x, right_x = front_left[1].center.x, front_right[1].center.x
        if (left_x - right_x) * left < 0:
            issues.error(MODEL_FILE, "a roda esquerda está à direita: o modelo está espelhado",
                         f"Com a frente em {axis}, a esquerda do ônibus fica no {'-X' if left < 0 else '+X'}.")
        if abs(left_x + right_x) > WHEEL_SYMMETRY_TOLERANCE_M:
            issues.warning(MODEL_FILE, f"as rodas dianteiras não são simétricas em X ({left_x:.3g} e {right_x:.3g})", "O ônibus vai puxar para um lado.")


def _pivot_issue(issues, obj, offset, what, settings):
    if offset <= PIVOT_TOLERANCE_M:
        return
    text = f"a origem de \"{obj.name}\" está a {offset:.3g} m do centro {what}"
    if settings.auto_center_wheels and scene_model.can_center(obj):
        issues.hint(MODEL_FILE, text, "A exportação centraliza sozinha (o .blend não muda).")
    else:
        why = "tem filhos ou modificadores" if not scene_model.can_center(obj) else "a opção de centralizar está desligada"
        issues.error(MODEL_FILE, text + f": a peça gira fora do eixo e {why}",
                     "Ponha a origem no centro da malha (Centralizar origens, ou à mão).")


def _publish_excluded(settings, excluded, issues):
    settings.excluded.clear()
    for obj, reason in excluded:
        line = settings.excluded.add()
        line.name, line.reason = obj.name, reason
    above = [o.name for o, r in excluded if r.startswith("fora do volume")]
    if above:
        issues.warning(MODEL_FILE, f"{len(above)} objeto(s) fora do volume do ônibus ficaram de fora do GLB: {_names(above)}",
                       "Provavelmente sobras de exportação de outro jogo. A lista completa está no painel Fora do GLB.")


def _steering(parts, members, depsgraph, issues, settings):
    steering = next((p for p in parts if p.node_name == game_names.STEERING_NODE), None)
    if steering is None:
        issues.warning(MODEL_FILE, f"o modelo não tem o nó {game_names.STEERING_NODE}", "Sem ele, o volante não gira.")
        return
    box = scene_model.tree_bounds(steering.obj, members, depsgraph)
    if box is None:
        issues.warning(MODEL_FILE, f"o nó {steering.node_name} não tem malha", "O jogo gira o nó, mas não há o que ver.")
        return
    offset = (steering.obj.matrix_world.translation - box.center).length
    _pivot_issue(issues, steering.obj, offset, "do volante", settings)


def _doors(parts, issues):
    leaves = {}
    for part in parts:
        match = game_names.DOOR_RX.fullmatch(part.node_name)
        if match:
            leaves.setdefault((match.group(1), int(match.group(2))), set()).add(int(match.group(3)))
    for (side, number), numbers in sorted(leaves.items()):
        if 1 not in numbers:
            issues.error(MODEL_FILE, f"a porta {number} ({'direita' if side == 'r' else 'esquerda'}) não tem a folha 1",
                         "Sem a folha 1 a porta não abre; marque a folha 1 antes da 2.")


def _transforms(meshes, issues):
    scaled, mirrored = [], []
    for obj in meshes:
        matrix = obj.matrix_world
        if any(abs(s - 1.0) > SCALE_TOLERANCE for s in matrix.to_scale()):
            scaled.append(obj.name)
        if matrix.determinant() < 0:
            mirrored.append(obj.name)
    if scaled:
        issues.warning(MODEL_FILE, f"{len(scaled)} objeto(s) com escala diferente de 1: {_names(scaled)}",
                       "Aplique a escala (Ctrl+A > Escala); o pivô da roda e do volante depende disso.")
    if mirrored:
        issues.warning(MODEL_FILE, f"{len(mirrored)} objeto(s) com escala negativa: {_names(mirrored)}", "Aplique a escala; sem isso as faces podem sair viradas.")


def _primitives(meshes, issues):
    total = 0
    empty_slots, ngons, bare = [], [], []
    for obj in meshes:
        if obj.data.uv_layers and any(len(p.vertices) > 4 for p in obj.data.polygons):
            ngons.append(obj.name)
        used = {s.material.name for s in obj.material_slots if s.material}
        total += max(1, len(used))
        if not obj.material_slots:
            bare.append(obj.name)
        if any(s.material is None for s in obj.material_slots):
            empty_slots.append(obj.name)
    if ngons:
        issues.hint(MODEL_FILE, f"{len(ngons)} objeto(s) com polígonos de mais de 4 lados e UV: {_names(ngons)}",
                    "São triangulados só na exportação, para as tangentes saírem; o .blend não muda.")
    if bare:
        issues.hint(MODEL_FILE, f"{len(bare)} objeto(s) sem nenhum material: {_names(bare)}",
                    "Podem ser proxy de colisão ou referência (blueprint). Marque Excluir do GLB se não fizerem parte do ônibus.")
    if empty_slots:
        issues.warning(MODEL_FILE, f"{len(empty_slots)} objeto(s) com slot de material vazio: {_names(empty_slots)}", "Atribua um material ou apague o slot.")
    if total > MAX_PRIMITIVES_HINT:
        issues.hint(MODEL_FILE, f"{total} primitivas (cada uma é pelo menos uma chamada de desenho)", "Junte peças que usam o mesmo material.")


def _textures(used_materials, max_size, issues):
    seen, missing = set(), []
    for material in used_materials:
        for image in materials.material_images(material):
            if image.name in seen:
                continue
            seen.add(image.name)
            width, height = image.size
            if width == 0 or height == 0:
                missing.append(image)
                continue
            if max(width, height) > TEXTURE_HARD_LIMIT:
                issues.warning(MODEL_FILE, f"{image.name} tem {width}×{height}",
                               f"Texturas acima de {TEXTURE_HARD_LIMIT} pesam na memória de vídeo; o build reduz para {max_size}.")
            elif max(width, height) > max_size:
                issues.hint(MODEL_FILE, f"{image.name} tem {width}×{height}", f"O build reduz para {max_size} ([texturas] tamanhoMaximo).")
            if (width & (width - 1)) or (height & (height - 1)):
                issues.hint(MODEL_FILE, f"{image.name} tem {width}×{height}, fora de potência de 2", "Mipmaps de potência de 2 filtram melhor.")
    if missing:
        sample = "; ".join(f"{i.name} ({i.filepath})" for i in missing[:3])
        issues.warning(MODEL_FILE, f"{len(missing)} textura(s) ausente(s) no disco: {sample}{' ...' if len(missing) > 3 else ''}",
                       "Esses materiais saem só com a cor. Aponte os arquivos (Arquivo > Recursos externos > Encontrar arquivos ausentes) ou empacote as imagens.")


def _names(names):
    shown = ", ".join(names[:LIST_LIMIT])
    return shown + (f" e mais {len(names) - LIST_LIMIT}" if len(names) > LIST_LIMIT else "")
