using System;
using UnityEngine;
using UnityEngine.UI;
using PBSLoaderCommonInterface.Localization;

namespace PBSLoaderCommonInterface
{
    // Painéis que o jogo abre durante a partida. A "raiz" de cada tela é o próprio painel (não o
    // Canvas inteiro): ele é escondido por um CanvasGroup e a versão nova aparece só enquanto o
    // jogo mantém o painel ativo.
    internal abstract class TelaPainel : TelaFormulario
    {
        protected abstract string Canvas { get; }
        protected abstract string Painel { get; }
        protected virtual string Titulo => null;
        protected virtual float Largura => 720;
        protected virtual bool FecharComEsc => true;
        // Cartão encostado à direita e sem véu, para painéis que mexem no que está atrás deles.
        protected virtual bool Lateral => false;
        protected override int? OrdemCanvas => 600;

        Kit.Botao _btFechar;

        protected override Transform AcharRaiz() => Orig.Raiz(Canvas, Painel)?.Find(Painel);

        // Modal padrão: fundo escurecido, cartão com título e botão de fechar (Esc também fecha).
        protected RectTransform Janela(string caminhoFechar, Func<Transform> titulo = null)
        {
            var card = Lateral ? CartaoLateral(raiz, Largura) : Kit.Modal(raiz, Largura, out _);
            var cab = Kit.Novo("Cabecalho", card);
            Kit.Linha(cab, 12);
            Kit.Tam(cab, -1, 44);
            Text t;
            if (titulo != null) t = TextoF(cab, titulo, 22, Theme.Texto, true);
            else t = Kit.Texto(cab, Titulo ?? "", 22, Theme.Texto, true);
            Kit.Tam(t, -1, 44, 1);
            if (caminhoFechar != null)
            {
                _btFechar = Botao(cab, caminhoFechar, Ico.Fechar, Estilo.Icone, null, null, altura: 40);
                Sync(() =>
                {
                    if (FecharComEsc && !Inspecao.Ativa && Input.GetKeyDown(KeyCode.Escape) && _btFechar != null)
                        _btFechar.btn.onClick.Invoke();
                });
            }
            return card;
        }

        static RectTransform CartaoLateral(Transform pai, float largura)
        {
            var card = Kit.Ancorar(Kit.Novo("Janela", pai), new Vector2(1f, 0.5f), new Vector2(-24, 0), new Vector2(largura, 0));
            Kit.Fundo(card, Theme.Solido, Theme.Alfa(Theme.Elevado, 0.94f));
            Kit.Contorno(card, Theme.Linha);
            Kit.FaixaTopo(card, Theme.Acento, 4);
            var col = Kit.Coluna(card, 10);
            Kit.Pad(col, 20, 20, 20, 20);
            card.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return card;
        }

        protected Kit.Botao Acao(Transform pai, string caminho, Estilo estilo, string rotulo, string icone = null) =>
            Botao(pai, caminho, icone, estilo, rotulo, altura: 44, tamFonte: 15, alin: TextAnchor.MiddleCenter);

        // Conteúdo com rolagem dentro da janela: cresce com o formulário até "max" e depois rola.
        protected RectTransform AreaRolavel(RectTransform card, float max)
        {
            var conteudo = Kit.Lista(card, out var scroll, 6);
            var le = Kit.Tam(scroll.GetComponent<RectTransform>(), -1, 40);
            Sync(() =>
            {
                float h = Mathf.Clamp(conteudo.rect.height, 40, max);
                if (Mathf.Abs(le.preferredHeight - h) > 0.5f) le.preferredHeight = le.minHeight = h;
            });
            return conteudo;
        }

        protected RectTransform Rodape(Transform card)
        {
            Kit.Espaco(card, 4);
            var r = Kit.Novo("Rodape", card);
            Kit.Linha(r, 10, 0, TextAnchor.MiddleRight);
            Kit.Tam(r, -1, 44);
            return r;
        }
    }

    // Ajuste do banco do motorista (HUD Canvas / botoesAjusteBancoMotorista).
    internal sealed class TelaBanco : TelaPainel
    {
        protected override string Canvas => "Canvas";
        protected override string Painel => "botoesAjusteBancoMotorista";
        protected override string Titulo => UiText.Get("panels.seat_adjust");
        protected override float Largura => 440;
        protected override bool Lateral => true;
        protected override string[] Cobertos => new[]
        {
            "fundo pra n clicar", "fundo", "btGiroHorizontalMais", "btGiroHorizontalMenos", "btResetBancoMotorista",
            "btLadosMais", "btLadosMenos", "btSalvar", "btFovMais", "btFovMenos", "btFrenteTrasMais", "btFrenteTrasMenos",
            "btCimaBaixoMais", "btCimaBaixoMenos", "btGiroVerticalMais", "btGiroVerticalMenos",
            "Text", "Text (1)", "Text (2)", "Text (3)", "Text (4)", "Text (5)", "btTestar", "btReload", "btFecharTela",
        };

