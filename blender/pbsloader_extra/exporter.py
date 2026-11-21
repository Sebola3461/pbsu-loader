import json
import os
import re
import shutil
import struct
import tomllib
from contextlib import contextmanager, nullcontext
from dataclasses import dataclass, field
from datetime import datetime

import bpy

from . import cli_bridge, game_names, limits, materials, preferences, scene_model, tomlwriter, validation
from .report import IssueList

# Preset travado: o extra build espera +Y para cima, tangentes MikkTSpace e modificadores aplicados.
# Animações ficam de fora porque o rig só chega na E2; um clipe no GLB poderia tocar sozinho no jogo.
LOCKED_GLTF_OPTIONS = {
    "export_format": "GLB",
    "export_yup": True,
    "export_apply": True,
    "export_tangents": True,
    "export_normals": True,
    "export_texcoords": True,
    "export_materials": "EXPORT",
    "export_image_format": "AUTO",
    "export_cameras": False,
    "export_lights": False,
    "export_animations": False,
    "export_extras": False,
    "export_current_frame": False,
    "export_unused_images": False,
    "export_unused_textures": False,
    "export_draco_mesh_compression_enable": False,
    "export_try_sparse_sk": False,
}
ESSENTIAL_OPTIONS = ("export_format", "export_yup", "export_apply", "export_tangents")
INFO_LEVEL = "info"


@dataclass
class ExportResult:
    folder: str = ""
    issues: IssueList = field(default_factory=IssueList)
    info: list = field(default_factory=list)
    ok: bool = False


def package_folder(settings):
    if settings.package_dir:
        return os.path.normpath(bpy.path.abspath(settings.package_dir))
    buses = preferences.get().buses_dir
    name = re.sub(r"[^\w .()-]", "", settings.display_name).strip(" .")
    if buses and name:
        return os.path.normpath(os.path.join(bpy.path.abspath(buses), name))
    return None


def _inside(path, folder):
    """Resolve links e junções dos dois lados: uma junção dentro do pacote que aponta para fora não passa."""
    target, root = os.path.realpath(path), os.path.realpath(folder)
    try:
        return os.path.commonpath([target, root]) == root
    except ValueError:
        return False


def _model_file_name(folder, issues):
    toml_path = os.path.join(folder, "pacote.toml")
    if not os.path.isfile(toml_path):
        return validation.MODEL_FILE
    try:
        with open(toml_path, "rb") as handle:
            declared = tomllib.load(handle).get("modelo", {}).get("arquivo")
    except (OSError, tomllib.TOMLDecodeError):
        return validation.MODEL_FILE
    if isinstance(declared, str) and declared.lower().endswith(".glb") and _inside(os.path.join(folder, declared), folder):
        return declared
    issues.warning("pacote.toml", "o [modelo] arquivo não é um .glb dentro da pasta; exportando como modelo.glb")
    return validation.MODEL_FILE


@contextmanager
def _selected(context, objects):
    layer = context.view_layer
    previous = [o for o in layer.objects if o.select_get(view_layer=layer)]
    active = layer.objects.active
    try:
        for obj in layer.objects:
            obj.select_set(False)
        for obj in objects:
            obj.select_set(True)
        yield
    finally:
        for obj in layer.objects:
            obj.select_set(False)
        for obj in previous:
            obj.select_set(True)
        layer.objects.active = active


@contextmanager
def _surface_overrides(objects, issues):
    """Metal e rugosidade forçados nos materiais marcados, só durante a exportação."""
    restore = []
    try:
        for material in materials.used_materials(objects):
            if not material.pbsx.use_surface_override:
                continue
            node = materials.principled_node(material)
            wanted = {"Metallic": material.pbsx.surface_metal, "Roughness": material.pbsx.surface_roughness}
            if node is not None:
                for name, value in wanted.items():
                    socket = node.inputs.get(name)
                    if socket is not None and socket.is_linked:
                        issues.warning("materiais.toml", f"{material.name}: {name} está ligado a uma textura e o valor forçado foi ignorado",
                                       "Desligue o nó ou deixe sem forçar.")
                    elif socket is not None:
                        restore.append((socket, "default_value", socket.default_value))
                        socket.default_value = value
            else:
                restore.append((material, "metallic", material.metallic))
                restore.append((material, "roughness", material.roughness))
                material.metallic, material.roughness = wanted["Metallic"], wanted["Roughness"]
        yield
    finally:
        for target, attribute, old in restore:
            setattr(target, attribute, old)


