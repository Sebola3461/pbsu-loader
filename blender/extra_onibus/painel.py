"""Painel "Extra" na barra lateral da vista 3D."""
import bpy


class EXTRA_UL_valores(bpy.types.UIList):
    def draw_item(self, context, layout, data, item, icon, active_data, active_propname, index=0):
        linha = layout.row(align=True)
        linha.prop(item, "nome", text="", emboss=False)
        linha.label(text="estado" if item.tipo == "estado" else "número")


class EXTRA_UL_partes(bpy.types.UIList):
    def draw_item(self, context, layout, data, item, icon, active_data, active_propname, index=0):
        layout.label(text=f"Parte {index + 1}: {item.colecao.name if item.colecao else '(sem coleção)'}")


class EXTRA_UL_clipes(bpy.types.UIList):
    def draw_item(self, context, layout, data, item, icon, active_data, active_propname, index=0):
        layout.label(text=item.acao.name if item.acao else "(escolha a ação)")


def _lista(layout, cena, nome, lista, colecao, ativo, campos):
    extra = cena.extra_onibus
    linha = layout.row()
    linha.template_list(lista, nome, extra, colecao, extra, ativo, rows=3)
    botoes = linha.column(align=True)
    botoes.operator("extra_onibus.lista", text="", icon="ADD").acao = f"+{colecao}"
    botoes.operator("extra_onibus.lista", text="", icon="REMOVE").acao = f"-{colecao}"
    itens = getattr(extra, colecao)
    indice = getattr(extra, ativo)
    if 0 <= indice < len(itens):
        for campo in campos(itens[indice]):
            layout.prop(itens[indice], campo)


class EXTRA_OT_lista(bpy.types.Operator):
    bl_idname = "extra_onibus.lista"
    bl_label = "Lista"
    bl_options = {"INTERNAL", "UNDO"}
    acao: bpy.props.StringProperty()

    def execute(self, context):
        extra = context.scene.extra_onibus
        sinal, colecao = self.acao[0], self.acao[1:]
        itens = getattr(extra, colecao)
        ativo = {"valores": "valor_ativo", "partes": "parte_ativa", "clipes": "clipe_ativo"}[colecao]
        if sinal == "+":
            itens.add()
            setattr(extra, ativo, len(itens) - 1)
        elif len(itens):
            itens.remove(getattr(extra, ativo))
            setattr(extra, ativo, max(0, getattr(extra, ativo) - 1))
        return {"FINISHED"}


class EXTRA_PT_pacote(bpy.types.Panel):
    bl_label = "Ônibus Extra"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "Extra"

    def draw(self, context):
        extra = context.scene.extra_onibus
        layout = self.layout
        for campo in ("id", "nome", "autor", "versao", "chassi", "massa_kg"):
            layout.prop(extra, campo)
        if extra.chassi == "articulado":
            layout.prop(extra, "tracao")
        layout.prop(extra, "raio_m")
        layout.prop(extra, "pasta")
        linha = layout.row()
        linha.operator("extra_onibus.verificar", icon="CHECKMARK")
        linha.operator("extra_onibus.exportar", icon="EXPORT")


class EXTRA_PT_objeto(bpy.types.Panel):
    bl_label = "Papel do objeto"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "Extra"

    CAMPOS = {
        "RODA": ("roda_posicao", "parte"),
        "VOLANTE": ("voltas",),
        "PORTA": ("porta_lado", "porta_numero", "porta_folha", "porta_uso"),
        "JUNTA": ("parte",),
        "BOTAO": ("botao_nome", "botao_tipo", "botao_estado", "botao_acao", "botao_requer", "botao_bloqueado", "botao_evento",
                  "botao_curso_mm", "botao_curso_eixo"),
        "ANIMAR": ("anim_tipo", "anim_valor", "anim_eixo", "anim_de", "anim_para", "anim_suavizar"),
        "TELA": ("tela_largura", "tela_altura", "tela_script", "tela_hz"),
    }

    @classmethod
    def poll(cls, context):
        return context.object is not None

    def draw(self, context):
        dados = context.object.extra_onibus
        layout = self.layout
        layout.prop(dados, "papel")
        for campo in self.CAMPOS.get(dados.papel, ()):
            if campo == "parte" and dados.papel == "RODA" and not dados.roda_posicao.startswith("parte"):
                continue
            if dados.papel == "ANIMAR" and dados.anim_tipo == "mostrar" and campo in ("anim_eixo", "anim_de", "anim_para", "anim_suavizar"):
                continue
            layout.prop(dados, campo)


class EXTRA_PT_estado(bpy.types.Panel):
    bl_label = "Estados, partes e clipes"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "Extra"
    bl_options = {"DEFAULT_CLOSED"}

    def draw(self, context):
        cena = context.scene
        layout = self.layout
        layout.label(text="Estados e parâmetros")
        _lista(layout, cena, "valores", "EXTRA_UL_valores", "valores", "valor_ativo",
               lambda v: ("tipo", "salvar", "inicial_ligado") if v.tipo == "estado" else ("tipo", "unidade", "inicial", "salvar"))
        if cena.extra_onibus.chassi != "rigido":
            layout.label(text="Partes do articulado (depois da frente)")
            _lista(layout, cena, "partes", "EXTRA_UL_partes", "partes", "parte_ativa", lambda p: ("colecao", "massa_kg"))
        layout.label(text="Clipes do Blender")
        _lista(layout, cena, "clipes", "EXTRA_UL_clipes", "clipes", "clipe_ativo", lambda c: ("acao", "quando", "velocidade"))


CLASSES = (EXTRA_UL_valores, EXTRA_UL_partes, EXTRA_UL_clipes, EXTRA_OT_lista, EXTRA_PT_pacote, EXTRA_PT_objeto, EXTRA_PT_estado)