        // Rótulo do jogo -> par de botões
        static (string rotulo, string padrao, string menos, string mais)[] Ajustes => new[]
        {
            ("Text", UiText.Get("panels.seat_yaw"), "btGiroHorizontalMenos", "btGiroHorizontalMais"),
            ("Text (1)", UiText.Get("panels.seat_pitch"), "btGiroVerticalMenos", "btGiroVerticalMais"),
            ("Text (5)", "Cima/Baixo", "btCimaBaixoMenos", "btCimaBaixoMais"),
            ("Text (2)", UiText.Get("panels.seat_lateral"), "btLadosMenos", "btLadosMais"),
            ("Text (4)", "Frente/Trás", "btFrenteTrasMenos", "btFrenteTrasMais"),
            ("Text (3)", UiText.Get("panels.field_of_view"), "btFovMenos", "btFovMais"),
        };

        protected override void Construir()
        {
            var card = Janela("btFecharTela");
            foreach (var a in Ajustes)
            {
                var linha = Kit.Novo("Ajuste", card);
                var hl = Kit.Linha(linha, 10);
                Kit.Pad(hl, 4, 0, 0, 0);
                Kit.Tam(linha, -1, 52);
                var t = TextoF(linha, P(a.rotulo), 16, Theme.Texto, formato: s => s.Replace("\n", " "));
                Kit.Tam(t, -1, 44, 1);
                Botao(linha, a.menos, Ico.Remover, Estilo.Secundario, null, null, altura: 44);
                Botao(linha, a.mais, Ico.Adicionar, Estilo.Secundario, null, null, altura: 44);
            }
            var fino = Kit.NovaChave(card, UiText.Get("panels.fine_adjust"), () => AjusteFinoBanco.Ligado = !AjusteFinoBanco.Ligado);
            Sync(() => fino.Definir(AjusteFinoBanco.Ligado));

            var extras = Rodape(card);
            Acao(extras, "btResetBancoMotorista", Estilo.Fantasma, UiText.Get("panels.reset_default"), Ico.Reset);
            Acao(extras, "btReload", Estilo.Fantasma, UiText.Get("panels.last_saved"));
            Kit.Espaco(extras, -1, -1, true);
            var r = Rodape(card);
            Kit.Espaco(r, -1, -1, true);
            Acao(r, "btSalvar", Estilo.Secundario, UiText.Get("native.salvar"), Ico.Salvar);
            Kit.Tam(Acao(r, "btTestar", Estilo.Primario, "OK").btn, 100, 44);
        }
    }

    // Mods de letreiros / destino (HUD Canvas / botoesModsLetreiros).
    internal sealed class TelaDestino : TelaPainel
    {
        protected override string Canvas => "Canvas";
        protected override string Painel => "botoesModsLetreiros";
        protected override float Largura => 520;
        protected override string[] Cobertos => new[]
        {
            "fundo pra n clicar", "fundo", "btFecharTela", "btSalvar", "txt", "txt pasta dos letreiros", "Panel",
            "text visor mod letreiro", "btLimpar", "bt0", "bt1", "bt2", "bt3", "bt4", "bt5", "bt6", "bt7", "bt8", "bt9",
            "btMais", "btMenos", "btTutorial",
        };

        protected override void Construir()
        {
            var card = Janela("btFecharTela", P("txt"));

            // Visor com o código do letreiro
            var visor = Kit.Novo("Visor", card);
            Kit.Fundo(visor, Theme.Solido, Theme.Fundo);
            Kit.Tam(visor, -1, 84);
            var vt = Texto(visor, "text visor mod letreiro", 44, Theme.Dado, true, alvoVisivel: null);
            Kit.Encher(vt.rectTransform, 8);
            vt.alignment = TextAnchor.MiddleCenter;

            // Teclado: 1-9, depois - 0 +
            string[][] teclas =
            {
                new[] { "bt1", "bt2", "bt3" }, new[] { "bt4", "bt5", "bt6" }, new[] { "bt7", "bt8", "bt9" },
                new[] { "btMenos", "bt0", "btMais" },
            };
            foreach (var fileira in teclas)
            {
                var l = Kit.Novo("Teclas", card);
                var hl = Kit.Linha(l, 8);
                hl.childForceExpandWidth = true;
                Kit.Tam(l, -1, 52);
                foreach (var k in fileira)
                {
                    var b = Botao(l, k, null, Estilo.Secundario, k, altura: 52, tamFonte: 22, alin: TextAnchor.MiddleCenter);
                    Kit.Tam(b.btn, -1, 52, 1);
                }
            }

            var pasta = Texto(card, "txt pasta dos letreiros", 13, Theme.Texto3);
            pasta.verticalOverflow = VerticalWrapMode.Overflow;

            var r = Rodape(card);
            Acao(r, "btTutorial", Estilo.Fantasma, "Tutorial", Ico.Ajuda);
            Acao(r, "btLimpar", Estilo.Fantasma, UiText.Get("native.limpar"), Ico.Excluir);
            Kit.Espaco(r, -1, -1, true);
            Kit.Tam(Acao(r, "btSalvar", Estilo.Primario, "OK").btn, 120, 44);
        }
    }