def _gltf_arguments(issues):
    available = {p.identifier for p in bpy.ops.export_scene.gltf.get_rna_type().properties}
    missing = [k for k in ESSENTIAL_OPTIONS if k not in available]
    if missing:
        issues.error("modelo.glb", f"o exportador glTF desta versão do Blender não tem {', '.join(missing)}", "Use o Blender 4.2 LTS ou mais novo.")
        return None
    return {k: v for k, v in LOCKED_GLTF_OPTIONS.items() if k in available}


def _export_glb(context, objects, parts, path, issues):
    settings = context.scene.pbsx
    arguments = _gltf_arguments(issues)
    if arguments is None:
        return False
    if not hasattr(bpy.ops.export_scene, "gltf"):
        issues.error("modelo.glb", "o exportador glTF do Blender está desligado", "Ative o add-on glTF 2.0 nas preferências.")
        return False
    try:
        # A centralização vem antes do Triangulate temporário: com um modificador na peça ela não se centraliza.
        centering = scene_model.centered_for_export(context, parts) if settings.auto_center_wheels else nullcontext()
        with scene_model.game_node_names(parts), _selected(context, objects), centering, \
                scene_model.triangulated_for_export(objects), _surface_overrides(objects, issues):
            result = bpy.ops.export_scene.gltf(filepath=path, use_selection=True, **arguments)
    except (RuntimeError, OSError) as error:
        issues.error("modelo.glb", f"a exportação falhou: {error}")
        return False
    if result != {"FINISHED"} or not os.path.isfile(path) or os.path.getsize(path) == 0:
        issues.error("modelo.glb", "o exportador glTF não gerou o arquivo")
        return False
    return True


def package_toml_text(settings, parts, model_name):
    body = tomlwriter.TomlBody()
    body.set("id", settings.package_id)
    body.set("nome", settings.display_name)
    body.set("autor", settings.author)
    body.set("versao", settings.version)
    body.set("tipo", "onibus")
    body.set("sdkMinimo", limits.sdk_minimum())
    body.set("extraMinimo", limits.extra_minimum())
    model = body.section("modelo")
    model.set("arquivo", model_name)
    if settings.front_axis == "POS_Y":
        model.set("frente", "-z", "frente em +Y no Blender vira -z no glTF: o arquivo já está na convenção do jogo")
    else:
        model.set("frente", "+z", "o Blender exporta a frente em -Y como +z do glTF")
    chassis = body.section("chassi")
    chassis.set("template", settings.template)
    chassis.set("massaKg", settings.mass_kg)
    chassis.set("motor", "padrao")
    wheels = body.section("rodas")
    wheels.set("massaKg", settings.wheel_mass_kg)
    wheels.set("suspensaoM", settings.suspension_travel_m)
    if any(p.node_name == game_names.STEERING_NODE for p in parts):
        steering = body.section("volante")
        steering.set("inclinacaoGraus", settings.steering_tilt_degrees)
        steering.set("voltasTotais", settings.steering_turns)
        steering.set("eixo", settings.steering_axis)
    _door_sections(body, parts)
    textures = body.section("texturas")
    textures.set("tamanhoMaximo", settings.texture_max_size)
    textures.set("anisotropia", settings.anisotropy)
    textures.set("normalDirectX", settings.normal_directx)
    return body.text()


