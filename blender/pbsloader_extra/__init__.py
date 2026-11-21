from . import operators, preferences, properties, ui

_MODULES = (preferences, properties, operators, ui)


def register():
    for module in _MODULES:
        module.register()


def unregister():
    for module in reversed(_MODULES):
        module.unregister()