    // Hora e clima (CanvasEnviro / painel do enviro): traduzido e organizado em 2 colunas limpas.
    internal sealed class TelaClima : TelaPainel
    {
        protected override string Canvas => "CanvasEnviro(Clone)";
        protected override string Painel => "painel do enviro";
        protected override string Titulo => UiText.Get("panels.time_weather");
        protected override float Largura => 860;
        protected override string[] Cobertos => new[] { "BGImage", "Time", "Season", "Weather", "Quality", "btFechar" };

        protected override void Construir()
        {
            var card = Janela("btFechar");
            var colunas = Kit.Novo("Colunas", card);
            var hl = Kit.Linha(colunas, 16, 0, TextAnchor.UpperLeft);
            hl.childForceExpandWidth = true;

            // Coluna esquerda: Horário e progressão do tempo
            var colHora = CartaoGrupo(colunas, UiText.Get("panels.time_day_cycle"));
            var gTime = O("Time");
            if (gTime != null)
            {
                var hora = Texto(colHora, "Time/TimeText", 44, Theme.Texto, true);
                hora.fontStyle = FontStyle.Bold;
                Kit.Tam(hora, -1, 52);

                SliderGrupo(colHora, gTime, "Time Slider", UiText.Get("panels.current_time"));
                SeletorGrupo(colHora, gTime, "Time Select", UiText.Get("panels.time_flow"));
                SliderGrupo(colHora, gTime, "DayTime Slider", UiText.Get("panels.day_length"));
            }

            // Coluna direita: Estação, clima e nuvens
            var colClima = CartaoGrupo(colunas, UiText.Get("panels.weather_clouds"));
            var gSeason = O("Season");
            var gWeather = O("Weather");
            var gQuality = O("Quality");
            if (gSeason != null) SeletorGrupo(colClima, gSeason, "Season Select", UiText.Get("panels.season"));
            if (gWeather != null) SeletorGrupo(colClima, gWeather, "Weather Select", UiText.Get("panels.weather"));
            if (gQuality != null)
            {
                Kit.Divisoria(colClima);
                SliderGrupo(colClima, gQuality, "Weather Quality Slider", UiText.Get("panels.weather_quality"));
                SeletorGrupo(colClima, gQuality, "Clouds Select ", UiText.Get("panels.cloud_type"));
                SeletorGrupo(colClima, gQuality, "Clouds Quality", UiText.Get("panels.cloud_quality"));
                var sombra = gQuality.Find("Toggle_CloudsShadows");
                if (sombra != null)
                    ChaveExplicadaF(colClima, () => sombra, UiText.Get("panels.cloud_shadows"),
                        UiText.Get("panels.cloud_shadows_hint"), null, null, () => gQuality);
            }
        }

        static RectTransform CartaoGrupo(Transform pai, string titulo)
        {
            var col = Kit.Novo(titulo, pai);
            Kit.Fundo(col, Theme.Solido, Theme.Cartao);
            Kit.Contorno(col, Theme.Linha);
            Kit.Coluna(col, 10, 18);
            Kit.Tam(col, -1, -1, 1);
            Kit.Tam(Kit.Rotulo(col, titulo), -1, 18);
            return col;
        }

        void SliderGrupo(Transform pai, Transform grupo, string nome, string rotulo)
        {
            var c = grupo.Find(nome);
            if (c == null) return;
            var s = c.GetComponent<Slider>();
            if (s == null) return;
            var lbl = Kit.Texto(pai, rotulo, 13, Theme.TextoDim);
            Kit.Tam(lbl, -1, 18);
            var sl = Kit.Tam(SliderF(pai, () => c != null && !c.WasCollected ? c.GetComponent<Slider>() : null, 280, () => grupo), -1, 34, 1);
            Sync(() =>
            {
                bool vis = sl.gameObject.activeSelf;
                if (lbl.gameObject.activeSelf != vis) lbl.gameObject.SetActive(vis);
            });
        }