def _door_sections(body, parts):
    first_leaf = {}
    for part in parts:
        match = game_names.DOOR_RX.fullmatch(part.node_name)
        if match and match.group(3) == "1":
            first_leaf[(match.group(1), int(match.group(2)))] = part.obj
    for (side, number), obj in sorted(first_leaf.items()):
        mark = obj.pbsx
        right = side == "r"
        section = body.section("portas", f"{'direita' if right else 'esquerda'}{number}")
        section.set("lado", "direito" if right else "esquerdo")
        section.set("numero", number)
        section.set("entrada", mark.door_entrance)
        section.set("saida", mark.door_exit)
        section.set("aberturaGraus", mark.door_open_degrees)
        section.set("tempoAberturaS", mark.door_open_seconds)
        section.set("tempoFechamentoS", mark.door_close_seconds)


def glb_alpha_modes(path):
    with open(path, "rb") as handle:
        header = handle.read(20)
        length = struct.unpack("<I", header[12:16])[0]
        document = json.loads(header[20:] + handle.read(length - len(header[20:])))
    return {m.get("name", ""): (m.get("alphaMode", "OPAQUE"), m.get("alphaCutoff", 0.5)) for m in document.get("materials", [])}


def materials_toml_text(objects, folder, alpha_modes, issues):
    body = tomlwriter.TomlBody()
    used = materials.used_materials(objects)
    if not used:
        return "# Nenhum material com malha na cena.\n"
    for material in used:
        if material.name not in alpha_modes:
            continue
        section = body.section(material.name)
        for name, item in materials.material_entries(material, folder, alpha_modes.get(material.name), issues):
            section.set(name, item)
    return body.text()


def _write_generated(path, body, overwrite_edited, issues):
    label = os.path.basename(path)
    if os.path.isfile(path):
        with open(path, encoding="utf-8") as handle:
            edited = tomlwriter.is_hand_edited(handle.read())
        if edited and not overwrite_edited:
            issues.warning(label, "foi alterado à mão depois da última exportação e ficou como está",
                           "Marque \"Sobrescrever TOML editado à mão\" para regravar; o anterior vira .bak com data.")
            return False
        if edited:
            shutil.copyfile(path, f"{path}.{datetime.now():%Y%m%d-%H%M%S}.bak")
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(tomlwriter.with_header(body))
    return True


def export_package(context):
    result = ExportResult()
    settings = context.scene.pbsx
    folder = package_folder(settings)
    result.issues.extend(validation.validate(context, require_folder=folder is None))
    if folder is None or result.issues.has_errors:
        return result
    result.folder = folder
    os.makedirs(folder, exist_ok=True)

    objects = scene_model.export_objects(context)
    parts = scene_model.game_parts(objects)
    model_name = _model_file_name(folder, result.issues)
    model_path = os.path.join(folder, model_name)
    if not _inside(model_path, folder):
        result.issues.error(model_name, "o destino do GLB sai da pasta do pacote", "Há um link ou junção apontando para fora da pasta.")
        return result
    if not _export_glb(context, objects, parts, model_path, result.issues):
        return result
    alpha_modes = glb_alpha_modes(model_path)

    overwrite = settings.overwrite_edited_toml
    settings.overwrite_edited_toml = False   # vale para uma exportação só
    _write_generated(os.path.join(folder, "materiais.toml"), materials_toml_text(objects, folder, alpha_modes, result.issues), overwrite, result.issues)
    _write_generated(os.path.join(folder, "pacote.toml"), package_toml_text(settings, parts, model_name), overwrite, result.issues)
    result.info.append(f"Exportado em {folder}")
    if cli_bridge.find_cli() is None:
        result.issues.hint("extra", "extra.exe não encontrado: o pacote foi exportado sem rodar o extra build",
                           "Aponte o caminho nas preferências do plugin para usar Enviar ao jogo e o extra doctor.")
    else:
        result.issues.hint("modelo.glb", "o plugin não confere o brilho das texturas nem rodas com nome desconhecido", "Rode extra doctor, ou use Enviar ao jogo, que roda o doctor no build.")
    result.ok = not result.issues.has_errors
    return result


def send_to_game(context):
    result = export_package(context)
    if not result.ok:
        return result
    code, issues, info = cli_bridge.build(result.folder)
    result.issues.extend(issues)
    result.info.extend(info)
    result.ok = code == 0
    return result
