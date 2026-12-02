"""Operadores Verificar e Exportar pacote."""
import os
import shutil
import subprocess

import bpy

from . import coleta, fisica, materiais, pacote, som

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
        if cena.extra_onibus.som_modo == "fmod":
            copiados, avisos = som.copiar_som(bpy.path.abspath(cena.extra_onibus.pasta_som), pasta, cena.extra_onibus.som_guids)
            if copiados:
                self.report({"INFO"}, f"{copiados} arquivo(s) de som copiados para som/.")
            for aviso in avisos:
                self.report({"WARNING"}, aviso)
        else:
            pasta_fmod = os.path.join(pasta, "som")
            if os.path.isdir(pasta_fmod) and any(n.lower().endswith(".bank") for n in os.listdir(pasta_fmod)):
                self.report({"WARNING"}, "Som em modo clássico: os arquivos .bank em som/ serão ignorados.")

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
                                  export_lights=True, export_cameras=True, export_draco_mesh_compression_enable=False, use_selection=False)
    finally:
        for novo, antigo in originais.items():
            objeto = bpy.data.objects.get(novo)
            if objeto is not None:
                objeto.name = antigo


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


class EXTRA_OT_clipes_da_selecao(bpy.types.Operator):
    bl_idname = "extra_onibus.clipes_da_selecao"
    bl_label = "Clipes dos objetos selecionados"
    bl_description = "Cria um clipe para a animação de cada objeto selecionado que ainda não tem clipe"
    bl_options = {"UNDO"}

    def execute(self, context):
        extra = context.scene.extra_onibus
        ja = {c.acao for c in extra.clipes if c.acao is not None}
        quando = next((c.quando for c in extra.clipes if c.quando), "")
        novos = 0
        for objeto in context.selected_objects:
            acao = objeto.animation_data.action if objeto.animation_data else None
            if acao is None or acao in ja:
                continue
            clipe = extra.clipes.add()
            clipe.acao, clipe.quando = acao, quando
            ja.add(acao)
            novos += 1
        if not novos:
            self.report({"WARNING"}, "Nenhum objeto selecionado tem animação sem clipe.")
            return {"CANCELLED"}
        extra.clipe_ativo = len(extra.clipes) - 1
        self.report({"INFO"}, f"{novos} clipe(s) criado(s); confira o \"Toca quando\" de cada um.")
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


class EXTRA_OT_ajustar_uv_tela(bpy.types.Operator):
    bl_idname = "extra_onibus.ajustar_uv_tela"
    bl_label = "Ajustar UV da tela"
    bl_description = "Mapeia a telinha inteira em 0..1 de frente, eliminando recortes de triângulos separados"
    bl_options = {"UNDO"}

    def execute(self, context):
        objeto = context.object
        if not materiais.ajustar_uv_tela(objeto):
            self.report({"ERROR"}, "Selecione uma malha válida para ajustar a UV.")
            return {"CANCELLED"}
        self.report({"INFO"}, f'UV de "{objeto.name}" ajustada para tela inteira (confira com Prévia da orientação).')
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


CLASSES = (EXTRA_OT_verificar, EXTRA_OT_exportar, EXTRA_OT_material, EXTRA_OT_clipes_da_selecao, EXTRA_OT_previa_tela, EXTRA_OT_ajustar_uv_tela)