        void SeletorGrupo(Transform pai, Transform grupo, string nome, string rotulo)
        {
            var c = grupo.Find(nome);
            if (c == null) return;
            var dd = c.GetComponent<Dropdown>();
            if (dd == null) return;
            var lbl = Kit.Texto(pai, rotulo, 13, Theme.TextoDim);
            Kit.Tam(lbl, -1, 18);
            var bt = SeletorF(pai, () => c != null && !c.WasCollected ? c.GetComponent<Dropdown>() : null, 280, () => grupo);
            Kit.Tam(bt.btn, -1, 40, 1);
            Sync(() =>
            {
                bool vis = bt.go.activeSelf;
                if (lbl.gameObject.activeSelf != vis) lbl.gameObject.SetActive(vis);
            });
        }
    }
    // Pausa (HUD Canvas / "UI pausada PC"): continuar, voltar ao menu ou sair, e os atalhos de teclado.
    // Os botões de redes sociais e sites do original ficam de fora.
    internal sealed class TelaPausa : TelaPainel
    {
        protected override string Canvas => "Canvas";
        protected override string Painel => "UI pausada PC";
        protected override string Titulo => UiText.Get("panels.paused");
        protected override float Largura => 560;
        protected override bool FecharComEsc => false;
        protected override string[] Cobertos => new[]
        {
            "Panel", "Text", "txtAcompanheCanais", "botaoHome", "botaoSair", "site pbsu", "site pbsr",
            "face pbsu", "face pbsr", "yt pbsu", "yt pbsr", "btFechar",
        };

        protected override void Construir()
        {
            var card = Janela("btFechar");
            var atalhos = Kit.Cartao(card, UiText.Get("mods.shortcuts"), 16, 8);
            var t = Texto(atalhos, "Text", 13, Theme.TextoDim, alvoVisivel: atalhos.gameObject);
            t.font = Theme.TextoCorrido;
            t.verticalOverflow = VerticalWrapMode.Overflow;

            Kit.Espaco(card, 4);
            var continuar = Botao(card, "btFechar", Ico.Play, Estilo.Primario, UiText.Get("common.continue"), null, altura: 52);
            Kit.Tam(continuar.btn, -1, 52);
            var r = Rodape(card);
            Botao(r, "botaoHome", Ico.Casa, Estilo.Secundario, UiText.Get("menu.subtitle"), null, altura: 44);
            Kit.Espaco(r, -1, -1, true);
            Botao(r, "botaoSair", Ico.Desligar, Estilo.Perigo, UiText.Get("menu.quit"), null, altura: 44);
        }
    }

    // Salvar viagem (HUD Canvas / botoesSaveGame): 12 slots em grade, carregar e saídas no rodapé.
    internal sealed class TelaSalvar : TelaPainel
    {
        protected override string Canvas => "Canvas";
        protected override string Painel => "botoesSaveGame";
        protected override string Titulo => UiText.Get("panels.save_trip");
        protected override float Largura => 720;

        protected override void Construir()
        {
            var card = Janela("btFecharTela");
            var instr = Texto(card, "labelSaveGame", 13, Theme.TextoMudo);
            instr.font = Theme.TextoCorrido;
            instr.verticalOverflow = VerticalWrapMode.Overflow;

            Kit.Tam(Kit.Rotulo(card, UiText.Get("panels.save_slots")), -1, 16);
            RectTransform linha = null;
            for (int i = 0; i < 12; i++)
            {
                if (i % 6 == 0)
                {
                    linha = Kit.Novo("Slots", card);
                    var hl = Kit.Linha(linha, 8);
                    hl.childForceExpandWidth = true;
                    Kit.Tam(linha, -1, 56);
                }
                var nome = i == 0 ? "bt1" : $"bt1 ({i})";
                var b = Botao(linha, nome, null, Estilo.Secundario, (i + 1).ToString(), "", altura: 56, tamFonte: 20, alin: TextAnchor.MiddleCenter);
                Kit.Tam(b.btn, -1, 56, 1);
            }

            var r = Rodape(card);
            Botao(r, "btHome", Ico.Casa, Estilo.Fantasma, UiText.Get("menu.subtitle"), null, altura: 44);
            Botao(r, "btSairJogo", Ico.Desligar, Estilo.Perigo, UiText.Get("menu.quit"), null, altura: 44);
            Kit.Espaco(r, -1, -1, true);
            Botao(r, "btCarregarSave", Ico.Abrir, Estilo.Secundario, UiText.Get("panels.load_trip"), null, altura: 44);
        }
    }

    // Controles (HUD Canvas / listaControles): abas por tipo de controle no topo; abaixo, o assistente
    // de direção e as opções do tipo escolhido, geradas pelo formulário. As abas de celular saem.
    internal sealed class TelaControles : TelaPainel
    {
        protected override string Canvas => "Canvas";
        protected override string Painel => "listaControles";
        protected override string Titulo => UiText.Get("menu.controls");
        protected override float Largura => 960;

        // Aba (botão original, rótulo) e o painel de opções que ela mostra.
        static (string botao, string rotulo, string painel)[] Abas => new[]
        {
            ("btTeclado", UiText.Get("panels.keyboard"), "opcoesTeclado"),
            ("btMouse", UiText.Get("panels.mouse"), "opcoesMouse"),
            ("btTecNumerico", UiText.Get("panels.numpad"), null),
            ("btMouseTeclado", UiText.Get("panels.mouse_keyboard"), null),
            ("btVolantePC", UiText.Get("panels.wheel_joystick"), "opcoesVolantePC"),
        };

