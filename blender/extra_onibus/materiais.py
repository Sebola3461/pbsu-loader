"""Tipo do Extra por material e prévia da orientação da tela.

O Extra escolhe o shader pelo glTF exportado (Rendering/MaterialPlan.cs): alpha em BLEND vira vidro, clearcoat maior
que zero vira pintura, o resto fica padrão, e a força da emissão segue junto. Aqui só se ajusta o Principled BSDF para
o exportador gerar isso.
"""
import bpy

TIPOS = ("padrao", "pintura", "vidro", "emissivo")
NOMES = {"padrao": "Padrão", "pintura": "Pintura", "vidro": "Vidro", "emissivo": "Emissivo"}
PREVIA = "ExtraPreviaTela"


def _bsdf(material):
    if not material.use_nodes:
        return None
    return next((n for n in material.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)


def _entrada(bsdf, *nomes):
    return next((bsdf.inputs[n] for n in nomes if n in bsdf.inputs), None)


def detectar(material) -> str:
    bsdf = _bsdf(material)
    if bsdf is None:
        return "padrao"
    alpha = _entrada(bsdf, "Alpha")
    if (alpha is not None and alpha.default_value < 0.999) or getattr(material, "surface_render_method", "") == "BLENDED":
        return "vidro"
    coat = _entrada(bsdf, "Coat Weight", "Clearcoat")
    if coat is not None and coat.default_value > 0:
        return "pintura"
    forca = _entrada(bsdf, "Emission Strength")
    cor = _entrada(bsdf, "Emission Color", "Emission")
    if forca is not None and forca.default_value > 0 and cor is not None and (getattr(cor, "is_linked", False) or any(c > 0 for c in cor.default_value[:3])):
        return "emissivo"
    return "padrao"


def aplicar(material, tipo):
    material.use_nodes = True
    bsdf = _bsdf(material)
    if bsdf is None:
        return
    alpha, coat = _entrada(bsdf, "Alpha"), _entrada(bsdf, "Coat Weight", "Clearcoat")
    rugosidade_coat = _entrada(bsdf, "Coat Roughness", "Clearcoat Roughness")
    forca, cor = _entrada(bsdf, "Emission Strength"), _entrada(bsdf, "Emission Color", "Emission")
    base = _entrada(bsdf, "Base Color")
    alpha.default_value = 0.25 if tipo == "vidro" else 1.0
    if hasattr(material, "surface_render_method"):
        material.surface_render_method = "BLENDED" if tipo == "vidro" else "DITHERED"
    if hasattr(material, "blend_method"):
        material.blend_method = "BLEND" if tipo == "vidro" else "OPAQUE"
    if coat is not None:
        coat.default_value = 1.0 if tipo == "pintura" else 0.0
    if rugosidade_coat is not None and tipo == "pintura":
        rugosidade_coat.default_value = 0.03
    if forca is not None:
        forca.default_value = 1.0 if tipo == "emissivo" else 0.0
    if cor is not None and base is not None and tipo == "emissivo":
        if getattr(base, "is_linked", False) and not getattr(cor, "is_linked", False) and getattr(base, "links", ()):
            material.node_tree.links.new(base.links[0].from_socket, cor)
            cor.default_value = (1.0, 1.0, 1.0, 1.0)
        elif not getattr(cor, "is_linked", False):
            cor.default_value = base.default_value


def _imagem_previa():
    imagem = bpy.data.images.get(PREVIA)
    if imagem is not None:
        return imagem
    largura, altura = 128, 64
    imagem = bpy.data.images.new(PREVIA, largura, altura)
    pixels = [0.05, 0.05, 0.08, 1.0] * (largura * altura)
    # Seta para cima no meio (a linha 0 do Blender é a de baixo da imagem).
    for y in range(altura):
        for x in range(largura):
            topo = altura - 1 - y
            haste = 56 <= x < 72 and 24 <= topo < 58
            ponta = 6 <= topo < 26 and abs(x - 63.5) <= (topo - 6) * 1.2 + 1
            if haste or ponta:
                i = (y * largura + x) * 4
                pixels[i:i + 4] = [1.0, 0.75, 0.1, 1.0]
    imagem.pixels = pixels
    return imagem


def alternar_previa_tela(objeto):
    """Põe ou tira um material com uma seta para CIMA: o que aparece em pé aqui aparece em pé no jogo."""
    original = objeto.get("extra_material_original")
    if original is not None:
        objeto.active_material = bpy.data.materials.get(original)
        del objeto["extra_material_original"]
        return
    material = bpy.data.materials.get(PREVIA) or bpy.data.materials.new(PREVIA)
    material.use_nodes = True
    nos = material.node_tree.nodes
    textura = next((n for n in nos if n.type == "TEX_IMAGE"), None) or nos.new("ShaderNodeTexImage")
    textura.image = _imagem_previa()
    bsdf = _bsdf(material)
    material.node_tree.links.new(textura.outputs["Color"], bsdf.inputs["Base Color"])
    objeto["extra_material_original"] = objeto.active_material.name if objeto.active_material else ""
    if objeto.material_slots:
        objeto.active_material = material
    else:
        objeto.data.materials.append(material)


def ajustar_uv_tela(objeto) -> bool:
    """Projeta a UV inteira da malha no retângulo 0..1 orientada pela normal da face e pelo eixo vertical."""
    if objeto is None or objeto.type != "MESH" or not objeto.data.polygons:
        return False
    from mathutils import Vector

    malha = objeto.data
    mat_norm = objeto.matrix_world.to_3x3().inverted_safe().transposed()
    normal = Vector((0.0, 0.0, 0.0))
    for poly in malha.polygons:
        normal += (mat_norm @ poly.normal) * poly.area
    if normal.length < 1e-6:
        return False
    normal.normalize()

    ref_up = Vector((0.0, 1.0, 0.0)) if abs(normal.z) > 0.92 else Vector((0.0, 0.0, 1.0))
    direita = ref_up.cross(normal)
    if direita.length < 1e-6:
        return False
    direita.normalize()
    cima = normal.cross(direita).normalized()

    uv_layer = malha.uv_layers.active or malha.uv_layers.new(name="UVMap")
    coords = []
    for v in malha.vertices:
        p = objeto.matrix_world @ v.co
        coords.append((p.dot(direita), p.dot(cima)))

    u_min = min(c[0] for c in coords)
    u_max = max(c[0] for c in coords)
    v_min = min(c[1] for c in coords)
    v_max = max(c[1] for c in coords)
    du = max(u_max - u_min, 1e-6)
    dv = max(v_max - v_min, 1e-6)

    for poly in malha.polygons:
        for loop_idx in poly.loop_indices:
            vi = malha.loops[loop_idx].vertex_index
            ux, vy = coords[vi]
            uv_layer.data[loop_idx].uv = ((ux - u_min) / du, (vy - v_min) / dv)
    malha.update()
    return True
