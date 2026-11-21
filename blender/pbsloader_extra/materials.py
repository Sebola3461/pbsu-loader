import filecmp
import os
import shutil

import bpy


GLTF_TO_ALPHA_MODE = {"OPAQUE": "opaco", "MASK": "mascara", "BLEND": "mistura"}
GLASS_TRANSMISSION_MIN = 0.1
PAINT_COAT_MIN = 0.05


def used_materials(objects):
    seen = {}
    for obj in objects:
        if obj.type != "MESH":
            continue
        for slot in obj.material_slots:
            if slot.material:
                seen.setdefault(slot.material.name, slot.material)
    return list(seen.values())


def principled_node(material):
    if not material.use_nodes or not material.node_tree:
        return None
    nodes = material.node_tree.nodes
    output = next((n for n in nodes if n.type == "OUTPUT_MATERIAL" and n.is_active_output), None) \
        or next((n for n in nodes if n.type == "OUTPUT_MATERIAL"), None)
    if output and output.inputs["Surface"].links:
        source = output.inputs["Surface"].links[0].from_node
        if source.type == "BSDF_PRINCIPLED":
            return source
    return next((n for n in nodes if n.type == "BSDF_PRINCIPLED"), None)


def _scalar(node, name, default=0.0):
    socket = node.inputs.get(name)
    return float(socket.default_value) if socket is not None and not socket.is_linked else default


def _linked(node, name):
    socket = node.inputs.get(name)
    return socket is not None and socket.is_linked


def _emission_strength(node):
    socket = node.inputs.get("Emission Color")
    if socket is None:
        return 0.0
    visible = socket.is_linked or any(c > 0.0 for c in socket.default_value[:3])
    return _scalar(node, "Emission Strength", 1.0) if visible else 0.0


def resolve_type(material, node):
    chosen = material.pbsx.kind
    if chosen != "AUTO":
        return chosen
    if node is None:
        return "padrao"
    if _scalar(node, "Transmission Weight") >= GLASS_TRANSMISSION_MIN:
        return "vidro"
    if _emission_strength(node) > 0.0:
        return "emissivo"
    if _scalar(node, "Coat Weight") >= PAINT_COAT_MIN:
        return "pintura"
    return "padrao"


def package_relative(path, package_dir, owner, issues):
    if not path:
        return None
    absolute = os.path.realpath(bpy.path.abspath(path))
    root = os.path.realpath(package_dir)
    if not os.path.isfile(absolute):
        issues.error("materiais.toml", f"{owner}: o arquivo \"{path}\" não existe")
        return None
    if not _is_inside(absolute, root):
        absolute = _copy_into_package(absolute, root, owner, issues)
        if absolute is None:
            return None
    return os.path.relpath(absolute, root).replace(os.sep, "/")


def _is_inside(path, root):
    try:
        return os.path.commonpath([path, root]) == root
    except ValueError:
        return False


def _copy_into_package(source, root, owner, issues):
    """O Extra só lê arquivos de dentro do pacote; imagem de fora é copiada para texturas/."""
    folder = os.path.join(root, "texturas")
    target = os.path.realpath(os.path.join(folder, os.path.basename(source)))
    if not _is_inside(target, root):
        issues.error("materiais.toml", f"{owner}: o destino de \"{os.path.basename(source)}\" sai da pasta do pacote", "Há um link ou junção apontando para fora.")
        return None
    if os.path.exists(target) and not filecmp.cmp(source, target, shallow=False):
        issues.error("materiais.toml", f"{owner}: texturas/{os.path.basename(source)} já existe no pacote com outro conteúdo", "Renomeie um dos dois arquivos.")
        return None
    os.makedirs(folder, exist_ok=True)
    if not os.path.exists(target):
        shutil.copyfile(source, target)
        issues.hint("materiais.toml", f"{owner}: {os.path.basename(source)} copiado para texturas/ do pacote")
    return target


def _alpha_entries(alpha, entries):
    # O blend_method da cena não decide o alfa do glTF no Blender 4.2 (medido: HASHED saiu OPAQUE); vale o que está no GLB.
    mode = GLTF_TO_ALPHA_MODE.get(alpha[0], "opaco") if alpha else "opaco"
    if mode == "opaco":
        return
    entries.append(("alfa", mode))
    if mode == "mascara":
        entries.append(("corteAlfa", round(float(alpha[1]), 4)))