        static readonly string[] Opcoes = { "opcoesTeclado", "opcoesMouse", "opcoesSetas", "opcoesTilt", "opcoesVolante", "opcoesVolantePC" };

        protected override void Construir()
        {
            var card = Janela("btOK_fechar");

            var abas = Kit.Novo("Abas", card);
            var hl = Kit.Linha(abas, 4);
            hl.childForceExpandWidth = true;
            Kit.Tam(abas, -1, 40);
            foreach (var a in Abas)
            {
                var b = Botao(abas, a.botao, null, Estilo.Secundario, a.rotulo, null, altura: 40, alin: TextAnchor.MiddleCenter);
                Kit.Tam(b.btn, -1, 40, 1);
                if (a.painel != null) { var p = a.painel; Sync(() => b.Selecionado(Orig.AtivoProprio(O(p)))); }
            }

            var area = AreaRolavel(card, 640);
            Bloco(area, "lista assistente direcao", UiText.Get("settings.cat_driving"));
            foreach (var p in Opcoes) Bloco(area, p, null);
        }

        // Formulário de um subpainel; aparece só enquanto o jogo mantém o subpainel ativo.
        void Bloco(Transform area, string painel, string titulo)
        {
            var orig = O(painel);
            if (orig == null) return;
            var bloco = Kit.Novo(painel, area);
            Kit.Coluna(bloco, 6);
            bloco.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            if (titulo != null) Kit.Tam(Kit.Rotulo(bloco, titulo), -1, 20);
            Formulario(bloco, orig);
            Sync(() =>
            {
                var o = O(painel);
                bool vis = o != null && o.gameObject.activeSelf;
                if (bloco.gameObject.activeSelf != vis) bloco.gameObject.SetActive(vis);
            });
        }

        protected override bool Ignorar(Transform c) =>
            base.Ignorar(c) || c.name == "btOK" || c.name == "botoesControlesMobile";
    }

    // Painéis simples do HUD (listas de chaves, sliders e botões): janela com título próprio e o
    // formulário gerado do original. Um registro por painel, com o título que ele deve ter.
    internal sealed class TelaPainelAuto : TelaPainel
    {
        readonly string _painel, _titulo;
        readonly float _largura;

        internal TelaPainelAuto(string painel, string titulo, float largura = 760)
        {
            _painel = painel; _titulo = titulo; _largura = largura;
        }

        internal override string Nome => "Painel:" + _painel;
        protected override string Canvas => "Canvas";
        protected override string Painel => _painel;
        protected override string Titulo => _titulo;
        protected override float Largura => _largura;

        protected override void Construir()
        {
            var card = Janela(Fechar());
            Formulario(AreaRolavel(card, 680), raizOrig);
        }

        string Fechar()
        {
            foreach (var n in new[] { "btFecharTela", "btFechar", "btOK_fechar" })
                if (O(n) != null) return n;
            return null;
        }

        // O título do original ("Espelhos Virtuais") já é o título da janela.
        protected override bool Ignorar(Transform c)
        {
            if (base.Ignorar(c)) return true;
            var t = c.GetComponent<Text>();
            return t != null && string.Equals(Orig.Limpo(t.text)?.Trim(), _titulo, StringComparison.OrdinalIgnoreCase);
        }
    }
    // Espelhos virtuais (HUD Canvas / botoesAjusteEspelhoVirtual)
    internal sealed class TelaEspelhos : TelaPainel
    {
        protected override string Canvas => "Canvas";
        protected override string Painel => "botoesAjusteEspelhoVirtual";
        protected override string Titulo => UiText.Get("panels.virtual_mirrors");
        protected override float Largura => 580;

        protected override void Construir()
        {
            var card = Janela("btFecharTela");
            ChaveExplicadaF(card, P("tgEsq"), UiText.Get("settings.mirror_left"),
                UiText.Get("panels.mirror_left_hint"), ate: () => raizOrig);
            ChaveExplicadaF(card, P("tgDir"), UiText.Get("settings.mirror_right"),
                UiText.Get("panels.mirror_right_hint"), ate: () => raizOrig);
            ChaveExplicadaF(card, P("tgSoNaRe"), UiText.Get("panels.mirrors_reverse_only"),
                UiText.Get("panels.mirrors_reverse_only_hint"), ate: () => raizOrig);
            var nota = Texto(card, "txt2", 12, Theme.TextoMudo);
            nota.verticalOverflow = VerticalWrapMode.Overflow;
        }
    }

    // Luz do dia (HUD Canvas / botoesAjustesLuzDia)
    internal sealed class TelaLuzDia : TelaPainel
    {
        protected override string Canvas => "Canvas";
        protected override string Painel => "botoesAjustesLuzDia";
        protected override string Titulo => UiText.Get("panels.daylight");
        protected override float Largura => 760;

