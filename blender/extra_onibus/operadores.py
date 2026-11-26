"""Operadores Verificar e Exportar pacote."""
import glob
import os
import shutil
import subprocess

import bpy

from . import coleta, fisica, materiais, pacote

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
        caminho_fisica = os.path.join(pasta, "fisica.toml")
        if cena.extra_onibus.gerar_fisica:
            with open(caminho_fisica, "w", encoding="utf-8", newline="\n") as arquivo:
                arquivo.write(fisica.fisica_toml(coleta.fisica_da_cena(cena), cena.extra_onibus.chassi))
        elif not os.path.exists(caminho_fisica):
            shutil.copyfile(FISICA_MODELO, caminho_fisica)
            self.report({"INFO"}, "Criado um fisica.toml de exemplo; ajuste motor e câmbio do seu ônibus.")
        destino_scripts = os.path.join(pasta, "scripts")
        for nome_script, origem in coleta.scripts_da_cena(cena)[0].items():
            os.makedirs(destino_scripts, exist_ok=True)
            destino = os.path.join(destino_scripts, nome_script)
            if os.path.normcase(os.path.abspath(origem)) != os.path.normcase(os.path.abspath(destino)):
                shutil.copyfile(origem, destino)
        copiados = copiar_bancos(bpy.path.abspath(cena.extra_onibus.pasta_som), pasta)
        if copiados:
            self.report({"INFO"}, f"{copiados} banco(s) do FMOD copiados para som/.")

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


def copiar_bancos(origem, pasta) -> int:
    """Troca os .bank de som/ pelos da pasta de build do FMOD Studio; sem origem, não mexe em som/."""
    if not origem or not os.path.isdir(origem):
        return 0
    bancos = glob.glob(os.path.join(origem, "*.bank"))
    if not bancos:
        return 0
    destino = os.path.join(pasta, "som")
    os.makedirs(destino, exist_ok=True)
    for antigo in glob.glob(os.path.join(destino, "*.bank")):
        os.remove(antigo)
    for banco in bancos:
        shutil.copyfile(banco, os.path.join(destino, os.path.basename(banco)))
    return len(bancos)


class EXTRA_OT_material(bpy.types.Operator):
    bl_idname = "extra_onibus.material"
    bl_label = "Tipo do material"
    bl_description = "Ajusta o material para o shader do Extra escolhido"
    bl_options = {"UNDO"}
    tipo: bpy.props.EnumProperty(items=[(t, t, "") for t in materiais.TIPOS])

    def execute(self, context):
        material = context.object.active_material if context.object else None
        if material is None:
            self.report({"ERROR"}, "O objeto não tem material.")
            return {"CANCELLED"}
        materiais.aplicar(material, self.tipo)
        return {"FINISHED"}


class EXTRA_OT_previa_tela(bpy.types.Operator):
    bl_idname = "extra_onibus.previa_tela"
    bl_label = "Prévia da orientação"
    bl_description = "Põe na tela uma imagem com CIMA para conferir a UV; clique de novo para voltar o material"

    def execute(self, context):
        objeto = context.object
        if objeto is None or objeto.type != "MESH":
            return {"CANCELLED"}
        materiais.alternar_previa_tela(objeto)
        return {"FINISHED"}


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


CLASSES = (EXTRA_OT_verificar, EXTRA_OT_exportar, EXTRA_OT_material, EXTRA_OT_previa_tela)
