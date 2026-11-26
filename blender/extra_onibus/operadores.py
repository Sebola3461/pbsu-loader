"""Operadores Verificar e Exportar pacote."""
import os
import shutil
import subprocess

import bpy

from . import coleta, pacote

FISICA_MODELO = os.path.join(os.path.dirname(__file__), "modelos", "fisica.toml")


def _preferencias(context):
    addon = context.preferences.addons.get(__package__)
    return addon.preferences if addon else None


class EXTRA_OT_verificar(bpy.types.Operator):
    bl_idname = "extra_onibus.verificar"
    bl_label = "Verificar"
    bl_description = "Confere o que falta para o pacote ser aceito pelo Extra"

    def execute(self, context):
        erros = coleta.problemas_da_cena(context.scene)
        for erro in erros:
            self.report({"ERROR"}, erro)
        if not erros:
            self.report({"INFO"}, "Tudo certo para exportar.")
        return {"FINISHED"}


class EXTRA_OT_exportar(bpy.types.Operator):
    bl_idname = "extra_onibus.exportar"
    bl_label = "Exportar pacote"
    bl_description = "Grava modelo.glb e pacote.toml na pasta do pacote e roda o extra validar"

    def execute(self, context):
        cena = context.scene
        pasta = bpy.path.abspath(cena.extra_onibus.pasta)
        if not pasta:
            self.report({"ERROR"}, "Escolha a pasta do pacote.")
            return {"CANCELLED"}
        erros = coleta.problemas_da_cena(cena)
        if erros:
            for erro in erros:
                self.report({"ERROR"}, erro)
            return {"CANCELLED"}

        os.makedirs(pasta, exist_ok=True)
        onibus = coleta.montar(cena)
        exportar_glb(cena, os.path.join(pasta, onibus.arquivo_modelo))
        with open(os.path.join(pasta, "pacote.toml"), "w", encoding="utf-8", newline="\n") as arquivo:
            arquivo.write(pacote.pacote_toml(onibus))
        fisica = os.path.join(pasta, "fisica.toml")
        if not os.path.exists(fisica):
            shutil.copyfile(FISICA_MODELO, fisica)
            self.report({"INFO"}, "Criado um fisica.toml de exemplo; ajuste motor e câmbio do seu ônibus.")

        resultado = validar(_preferencias(context), pasta)
        nivel = {"ERROR"} if resultado.startswith("ERRO") else {"INFO"}
        for linha in resultado.splitlines() or [resultado]:
            self.report(nivel, linha)
        return {"FINISHED"}


def exportar_glb(cena, caminho):
    """Renomeia bancos e peças das partes só durante a exportação e volta os nomes, mesmo se ela falhar."""
    nomes = coleta.nomes_de_exportacao(cena)
    originais = {}
    try:
        for antigo, novo in nomes.items():
            objeto = cena.objects.get(antigo)
            if objeto is not None:
                originais[novo] = antigo
                objeto.name = novo
        bpy.ops.export_scene.gltf(filepath=caminho, export_format="GLB", export_yup=True, export_apply=True, export_animations=True,
                                  export_draco_mesh_compression_enable=False, use_selection=False)
    finally:
        for novo, antigo in originais.items():
            objeto = bpy.data.objects.get(novo)
            if objeto is not None:
                objeto.name = antigo


def validar(preferencias, pasta) -> str:
    executavel = bpy.path.abspath(preferencias.extra_tool) if preferencias and preferencias.extra_tool else ""
    if not executavel or not os.path.exists(executavel):
        return "Pacote gravado. Aponte o ExtraTool (extra.exe) nas preferências da extensão para validar daqui."
    try:
        saida = subprocess.run([executavel, "validar", pasta], capture_output=True, text=True, encoding="utf-8", timeout=120)
    except (OSError, subprocess.TimeoutExpired) as erro:
        return f"ERRO ao rodar o ExtraTool: {erro}"
    texto = (saida.stdout + saida.stderr).strip()
    return texto if saida.returncode == 0 else "ERRO\n" + texto


CLASSES = (EXTRA_OT_verificar, EXTRA_OT_exportar)