        protected override void Construir()
        {
            var card = Janela("btFecharTela");
            var area = AreaRolavel(card, 620);
            Comecar(area, raizOrig, () => raizOrig);

            OpSecao(UiText.Get("panels.sun_intensity"));
            OpSlider("SliderRotSol", UiText.Get("panels.sun_position"));
            OpSlider("SliderRotIntensidadeIluminacao", UiText.Get("panels.light_intensity"));
            OpSlider("SliderIntensidadeBrancoLuzDia", UiText.Get("panels.white_daylight"));

            OpSecao(UiText.Get("panels.behavior"));
            OpChave("tgUsarDirectionalLight", UiText.Get("panels.directional_sun"),
                dica: UiText.Get("panels.directional_sun_hint"));
            OpChave("tgCorAmbienteBaseadaNoCeu", UiText.Get("panels.sky_ambient"),
                dica: UiText.Get("panels.sky_ambient_hint"));
            OpChave("tgPersonalizarCorAmbienteDia", UiText.Get("panels.custom_ambient"));

            var ignorados = new System.Collections.Generic.HashSet<string> { "btFecharTela", "fundo pra n clicar", "fundo" };
            if (Application.platform != RuntimePlatform.Android && Application.platform != RuntimePlatform.IPhonePlayer)
                ignorados.Add("tgReduzirIluminacaoExageradaCelular");
            OpRestantes(ignorados, UiText.Get("panels.other_adjustments"));
        }
    }

    // Efeitos visuais em partida (HUD Canvas / botoesAjustesEfeitosUnity)
    internal sealed class TelaEfeitos : TelaPainel
    {
        protected override string Canvas => "Canvas";
        protected override string Painel => "botoesAjustesEfeitosUnity";
        protected override string Titulo => UiText.Get("panels.visual_effects_post");
        protected override float Largura => 720;

        protected override void Construir()
        {
            var card = Janela("btFecharTela");
            var area = AreaRolavel(card, 620);
            Comecar(area, raizOrig, () => raizOrig);

            OpSecao(UiText.Get("panels.ready_profiles"));
            OpOpcoes(UiText.Get("panels.effects_quality"), null, false,
                "tgEfeitosNenhum", "tgEfeitosPadroes", "tgEfeitosLow", "tgEfeitosMedium", "tgEfeitosHigh");

            OpSecao(UiText.Get("panels.individual_effects"));
            OpChave("tgEfeitosBloom", UiText.Get("panels.bloom"),
                dica: UiText.Get("panels.bloom_hint"));
            OpChave("tgEfeitosAO", UiText.Get("panels.ao"),
                dica: UiText.Get("panels.ao_hint"));
            OpChave("tgEfeitosMotionBlur", UiText.Get("panels.motion_blur"),
                dica: UiText.Get("panels.motion_blur_hint"));
            OpChave("tgEfeitosSSR", UiText.Get("panels.ssr"), gpu: true,
                dica: UiText.Get("panels.ssr_hint"));

            var ignorados = new System.Collections.Generic.HashSet<string> { "btFecharTela", "fundo pra n clicar", "fundo", "grupos radio button efeitos" };
            if (Application.platform != RuntimePlatform.Android && Application.platform != RuntimePlatform.IPhonePlayer)
                ignorados.Add("tgEfeitosMobile");
            OpRestantes(ignorados, UiText.Get("panels.other_controls"));
        }
    }

    // Terreno e vegetação (HUD Canvas / botoesControlesTerreno)
    internal sealed class TelaTerreno : TelaPainel
    {
        protected override string Canvas => "Canvas";
        protected override string Painel => "botoesControlesTerreno";
        protected override string Titulo => UiText.Get("panels.terrain_vegetation");
        protected override float Largura => 760;

        protected override void Construir()
        {
            var card = Janela("btFecharTela");
            var area = AreaRolavel(card, 580);
            Comecar(area, raizOrig, () => raizOrig);

            OpSecao(UiText.Get("panels.vegetation_details"));
            OpChave("tgTerrDetalhes", UiText.Get("panels.terrain_details"));
            OpChave("tgTerrDetalhesPatches", UiText.Get("panels.detail_patches"));
            OpSlider("txtDetDist/slide (2)", UiText.Get("panels.detail_distance"), valor: "txtDetDist/valor");
            OpSlider("txtDetDens/slide (3)", UiText.Get("panels.grass_density"), valor: "txtDetDens/valor");
            OpSlider("txtTreeDist/slide (4)", UiText.Get("panels.tree_distance"), valor: "txtTreeDist/valor");
            OpSlider("txtBillBoard Start/slide (5)", UiText.Get("panels.billboard_distance"), valor: "txtBillBoard Start/valor");
            OpSlider("txtFadeLenght/slide (6)", UiText.Get("panels.tree_fade"), valor: "txtFadeLenght/valor");
            OpSlider("txtMaxMeshTrees/slide (7)", UiText.Get("panels.max_mesh_trees"), valor: "txtMaxMeshTrees/valor");

            OpSecao(UiText.Get("panels.ground_mesh"));
            OpSlider("txtPixelError/slide", UiText.Get("panels.terrain_precision"), valor: "txtPixelError/valor");
            OpSlider("txtBaseMapDist/slide (1)", UiText.Get("panels.basemap_distance"), valor: "txtBaseMapDist/valor");

            var rod = Rodape(card);
            Acao(rod, "btResetar", Estilo.Fantasma, UiText.Get("panels.restore_previous"), Ico.Reset);
            Kit.Espaco(rod, -1, -1, true);
            Kit.Tam(Acao(rod, "btAplicarESalvar", Estilo.Primario, UiText.Get("panels.apply_save")).btn, 210, 44);
        }
    }

