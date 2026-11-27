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
        from . import coleta
        if item.acao is None:
            layout.label(text="(escolha a ação)")
            return
        objetos = coleta.objetos_da_acao(item.acao)
        layout.label(text=f"{item.acao.name} → {', '.join(objetos) if objetos else 'nenhum objeto'}", icon="ACTION")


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
        layout.prop(extra, "pasta_som")
        if extra.pasta_som:
            layout.prop(extra, "som_guids")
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
        if dados.papel == "TELA":
            layout.operator("extra_onibus.previa_tela", icon="IMAGE_DATA")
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
        layout.operator("extra_onibus.clipes_da_selecao", icon="ADD")


class EXTRA_PT_material(bpy.types.Panel):
    bl_label = "Material"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "Extra"
    bl_options = {"DEFAULT_CLOSED"}

    @classmethod
    def poll(cls, context):
        return context.object is not None and context.object.active_material is not None

    def draw(self, context):
        from . import materiais
        material = context.object.active_material
        layout = self.layout
        layout.label(text=f"{material.name}: {materiais.NOMES[materiais.detectar(material)]}")
        linha = layout.row(align=True)
        for tipo in materiais.TIPOS:
            linha.operator("extra_onibus.material", text=materiais.NOMES[tipo]).tipo = tipo


class EXTRA_PT_fisica(bpy.types.Panel):
    bl_label = "Física"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "Extra"
    bl_options = {"DEFAULT_CLOSED"}

    def draw(self, context):
        extra = context.scene.extra_onibus
        f = extra.fisica
        layout = self.layout
        layout.prop(extra, "gerar_fisica")
        if not extra.gerar_fisica:
            return
        grupos = [("Motor", ("marcha_lenta_rpm", "corte_rpm", "inercia_kgm2", "torque")),
                  ("Câmbio", ("cambio", "relacoes", "re") + (("troca_s", "sobe_leve_kmh", "sobe_fundo_kmh", "histerese", "kickdown",
                                                               "multiplicacao_estol", "rpm_estol", "acoplamento", "trava_desde_marcha")
                                                              if f.cambio == "automatico" else ("embreagem_torque_nm",))),
                  ("Retarder e freios", ("retarder",) + (("retarder_niveis", "retarder_torque_nm") if f.retarder else ())
                   + ("diferencial", "freio_torque_nm", "freio_de_mao_nm")),
                  ("Suspensão", ("suspensao",) + {"mola": ("mola_rigidez_kn_m", "mola_amortecedor_kns_m"),
                                                  "ar": ("ar_frequencia_hz", "ar_amortecimento", "ar_nivelamento_mm_s", "ajoelhar_mm",
                                                         "ajoelhar_lado", "ajoelhar_eixos", "elevar_mm")}.get(f.suspensao, ()))]
        if extra.chassi != "rigido":
            grupos.append(("Articulação", ("articulacao_amortecimento_knms_rad", "articulacao_limite_graus")))
        grupos += [("Sistemas", ("arrefecimento",) + (("radiador_kw_c", "ambiente_c") if f.arrefecimento else ())
                    + ("eletrico",) + (("tensao_v", "bateria_ah", "alternador_a") if f.eletrico else ())
                    + ("combustivel",) + (("tanque_l", "consumo_g_kwh") if f.combustivel else ()))]
        for titulo, campos in grupos:
            caixa = layout.box()
            caixa.label(text=titulo)
            for campo in campos:
                caixa.prop(f, campo)


CLASSES = (EXTRA_UL_valores, EXTRA_UL_partes, EXTRA_UL_clipes, EXTRA_OT_lista, EXTRA_PT_pacote, EXTRA_PT_objeto, EXTRA_PT_estado, EXTRA_PT_material, EXTRA_PT_fisica)
