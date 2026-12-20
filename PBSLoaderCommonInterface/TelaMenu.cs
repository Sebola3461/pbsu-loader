using PBSLoaderCommonInterface.Localization;
using UnityEngine;
using UnityEngine.UI;

namespace PBSLoaderCommonInterface
{
    // Menu principal (cena cenaCARREGA0, Canvas com MEPCanvasStart), no formato do hub do DiRT Rally 2.0:
    //   esquerda: jogar (as três ações), condições da viagem (numa janela), o que leva a outras telas
    //             (configurações, mods) e o aviso que o jogo exibir;
    //   resto:    livre para as cinematográficas dos ônibus (ou a foto de fundo).
    // Fica de fora o que não ajuda a jogar: tutorial, grupo de fãs, redes sociais, "Download para PC",
    // pedidos de apoio, aviso de mods, opt-in de anúncios, e os atalhos que repetem a tela de
    // configurações (presets gráficos, reset, sons/extras soltos). Os originais continuam escondidos.
    internal sealed class TelaMenu : Tela
    {
        const string ME = "MENU ENTRADA";
        const float M = 28, G = 16, Topo = 72 + 16, Base = Kit.AlturaRodape + 16;

        protected override string NomeCanvas => "Canvas";
        protected override bool TransicaoCheia => true;
        protected override string FilhoObrigatorio => ME;
        protected override string[] Cobertos => new[]
        {
            "fundo aviso (1)", "txtAVISO MODS", "Image", "logo pbsc", "fundo aviso", "texto aviso da colaboracao",
            "btPatrocine", "painel avisos mais", "painel aviso nao suporado", "btContinuar Jogo", "txt Continuar Jogo",
            "btIniciar Jogo", "txt Iniciar Jogo", "btGrupos Fas", "txt Grupo de Fas", "bt Tutorial", "txt Tutorial",
            "fundo tex", ME, "btGrupoBotoes",
        };

        protected override void Construir()
        {
            var foto = Kit.Atmosfera(raiz, true);
            // Cinematográficas dos ônibus em 3D (estúdio escuro). Enquanto o primeiro ônibus carrega, o fundo
            // fica escuro (a foto antiga do jogo aparecia na abertura); a foto só volta sem cinema possível.
            var cine = Kit.Encher(Kit.Novo("Cinema", raiz)).gameObject.AddComponent<RawImage>();
            cine.raycastTarget = false;
            cine.enabled = false;
            cine.transform.SetSiblingIndex(foto.transform.GetSiblingIndex() + 1);
            float mistura = 0f;
            Sync(() =>
            {
                var o = O("Image")?.GetComponent<RawImage>();
                var tex = o != null ? o.texture : null;
                if (foto.texture != tex) foto.texture = tex;
                Garagem.Previa3D.PedirCinema();
                bool ativo = Garagem.Previa3D.CinemaAtivo && Garagem.Previa3D.SaidaCinema != null;
                mistura = Mathf.MoveTowards(mistura, ativo ? 1f : 0f, Anim.Dt / 1.2f);
                foto.enabled = tex != null && Garagem.Previa3D.CinemaIndisponivel;
                if (foto.enabled) foto.color = new Color(0.5f, 0.5f, 0.52f, 1f);
                cine.enabled = mistura > 0f;
                if (cine.enabled)
                {
                    if (cine.texture != Garagem.Previa3D.SaidaCinema) cine.texture = Garagem.Previa3D.SaidaCinema;
                    float k = 1f - Garagem.Previa3D.Escuro; // cortes entre ônibus passam pelo preto
                    cine.color = new Color(k, k, k, Anim.Expo(mistura));
                }
            });
            // Escurece a lateral esquerda para a coluna ler bem sobre a foto.
            var gl = Kit.Encher(Kit.Novo("GradLateral", raiz)).gameObject.AddComponent<RawImage>();
            gl.texture = Theme.GradienteLateral; gl.raycastTarget = false; gl.color = new Color(1, 1, 1, 0.85f);

            Cabecalho();
            ColunaJogar();
            JanelaCondicoes();
            JanelaIdioma();
            Kit.Rodape(raiz, () =>
            {
                // Versão do jogo ("L0/Free (BETA v307 - PC Direct3D11)").
                var v = Orig.Texto(O(ME + "/txtIdentificaColaborador"));
                return "Proton Bus" + (string.IsNullOrWhiteSpace(v) ? "" : "  ·  " + Orig.Limpo(v));
            });
        }