def _normal_strength(node):
    socket = node.inputs.get("Normal")
    if socket is None or not socket.links:
        return None
    source = socket.links[0].from_node
    return float(source.inputs["Strength"].default_value) if source.type == "NORMAL_MAP" else None


def _entries_without_principled(kind, settings):
    """Material sem nós (só cor de viewport): os números do tipo vêm dos campos do painel."""
    if kind == "pintura":
        return [("verniz", round(settings.coat_amount, 4)), ("vernizRugosidade", round(settings.coat_roughness, 4))]
    if kind == "vidro":
        return [("transmissao", round(settings.glass_transmission, 4))]
    return []


def material_entries(material, package_dir, alpha, issues):
    """Chaves do materiais.toml para um material, como lista (chave, valor) na ordem de escrita.

    alpha é (alphaMode, alphaCutoff) do material no GLB, ou None."""
    node = principled_node(material)
    if node is None:
        issues.hint("materiais.toml", f"{material.name}: sem Principled BSDF; a cor vem do GLB e os números do tipo, do painel do material")
    kind = resolve_type(material, node)
    settings = material.pbsx
    owner = material.name
    entries = [("tipo", kind)]
    _alpha_entries(alpha, entries)
    strength = _normal_strength(node) if node else None
    if strength is not None and abs(strength - 1.0) > 1e-4:
        entries.append(("normalEscala", round(strength, 4)))
    if settings.normal_directx:
        entries.append(("normalDirectX", True))
    if settings.interior:
        entries.append(("interior", True))
    if node is None:
        entries += _entries_without_principled(kind, settings)
        return entries

    if kind == "plastico":
        detail = package_relative(settings.detail_normal, package_dir, owner, issues)
        if detail:
            entries += [("detalhe", detail), ("detalheEscala", round(settings.detail_scale, 4)), ("detalheRepeticao", round(settings.detail_tiling, 4))]
    elif kind == "pintura":
        entries.append(("verniz", round(_scalar(node, "Coat Weight"), 4)))
        entries.append(("vernizRugosidade", round(_scalar(node, "Coat Roughness", 0.03), 4)))
        if settings.flake_amount > 0:
            entries += [("flocos", round(settings.flake_amount, 4)), ("flocosEscala", round(settings.flake_scale, 4))]
        layers = [package_relative(p, package_dir, owner, issues) for p in (settings.layer_0, settings.layer_1, settings.layer_2, settings.layer_3)]
        layers = [p for p in layers if p]
        if layers:
            entries.append(("camadas", layers))
    elif kind == "vidro":
        entries.append(("transmissao", round(_scalar(node, "Transmission Weight", 1.0), 4)))
        if settings.dirt_amount > 0:
            entries.append(("sujeira", round(settings.dirt_amount, 4)))
            dirt = package_relative(settings.dirt_map, package_dir, owner, issues)
            if dirt:
                entries.append(("sujeiraMapa", dirt))
        if settings.rain_amount > 0:
            entries.append(("chuva", round(settings.rain_amount, 4)))
    elif kind == "emissivo":
        # Sem a constante k (unidade do jogo por nit) medida, só vai nits se o criador digitar; senão o Extra usa
        # o emissiveFactor do GLB, que não leva a força de emissão do Blender.
        if settings.nits_override > 0:
            entries.append(("nits", round(settings.nits_override, 2)))
        elif abs(_emission_strength(node) - 1.0) > 1e-4:
            issues.hint("materiais.toml", f"{owner}: a força de emissão {_emission_strength(node):g} não vai para o jogo",
                        "O GLB não a leva (o Piglet não lê KHR_materials_emissive_strength); preencha Nits no material quando a constante do jogo estiver medida.")
    return entries


def material_images(material):
    found = []

    def walk(tree, depth):
        if tree is None or depth > 8:
            return
        for node in tree.nodes:
            if node.type == "TEX_IMAGE" and node.image:
                found.append(node.image)
            elif node.type == "GROUP":
                walk(node.node_tree, depth + 1)

    if material.use_nodes:
        walk(material.node_tree, 0)
    return found
