"""Roda o plugin sem interface, direto da pasta do repositório (sem instalar a extensão).

    blender.exe --background --factory-startup arquivo.blend --python tools/run_background.py -- <comando> [pasta]

Comandos: validate, export, send. A pasta do pacote, quando dada, vale no lugar da escolhida na cena.
O código de saída é 1 quando há erro.
"""
import sys
from pathlib import Path

import bpy

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
import pbsloader_extra  # noqa: E402
from pbsloader_extra import exporter, validation  # noqa: E402


def main():
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    command = args[0] if args else "validate"
    pbsloader_extra.register()
    try:
        context = bpy.context
        if len(args) > 1:
            context.scene.pbsx.package_dir = args[1]
        if command == "validate":
            result = exporter.ExportResult(issues=validation.validate(context, require_folder=False))
            result.ok = not result.issues.has_errors
        elif command == "export":
            result = exporter.export_package(context)
        elif command == "send":
            result = exporter.send_to_game(context)
        else:
            print(f"comando desconhecido: {command}")
            sys.exit(2)
        for issue in result.issues.sorted():
            print(f"{issue.level}: {issue.text()}")
        for line in result.info:
            print(line)
        print(result.issues.summary())
        sys.exit(0 if result.ok else 1)
    finally:
        pbsloader_extra.unregister()


main()