        // Cabeçalho: idioma, ajuda e conta à direita; sair isolado no fim.
        void Cabecalho()
        {
            Kit.Cabecalho(raiz, "Proton Bus", UiText.Get("menu.subtitle"), out _, out var acoes);
            foreach (var idioma in UiLanguageCodes.All)
            {
                var escolhido = idioma;
                var b = Kit.NovoBotao(acoes, UiLanguageCodes.ToTag(idioma).ToUpperInvariant(), null,
                    idioma == UiText.Current ? Estilo.Primario : Estilo.Secundario, () => EscolherIdioma(escolhido), 40, 13, TextAnchor.MiddleCenter);
                Kit.Tam(b.btn, 44, 40);
                b.visual.dica = Kit.Dica(b.go.GetComponent<RectTransform>(), UiText.Get("language.hint"), abaixo: true);
            }
            Kit.Espaco(acoes, -1, 10);
            IconeComDica(acoes, ME + "/btSobre", Ico.Ajuda, UiText.Get("menu.about"));
            IconeComDica(acoes, ME + "/btConta", Ico.Contato, UiText.Get("menu.account"));
            Kit.DivisoriaV(acoes, 24);
            var sair = Botao(acoes, ME + "/btSairGame", Ico.Desligar, Estilo.Perigo, null, null, ME, altura: 40);
            sair.visual.dica = Kit.Dica(sair.go.GetComponent<RectTransform>(), UiText.Get("menu.quit"), abaixo: true);
        }

        Transform BotaoNativoDeIdioma(string caminho) => O(ME + caminho);

        void EscolherIdioma(UiLanguage idioma)
        {
            UiText.Choose(idioma);
            NativeLanguage.Apply(idioma, BotaoNativoDeIdioma);
        }

        // Primeira abertura: o jogador escolhe antes de usar o menu. Cada opção aparece no próprio idioma.
        void JanelaIdioma()
        {
            NativeLanguage.ReconcileOnce(BotaoNativoDeIdioma);
            Sync(() => NativeLanguage.ReconcileOnce(BotaoNativoDeIdioma));
            if (UiText.HasChoice) return;

            var card = Kit.Modal(raiz, 520, out var janela);
            Kit.Tam(Kit.Texto(card, "Escolha o idioma · Elige el idioma · Choose your language", 18, Theme.Texto, true), -1, 28);
            Kit.Divisoria(card);
            foreach (var idioma in UiLanguageCodes.All)
            {
                var escolhido = idioma;
                var chave = idioma switch
                {
                    UiLanguage.Spanish => "language.spanish",
                    UiLanguage.English => "language.english",
                    _ => "language.portuguese",
                };
                Kit.NovoBotao(card, UiText.Get(chave), null, Estilo.Secundario, () =>
                {
                    janela.SetActive(false);
                    EscolherIdioma(escolhido);
                }, 48);
            }
            Anim.Aparecer(janela, card);
        }

        void IconeComDica(Transform pai, string caminho, string icone, string dica)
        {
            var b = Botao(pai, caminho, icone, Estilo.Icone, null, null, ME, altura: 40);
            b.visual.dica = Kit.Dica(b.go.GetComponent<RectTransform>(), dica, abaixo: true);
        }

        RectTransform Coluna(string nome, float largura, bool daDireita)
        {
            var rt = Kit.Novo(nome, raiz);
            rt.anchorMin = new Vector2(daDireita ? 1 : 0, 0); rt.anchorMax = new Vector2(daDireita ? 1 : 0, 1);
            rt.pivot = new Vector2(daDireita ? 1 : 0, 0.5f);
            rt.offsetMin = new Vector2(daDireita ? -M - largura : M, Base);
            rt.offsetMax = new Vector2(daDireita ? -M : M + largura, -Topo);
            Kit.Fundo(rt, Theme.Solido, Theme.Painel);
            var vl = Kit.Coluna(rt, 8);
            Kit.Pad(vl, 20, 20, 20, 20);
            return rt;
        }

        void Secao(Transform pai, string titulo, bool espacoAntes = true)
        {
            if (espacoAntes) Kit.Espaco(pai, 12);
            Kit.Tam(Kit.Rotulo(pai, titulo), -1, 16);
        }

