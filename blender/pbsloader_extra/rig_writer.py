from . import rig_properties as rp
from . import scene_model, tomlwriter


def node_name(obj):
    return scene_model.node_name_for_mark(obj) or obj.name


def bindings_of(objects):
    return [(obj, binding) for obj in objects for binding in obj.pbsx_rig]


def cited_clips(objects):
    """Nomes das actions que alguma ligação Clipe ou Parte cita."""
    return {b.clip for _, b in bindings_of(objects) if b.kind in (rp.KIND_CLIP, rp.KIND_PART)}


def _curve(binding):
    return [[round(p.signal_value, 4), round(p.output, 4)] for p in binding.points]


def _set_dynamics(section, binding):
    # Contrato: mola e suavizar se excluem; a validação já acusa os dois juntos.
    if binding.smooth > 0:
        section.set("suavizar", round(binding.smooth, 4))
    if binding.spring > 0:
        section.set("mola", round(binding.spring, 4))


def _write_binding(section, obj, binding):
    kind = binding.kind
    if kind == rp.KIND_POINTER:
        section.set("no", node_name(obj))
        section.set("sinal", binding.signal_name)
        section.set(binding.action, binding.axis)
        if len(binding.points):
            section.set("mapa", _curve(binding))
        _set_dynamics(section, binding)
        if binding.interior:
            section.set("interior", True)
    elif kind == rp.KIND_LIGHT:
        section.set("quando", binding.condition)
        if binding.light_node:
            section.set("no", node_name(obj))
        if binding.material:
            section.set("material", binding.material)
            if binding.intensity.strip():
                section.set("intensidade", binding.intensity.strip())
    elif kind == rp.KIND_VISIBLE:
        section.set("no", node_name(obj))
        section.set("quando", binding.condition)
    elif kind == rp.KIND_MATERIAL:
        section.set("material", binding.material)
        section.set("propriedade", binding.material_property)
        section.set("valor", binding.value)
    elif kind == rp.KIND_CLIP:
        section.set("clipe", binding.clip)
        section.set("sinal", binding.signal_name)
        if len(binding.points):
            section.set("mapa", _curve(binding))
        _set_dynamics(section, binding)
    elif kind == rp.KIND_PART:
        section.set("clipe", binding.clip)
        section.set("quando", binding.condition)
        section.set("estados", [binding.state_start, binding.state_end])
        if binding.duration_s > 0:
            section.set("duracaoS", round(binding.duration_s, 4))


def rig_toml_body(objects):
    """Corpo do rig.toml do contrato-rig v1, ou None sem ligações. Eixo e sinal vão como o autor os vê no Blender."""
    pairs = bindings_of(objects)
    if not pairs:
        return None
    body = tomlwriter.TomlBody()
    for obj, binding in pairs:
        _write_binding(body.section(rp.SECTION_OF_KIND[binding.kind], binding.section), obj, binding)
    return body.text()
