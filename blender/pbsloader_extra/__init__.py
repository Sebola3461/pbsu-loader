# bl_info vale só para o Blender 4.1 e anteriores (add-on clássico); a partir do 4.2 o blender_manifest.toml manda.
bl_info = {
    "name": "PBSLoaderExtra",
    "author": "PBSU Loader",
    "version": (0, 2, 0),
    "blender": (4, 1, 0),
    "location": "Barra lateral do 3D > Item",
    "description": "Exporta ônibus para o PBSLoaderExtra (GLB e TOML)",
    "category": "Import-Export",
}

from . import operators, preferences, properties, rig_operators, rig_properties, rig_ui, ui

_MODULES = (preferences, properties, rig_properties, operators, rig_operators, ui, rig_ui)


def register():
    for module in _MODULES:
        module.register()


def unregister():
    for module in reversed(_MODULES):
        module.unregister()