        void ColunaJogar()
        {
            var col = Coluna("Jogar", 440, false);
            Secao(col, UiText.Get("menu.play"), false);
            AcaoPrincipal(col, 1, "btIniciar Jogo", "txt Iniciar Jogo", UiText.Get("menu.start"), UiText.Get("menu.start_hint"), true);
            AcaoPrincipal(col, 2, "btContinuar Jogo", "txt Continuar Jogo", UiText.Get("menu.continue"), UiText.Get("menu.continue_hint"), false);
            AcaoPrincipal(col, 3, ME + "/btCarregar Salvo", ME + "/txt Carregar Salvo", UiText.Get("menu.load"), UiText.Get("menu.load_hint"), false, ME);
            AcoesDeMods(col, 4);

            Secao(col, UiText.Get("menu.settings_section"));
            Kit.NovoBotao(col, UiText.Get("menu.trip_conditions"), Ico.Nuvem, Estilo.Fantasma, () => AbrirCondicoes(true), 40);
            Navega(Item(col, ME + "/btOpcoesGraficas", Ico.Config, UiText.Get("menu.settings"), null));
            Item(col, ME + "/btTeclado", Ico.Teclado, UiText.Get("menu.controls"), null);

            Secao(col, UiText.Get("common.mods"));
            Item(col, ME + "/btMods", Ico.Pasta, UiText.Get("menu.open_mods_folder"), null);
            Item(col, ME + "/btBaixarMods", Ico.Download, UiText.Get("menu.download_mods"), null);
            Kit.NovoBotao(col, UiText.Get("menu.mod_options"), Ico.Config, Estilo.Fantasma, () => PainelMods.Abrir(), 40);

            Kit.Espaco(col, -1, -1, true);
            // Aviso só quando o jogo o exibe (versão não suportada).
            Aviso(col, "painel aviso nao suporado/txt pagamento urbano", Theme.Aviso, UiText.Get("common.notice"));
            var pol = Botao(col, ME + "/txt Politica de Privacidade", null, Estilo.Fantasma, UiText.Get("menu.privacy"), "", ME, altura: 32);
            pol.maiusculas = false;
            pol.rotulo.fontSize = 13;
            pol.visual.tN = Theme.TextoMudo; // link discreto (o motor de estados pinta o texto)
        }

        // Ação principal como linha grande numerada (os tiles do hub do DiRT): 01 INICIAR JOGO / descrição.
        // A ação de destaque é um bloco vermelho, como o botão principal.
        void AcaoPrincipal(Transform pai, int n, string caminho, string caminhoRotulo, string rotulo, string meta, bool destaque, string ate = null)
        {
            var item = NovaAcao(pai, n, rotulo, meta, null);
            if (destaque)
            {
                var v = item.b.visual;
                v.fN = Theme.Acento; v.fH = Theme.AcentoHover; v.fP = Theme.AcentoPress; v.fA = Theme.AcentoHover;
                v.tN = v.tH = v.tA = Color.white;
                v.mH = v.mA = new Color(0, 0, 0, 0);
                item.indice.color = Theme.Tingir(Theme.Acento, Color.white, 0.75f);
                item.meta.color = Color.white;
            }
            Vincular(item.b, P(caminho), P(caminhoRotulo), P(ate));
            if (n == 1) Navega(item.b); // "Iniciar jogo" vai para a seleção do veículo
        }

        static Kit.ItemLista NovaAcao(Transform pai, int n, string rotulo, string meta, System.Action aoClicar)
        {
            var item = Kit.NovoItemLista(pai, n, rotulo.ToUpperInvariant(), meta, aoClicar);
            item.b.maiusculas = true;
            item.nome.fontSize = 20;
            item.nome.fontStyle = FontStyle.BoldAndItalic;
            Kit.Tam(item.nome, -1, 24);
            Kit.Tam(item.b.go.GetComponent<RectTransform>(), -1, 66);
            return item;
        }