    // Mais opções (F4 — HUD Canvas / botoesControlesExtras): central rápida em duas colunas.
    internal sealed class TelaMaisOpcoes : TelaPainel
    {
        protected override string Canvas => "Canvas";
        protected override string Painel => "botoesControlesExtras";
        protected override string Titulo => UiText.Get("panels.quick_menu");
        protected override float Largura => 980;

        protected override void Construir()
        {
            var card = Janela("btFecharTela");
            var scrollPai = AreaRolavel(card, 740);
            var cols = Kit.Novo("Colunas", scrollPai);
            var hl = Kit.Linha(cols, 18, 0, TextAnchor.UpperLeft);
            hl.childForceExpandWidth = true;

            var cEsq = Kit.Novo("ColEsq", cols);
            Kit.Coluna(cEsq, 8);
            Kit.Tam(cEsq, -1, -1, 1);

            var cDir = Kit.Novo("ColDir", cols);
            Kit.Coluna(cDir, 8);
            Kit.Tam(cDir, -1, -1, 1);

            // --- Coluna Esquerda: HUD, Áudio/Câmera, Viagem ---
            Kit.Tam(Kit.Rotulo(cEsq, UiText.Get("panels.hud")), -1, 18);
            var hudBar = Kit.Novo("HudBar", cEsq);
            var hbl = Kit.Linha(hudBar, 6);
            hbl.childForceExpandWidth = true;
            Kit.Tam(hudBar, -1, 40);

            var btGps = BotaoF(hudBar, () => PorSprite("GPS"), Ico.Globo, Estilo.Secundario, UiText.Get("panels.radar_gps"), null, altura: 40, alin: TextAnchor.MiddleCenter);
            Kit.Tam(btGps.btn, -1, 40, 1);
            Sync(() => btGps.Selecionado(HudRadar.GpsVisivel));

            var btFps = BotaoF(hudBar, () => PorSprite("FPS"), Ico.Gpu, Estilo.Secundario, "FPS", null, altura: 40, alin: TextAnchor.MiddleCenter);
            Kit.Tam(btFps.btn, -1, 40, 1);

            var btPerf = BotaoF(hudBar, P("btFPSVelho"), Ico.Info, Estilo.Secundario, UiText.Get("panels.info"), null, altura: 40, alin: TextAnchor.MiddleCenter);
            Kit.Tam(btPerf.btn, -1, 40, 1);

            Comecar(cEsq, raizOrig, () => raizOrig);
            OpSecao(UiText.Get("panels.audio_camera"));
            OpSlider("SliderVolume", UiText.Get("panels.master_volume"), valor: "textoVolume");
            OpSlider("sliderFOVexterno", UiText.Get("panels.external_fov"), valor: "textoFOVexterno");

            OpSecao(UiText.Get("panels.trip_vehicle"));
            OpSeletor("dropListaEscolhaEntrypoints", UiText.Get("panels.starting_point"));
            OpChave("tgReposicionarBusao", UiText.Get("panels.reposition"),
                dica: UiText.Get("panels.reposition_hint"));
            OpAcao("btLimparColisoes", UiText.Get("panels.clear_collisions"), UiText.Get("native.limpar"));
            OpAcao("btForcarDesembarque", UiText.Get("panels.force_alighting"), UiText.Get("common.run"));
            OpAcao("btForcarDesembarque2", UiText.Get("panels.alt_alighting"), UiText.Get("common.run"));

            // --- Coluna Direita: Tempo, Rotas e Sub-painéis ---
            Kit.Tam(Kit.Rotulo(cDir, UiText.Get("panels.time_sky")), -1, 18);
            var tBar = Kit.Novo("TempoBar", cDir);
            var tbl = Kit.Linha(tBar, 6);
            tbl.childForceExpandWidth = true;
            Kit.Tam(tBar, -1, 40);
            Kit.Tam(BotaoF(tBar, P("btTempoX2"), Ico.Play, Estilo.Secundario, UiText.Get("panels.time_x2"), null, altura: 40, alin: TextAnchor.MiddleCenter).btn, -1, 40, 1);
            Kit.Tam(BotaoF(tBar, P("btTempoX5"), Ico.Avancar, Estilo.Secundario, UiText.Get("panels.time_x5"), null, altura: 40, alin: TextAnchor.MiddleCenter).btn, -1, 40, 1);
            Kit.Tam(BotaoF(tBar, P("btTrocaCeu"), Ico.Brilho, Estilo.Secundario, UiText.Get("panels.change_sky"), null, altura: 40, alin: TextAnchor.MiddleCenter).btn, -1, 40, 1);

            Kit.Espaco(cDir, 4);
            Kit.Tam(Kit.Rotulo(cDir, UiText.Get("panels.adjust_panels")), -1, 18);
            GradePaineis(cDir,
                ("btEspelhosVirtuais", Ico.Camera, UiText.Get("panels.virtual_mirrors")),
                ("btModsDeLetreiros", Ico.Letreiro, UiText.Get("panels.destination_signs")),
                ("btAjusteIluminacao", Ico.Lampada, UiText.Get("panels.sky_lighting")),
                ("btEfeitos", Ico.Video, UiText.Get("panels.visual_effects")),
                ("btSombras", Ico.Nuvem, "Sombras"),
                ("btCorAmbiente", Ico.Brilho, UiText.Get("panels.ambient_color")),
                ("btOpcoesTerreno", Ico.Globo, UiText.Get("panels.terrain_trees")),
                ("btDificuldadeCarga", Ico.Adicionar, UiText.Get("panels.cargo_trailer")));

            var btCfg = BotaoF(cDir, P("btOpcoesInGame"), Ico.Config, Estilo.Secundario, UiText.Get("panels.all_settings"), null, altura: 42);
            Kit.Tam(btCfg.btn, -1, 42);

            Kit.Espaco(cDir, 4);
            Kit.Tam(Kit.Rotulo(cDir, UiText.Get("panels.change_route")), -1, 18);
            var rBar = Kit.Novo("RotaBar", cDir);
            var rl = Kit.Linha(rBar, 6);
            rl.childForceExpandWidth = true;
            Kit.Tam(rBar, -1, 40);
            Kit.Tam(BotaoF(rBar, P("btTrocarMapa"), Ico.Globo, Estilo.Secundario, UiText.Get("panels.change_map"), null, altura: 40, alin: TextAnchor.MiddleCenter).btn, -1, 40, 1);
            Kit.Tam(BotaoF(rBar, P("btTrocarLinha"), Ico.Avancar, Estilo.Secundario, UiText.Get("panels.change_line"), null, altura: 40, alin: TextAnchor.MiddleCenter).btn, -1, 40, 1);

            Comecar(cDir, raizOrig, () => raizOrig);
            OpRestantes(new System.Collections.Generic.HashSet<string>
            {
                "fundo pra n clicar", "fundo", "btFecharTela", "letMais", "letMenos", "txtTrocarMapaLinha",
                "btFPS", "btFPSVelho", "SliderVolume", "textoVolume", "sliderFOVexterno", "textoFOVexterno",
                "dropListaEscolhaEntrypoints", "tgReposicionarBusao", "btLimparColisoes", "btForcarDesembarque", "btForcarDesembarque2",
                "btTempoX2", "btTempoX5", "btTrocaCeu", "btEspelhosVirtuais", "btModsDeLetreiros",
                "btAjusteIluminacao", "btEfeitos", "btSombras", "btCorAmbiente", "btOpcoesTerreno",
                "btDificuldadeCarga", "btOpcoesInGame", "btTrocarMapa", "btTrocarLinha",
            }, UiText.Get("settings.other_options"));
        }