        void AcoesDeMods(Transform pai, int primeiro)
        {
            var bloco = Kit.Novo("AcoesDeMods", pai);
            Kit.Coluna(bloco, 8);
            bloco.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            int versao = -1;
            Sync(() =>
            {
                if (versao == Menu.Versao) return;
                versao = Menu.Versao;
                for (int i = bloco.childCount - 1; i >= 0; i--) Object.Destroy(bloco.GetChild(i).gameObject);
                int n = primeiro;
                foreach (var a in Menu.Acoes)
                {
                    var acao = a;
                    NovaAcao(bloco, n++, acao.Rotulo, acao.Descricao, () => Menu.Rodar(acao));
                }
                bloco.gameObject.SetActive(Menu.Acoes.Count > 0);
            });
        }

        // Item de menu com rótulo fixo (os textos do jogo variam: "Opções do Simulador", "Pasta dos mods"...).
        Kit.Botao Item(Transform pai, string caminho, string icone, string rotulo, string caminhoRotulo) =>
            Botao(pai, caminho, icone, Estilo.Fantasma, rotulo, caminhoRotulo, ME, altura: 40);

        // Condições da próxima viagem numa janela (as chaves existem só nesta cena do jogo): o lado
        // direito da tela fica livre para o fundo.
        GameObject _condicoes;

        void JanelaCondicoes()
        {
            var card = Kit.Modal(raiz, 540, out _condicoes);
            var cab = Kit.Novo("Cabecalho", card);
            Kit.Linha(cab, 12);
            Kit.Tam(cab, -1, 40);
            Kit.Tam(Kit.Texto(cab, UiText.Get("menu.trip_conditions"), 22, Theme.Texto, true), -1, 40, 1);
            Kit.NovoBotao(cab, null, Ico.Fechar, Estilo.Icone, () => AbrirCondicoes(false), 36);
            Kit.Divisoria(card);

            var cond = Kit.Novo("Condicoes", card);
            Kit.Coluna(cond, 8);
            Secao(cond, UiText.Get("menu.weather_time"));
            ChaveExplicadaF(cond, P(ME + "/tgJogarANoite"), UiText.Get("menu.night"),
                UiText.Get("menu.night_hint"), ate: P(ME));
            ChaveExplicadaF(cond, P(ME + "/tgHorarioLocal"), UiText.Get("menu.local_time"),
                UiText.Get("menu.local_time_hint"), ate: P(ME));
            Chave(cond, ME + "/tgChuva", ME, moldura: true, rotuloFixo: UiText.Get("menu.rain"));
            Chave(cond, ME + "/tgNeve", ME, moldura: true, rotuloFixo: UiText.Get("menu.snow"));

            Secao(cond, UiText.Get("menu.passengers_diagnostics"));
            Chave(cond, ME + "/tgMascaras", ME, moldura: true, rotuloFixo: UiText.Get("menu.masks"));
            ChaveExplicadaF(cond, P(ME + "/tgSystemInfo"), UiText.Get("menu.system_info"),
                UiText.Get("menu.system_info_hint"), UiText.Get("menu.diagnostics"), Theme.Dado, ate: P(ME));

            _condicoes.AddComponent<Button>().onClick.AddListener((UnityEngine.Events.UnityAction)(System.Action)(() => AbrirCondicoes(false)));
            _condicoes.SetActive(false);

            Sync(() =>
            {
                if (_condicoes != null && _condicoes.activeSelf && Input.GetKeyDown(KeyCode.Escape))
                    AbrirCondicoes(false);
            });
        }

        internal void AbrirCondicoes(bool abrir)
        {
            if (_condicoes == null || _condicoes.activeSelf == abrir) return;
            _condicoes.SetActive(abrir);
            if (abrir) Anim.Aparecer(_condicoes, _condicoes.transform.Find("Janela"));
        }

        // Cartão de aviso espelhando um aviso do jogo: marca colorida à esquerda.
        void Aviso(Transform pai, string caminho, Color cor, string rotulo)
        {
            var card = Kit.Painel(pai, UiText.Get("common.notice"), Theme.Tingir(Theme.Painel, cor, 0.08f));
            Kit.Marca(card, cor, 3);
            var vl = Kit.Coluna(card, 6);
            Kit.Pad(vl, 16, 14, 12, 12);
            Kit.Tam(Kit.Rotulo(card, rotulo, Theme.TamRotulo, cor), -1, 14);
            var t = Texto(card, caminho, 13, Theme.TextoDim, alvoVisivel: card.gameObject);
            t.font = Theme.TextoCorrido;
            t.verticalOverflow = VerticalWrapMode.Overflow;
        }
    }
}