        void GradePaineis(Transform pai, params (string caminho, string icone, string rotulo)[] itens)
        {
            RectTransform row = null;
            for (int i = 0; i < itens.Length; i++)
            {
                if (i % 2 == 0)
                {
                    row = Kit.Novo("Grade", pai);
                    var rl = Kit.Linha(row, 6);
                    rl.childForceExpandWidth = true;
                    Kit.Tam(row, -1, 40);
                    var rLinha = row;
                    Sync(() =>
                    {
                        bool vis = false;
                        for (int k = 0; k < rLinha.childCount; k++)
                            if (rLinha.GetChild(k).gameObject.activeSelf) { vis = true; break; }
                        if (rLinha.gameObject.activeSelf != vis) rLinha.gameObject.SetActive(vis);
                    });
                }
                var (c, ic, r) = itens[i];
                var b = BotaoF(row, P(c), ic, Estilo.Secundario, r, null, altura: 40);
                Kit.Tam(b.btn, -1, 40, 1);
            }
        }

        // Dois botões do original se chamam "btFPS"; o ícone (sprite) diz qual é qual.
        Transform PorSprite(string sprite)
        {
            for (int i = 0; i < raizOrig.childCount; i++)
            {
                var f = raizOrig.GetChild(i);
                var img = f.GetComponent<Image>();
                if (f.GetComponent<Button>() != null && img != null && img.sprite != null && img.sprite.name == sprite) return f;
            }
            return null;
        }
    }
}
