using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PbsuLoader
{
    /// <summary>
    /// Janela principal do PBSLoader: cabeçalho com status do jogo/MelonLoader, banners inteligentes de atualização,
    /// busca e filtros de mods, lista com dependências automáticas, cartão de detalhes, log recolhível e barra de ações.
    /// </summary>
    class Janela : Form
    {
        enum FiltroLista { Todos, Instalados, Atualizacoes, Comunidade }

        readonly string[] _args;
        readonly string _modDoSite; // id vindo de pbsloader://mod/<id>: pré-selecionado na primeira lista
        bool _escolhidoDoSite;
        readonly Queue<string> _pendentes = new Queue<string>(); // ids chegando pelo pipe, para a próxima lista

        Catalogo _cat;
        string _jogo, _versaoJogo, _versaoMelon;
        Registro _reg;
        List<EstadoMod> _estados = new List<EstadoMod>();
        readonly HashSet<string> _marcados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Lancamento _novoInstalador;
        bool _avisoInstaladorDispensado;
        bool _ocupado, _marcando, _aceitarPre, _logAberto;
        FiltroLista _filtro = FiltroLista.Todos;
        List<string> _pastasDev;

        // Cabeçalho
        readonly Label _chipJogo = new Label { AutoSize = true, Font = Tema.FontePequena, Padding = new Padding(8, 3, 8, 3) };
        readonly Label _chipMelon = new Label { AutoSize = true, Font = Tema.FontePequena, Padding = new Padding(8, 3, 8, 3) };
        readonly LinkLabel _chipUpdateDispensado = new LinkLabel { AutoSize = true, Visible = false, Font = Tema.FontePequena, Padding = new Padding(4, 3, 4, 3), LinkColor = Tema.InfoTexto, ActiveLinkColor = Tema.Texto };
        readonly TextBox _pasta = new TextBox { ReadOnly = true, Dock = DockStyle.Fill, BackColor = Tema.Campo, ForeColor = Tema.TextoSecundario, BorderStyle = BorderStyle.FixedSingle };
        readonly Button _escolher = Tema.CriarBotao("Escolher...", Tema.BotaoSecundario, Tema.BotaoSecundarioHover);
        readonly Button _abrirMods = Tema.CriarBotao("Pasta Mods", Tema.BotaoSecundario, Tema.BotaoSecundarioHover);
        readonly Button _verificar = Tema.CriarBotao("Verificar", Tema.BotaoSecundario, Tema.BotaoSecundarioHover);

        // Banners inteligentes de atualização / alerta
        readonly Panel _bannerInstalador = new Panel { Dock = DockStyle.Top, Height = 44, Visible = false, BackColor = Tema.BannerInfoFundo, Padding = new Padding(14, 0, 12, 0) };
        readonly Label _lblBannerInstalador = new Label { Dock = DockStyle.Fill, ForeColor = Tema.Texto, Font = Tema.FonteCorpo, TextAlign = ContentAlignment.MiddleLeft };
        readonly Button _btnAtualizarInstalador = Tema.CriarBotao("Atualizar launcher", Tema.Primario, Tema.PrimarioHover, negrito: true);
        readonly Button _btnDispensarInstalador = Tema.CriarBotao("Mais tarde", Tema.BotaoSecundario, Tema.BotaoSecundarioHover, Tema.TextoSecundario);

        readonly Panel _bannerUpdates = new Panel { Dock = DockStyle.Top, Height = 44, Visible = false, BackColor = Tema.BannerAvisoFundo, Padding = new Padding(14, 0, 12, 0) };
        readonly Label _lblBannerUpdates = new Label { Dock = DockStyle.Fill, ForeColor = Tema.AvisoTexto, Font = Tema.FonteCorpo, TextAlign = ContentAlignment.MiddleLeft };
        readonly Button _btnAtualizarTudo = Tema.CriarBotao("Atualizar tudo", Color.FromArgb(180, 83, 9), Color.FromArgb(217, 119, 6), negrito: true);

        readonly Panel _bannerJogo = new Panel { Dock = DockStyle.Top, Height = 44, Visible = false, BackColor = Tema.BannerErroFundo, Padding = new Padding(14, 0, 12, 0) };
        readonly Label _lblBannerJogo = new Label { Dock = DockStyle.Fill, ForeColor = Tema.ErroTexto, Font = Tema.FonteCorpo, TextAlign = ContentAlignment.MiddleLeft };
        readonly Button _btnEscolherBanner = Tema.CriarBotao("Escolher pasta...", Tema.BotaoSecundario, Tema.BotaoSecundarioHover);

        // Barra de busca e filtros
        readonly TextBox _busca = new TextBox { Width = 220, BackColor = Tema.Campo, ForeColor = Tema.Texto, BorderStyle = BorderStyle.FixedSingle, Font = Tema.FonteCorpo };
        readonly Button _fTodos = Tema.CriarBotao("Todos", Tema.Primario, Tema.PrimarioHover);
        readonly Button _fInstalados = Tema.CriarBotao("Instalados", Tema.BotaoSecundario, Tema.BotaoSecundarioHover);
        readonly Button _fAtualizacoes = Tema.CriarBotao("Atualizações", Tema.BotaoSecundario, Tema.BotaoSecundarioHover);
        readonly Button _fComunidade = Tema.CriarBotao("Comunidade", Tema.BotaoSecundario, Tema.BotaoSecundarioHover);
        readonly CheckBox _beta = new CheckBox { Text = "Versões de teste", AutoSize = true, ForeColor = Tema.TextoSecundario, Font = Tema.FontePequena };
        readonly CheckBox _dev = new CheckBox { Text = "Modo dev", AutoSize = true, ForeColor = Tema.TextoSecundario, Font = Tema.FontePequena };
        readonly LinkLabel _editarPastasDev = new LinkLabel { Text = "pastas...", AutoSize = true, Font = Tema.FontePequena, LinkColor = Tema.InfoTexto, ActiveLinkColor = Tema.Texto };

        // Lista de mods (OwnerDraw escuro)
        readonly ListView _lista = new ListView
        {
            View = View.Details,
            CheckBoxes = true,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            OwnerDraw = true,
            BorderStyle = BorderStyle.None,
            BackColor = Tema.Superficie,
            ForeColor = Tema.Texto,
            Dock = DockStyle.Fill,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
        };

        // Cartão de detalhes do mod selecionado
        readonly Panel _cardDetalhe = new Panel { Dock = DockStyle.Bottom, Height = 74, BackColor = Tema.Superficie, Padding = new Padding(14, 10, 14, 10) };
        readonly Label _detalheTitulo = new Label { AutoSize = true, ForeColor = Tema.Texto, Font = Tema.FonteSubtitulo };
        readonly LinkLabel _detalheLink = new LinkLabel { AutoSize = true, Visible = false, Text = "Abrir página do mod ↗", Font = Tema.FontePequena, LinkColor = Tema.InfoTexto, ActiveLinkColor = Tema.Texto };
        readonly Label _detalheTexto = new Label { Dock = DockStyle.Fill, ForeColor = Tema.TextoSecundario, Font = Tema.FonteCorpo };

        // Log recolhível
        readonly Panel _painelLog = new Panel { Dock = DockStyle.Bottom, Height = 128, Visible = false, BackColor = Tema.Campo, Padding = new Padding(12, 6, 12, 8) };
        readonly TextBox _log = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            BackColor = Tema.Campo,
            ForeColor = Tema.TextoSecundario,
            BorderStyle = BorderStyle.None,
            Font = Tema.FonteMono,
        };

        // Rodapé fixo
        readonly Button _toggleLog = Tema.CriarBotao("▸ Log", Tema.BotaoSecundario, Tema.BotaoSecundarioHover, Tema.TextoSecundario);
        readonly Label _statusRodape = new Label { AutoSize = true, ForeColor = Tema.TextoSecundario, Font = Tema.FontePequena, Padding = new Padding(8, 7, 8, 0) };
        readonly ProgressBar _progresso = new ProgressBar { Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 24, Width = 110, Height = 14, Visible = false, Margin = new Padding(6, 8, 6, 0) };
        readonly Button _removerTudo = Tema.CriarBotao("Desinstalar tudo...", Tema.BotaoPerigoFundo, Tema.BotaoPerigoHover, Tema.ErroTexto);
        readonly Button _aplicar = Tema.CriarBotao("Aplicar", Tema.Primario, Tema.PrimarioHover, negrito: true);
        readonly Button _jogar = Tema.CriarBotao("▶ Jogar", Tema.Sucesso, Tema.SucessoHover, negrito: true);

        readonly Button _simpleMode = Tema.CriarBotao("Modo simples", Tema.BotaoSecundario, Tema.BotaoSecundarioHover, Tema.TextoSecundario);

        /// <summary>O jogador pediu para voltar à tela inicial.</summary>
        public event Action SimpleModeRequested;
        /// <summary>Pasta do jogo em uso, ou null.</summary>
        public string GameFolder => _jogo;

        const string PlaceholderBusca = "Buscar mods...";

        public Janela(string[] args)
        {
            _args = args;
            _modDoSite = args.Select(Protocolo.IdDoArgumento).FirstOrDefault(id => id != null);

            Text = "PBSLoader " + Programa.Versao;
            Font = Tema.FonteCorpo;
            BackColor = Tema.Fundo;
            ForeColor = Tema.Texto;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(960, 680);
            MinimumSize = new Size(760, 520);
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            HandleCreated += (s, e) => Tema.AplicarBarraEscura(this);

            MontarLayout();
            ConfigurarEventos();
        }

        void MontarLayout()
        {
            // 1. Cabeçalho
            var cabecalho = new Panel { Dock = DockStyle.Top, Height = 96, BackColor = Tema.Superficie, Padding = new Padding(16, 12, 16, 10) };
            cabecalho.Paint += (s, e) => Tema.PintarBorda(s, e, Tema.Borda, baseBorda: true);

            var linhaTopo = new TableLayoutPanel { Dock = DockStyle.Top, Height = 34, ColumnCount = 2 };
            linhaTopo.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            linhaTopo.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var tituloFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            var lblMarca = new Label { Text = "PBSLoader", AutoSize = true, Font = Tema.FonteTitulo, ForeColor = Tema.Texto, Margin = new Padding(0, 2, 6, 0) };
            var lblVersao = new Label
            {
                Text = "v" + Programa.Versao,
                AutoSize = true,
                Font = Tema.FontePequena,
                ForeColor = Tema.TextoSecundario,
                BackColor = Tema.Campo,
                Padding = new Padding(6, 3, 6, 3),
                Margin = new Padding(0, 5, 12, 0),
            };
            _chipJogo.Margin = new Padding(0, 4, 6, 0);
            _chipMelon.Margin = new Padding(0, 4, 6, 0);
            _chipUpdateDispensado.Margin = new Padding(4, 4, 0, 0);
            tituloFlow.Controls.AddRange(new Control[] { lblMarca, lblVersao, _chipJogo, _chipMelon, _chipUpdateDispensado });

            var acoesTopo = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, Margin = Padding.Empty };
            _verificar.Margin = new Padding(6, 2, 0, 0);
            _abrirMods.Margin = new Padding(6, 2, 0, 0);
            acoesTopo.Controls.AddRange(new Control[] { _verificar, _abrirMods });

            linhaTopo.Controls.Add(tituloFlow, 0, 0);
            linhaTopo.Controls.Add(acoesTopo, 1, 0);

            var linhaPasta = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 30, ColumnCount = 3 };
            linhaPasta.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            linhaPasta.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            linhaPasta.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var lblPasta = new Label { Text = "Pasta do jogo:", AutoSize = true, ForeColor = Tema.TextoSecundario, Anchor = AnchorStyles.Left, Margin = new Padding(0, 5, 8, 0) };
            _pasta.Margin = new Padding(0, 3, 8, 0);
            _escolher.Margin = new Padding(0, 1, 0, 0);
            linhaPasta.Controls.Add(lblPasta, 0, 0);
            linhaPasta.Controls.Add(_pasta, 1, 0);
            linhaPasta.Controls.Add(_escolher, 2, 0);

            cabecalho.Controls.Add(linhaPasta);
            cabecalho.Controls.Add(linhaTopo);

            // 2. Banners de atualização e alertas
            ConfigurarBanner(_bannerInstalador, Tema.BannerInfoBorda, _lblBannerInstalador, _btnAtualizarInstalador, _btnDispensarInstalador);
            ConfigurarBanner(_bannerUpdates, Tema.BannerAvisoBorda, _lblBannerUpdates, _btnAtualizarTudo);
            ConfigurarBanner(_bannerJogo, Tema.BannerErroBorda, _lblBannerJogo, _btnEscolherBanner);

            // 3. Corpo central (toolbar + lista + detalhe)
            var centro = new Panel { Dock = DockStyle.Fill, BackColor = Tema.Fundo, Padding = new Padding(16, 12, 16, 10) };

            var toolbar = new TableLayoutPanel { Dock = DockStyle.Top, Height = 36, ColumnCount = 2, Margin = Padding.Empty };
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var barraEsquerda = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            _busca.Text = PlaceholderBusca;
            _busca.ForeColor = Tema.TextoDesabilitado;
            _busca.Margin = new Padding(0, 4, 10, 0);
            foreach (var b in new[] { _fTodos, _fInstalados, _fAtualizacoes, _fComunidade })
            {
                b.Font = Tema.FontePequena;
                b.Padding = new Padding(8, 3, 8, 3);
                b.Margin = new Padding(0, 2, 6, 0);
            }
            barraEsquerda.Controls.AddRange(new Control[] { _busca, _fTodos, _fInstalados, _fAtualizacoes, _fComunidade });

            var barraDireita = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            _beta.Margin = new Padding(8, 7, 8, 0);
            _dev.Margin = new Padding(0, 7, 2, 0);
            _editarPastasDev.Margin = new Padding(0, 7, 0, 0);
            barraDireita.Controls.AddRange(new Control[] { _beta, _dev, _editarPastasDev });

            toolbar.Controls.Add(barraEsquerda, 0, 0);
            toolbar.Controls.Add(barraDireita, 1, 0);

            // Container da lista com borda sutil
            var boxLista = new Panel { Dock = DockStyle.Fill, BackColor = Tema.Superficie, Padding = new Padding(1) };
            boxLista.Paint += (s, e) => Tema.PintarBorda(s, e, Tema.Borda, completa: true);

            _lista.Columns.Add("Mod", 290);
            _lista.Columns.Add("Origem", 105);
            _lista.Columns.Add("Instalado", 80);
            _lista.Columns.Add("Disponível", 90);
            _lista.Columns.Add("Situação", 340);
            ConfigurarOwnerDrawLista();
            boxLista.Controls.Add(_lista);

            // Espaçador entre toolbar e lista
            var espaco1 = new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Tema.Fundo };
            var espaco2 = new Panel { Dock = DockStyle.Bottom, Height = 10, BackColor = Tema.Fundo };

            // Cartão de detalhes
            _cardDetalhe.Paint += (s, e) => Tema.PintarBorda(s, e, Tema.Borda, completa: true);
            var topoDetalhe = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 22, WrapContents = false, Margin = Padding.Empty };
            _detalheTitulo.Margin = new Padding(0, 0, 10, 0);
            _detalheLink.Margin = new Padding(0, 2, 0, 0);
            topoDetalhe.Controls.AddRange(new Control[] { _detalheTitulo, _detalheLink });
            _cardDetalhe.Controls.Add(_detalheTexto);
            _cardDetalhe.Controls.Add(topoDetalhe);

            centro.Controls.Add(boxLista);
            centro.Controls.Add(espaco1);
            centro.Controls.Add(toolbar);
            centro.Controls.Add(espaco2);
            centro.Controls.Add(_cardDetalhe);

            // 4. Painel de log recolhível
            _painelLog.Paint += (s, e) => Tema.PintarBorda(s, e, Tema.Borda, topo: true);
            _painelLog.Controls.Add(_log);

            // 5. Rodapé fixo
            var rodape = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Tema.Superficie, Padding = new Padding(16, 10, 16, 10) };
            rodape.Paint += (s, e) => Tema.PintarBorda(s, e, Tema.Borda, topo: true);

            var gridRodape = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
            gridRodape.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            gridRodape.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var rodapeEsq = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            _simpleMode.Margin = new Padding(0, 2, 6, 0);
            _toggleLog.Margin = new Padding(0, 2, 6, 0);
            _removerTudo.Margin = new Padding(0, 2, 6, 0);
            rodapeEsq.Controls.AddRange(new Control[] { _simpleMode, _toggleLog, _removerTudo, _progresso, _statusRodape });

            var rodapeDir = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, Margin = Padding.Empty };
            _jogar.Padding = new Padding(16, 5, 16, 5);
            _aplicar.Padding = new Padding(14, 5, 14, 5);
            _jogar.Margin = new Padding(8, 1, 0, 0);
            _aplicar.Margin = new Padding(0, 1, 0, 0);
            rodapeDir.Controls.AddRange(new Control[] { _jogar, _aplicar });

            gridRodape.Controls.Add(rodapeEsq, 0, 0);
            gridRodape.Controls.Add(rodapeDir, 1, 0);
            rodape.Controls.Add(gridRodape);

            // Ordem de Dock no Form: Fill primeiro, depois Bottoms (de cima pra baixo), depois Tops (de baixo pra cima)
            Controls.Add(centro);
            Controls.Add(_painelLog);
            Controls.Add(rodape);
            Controls.Add(_bannerJogo);
            Controls.Add(_bannerUpdates);
            Controls.Add(_bannerInstalador);
            Controls.Add(cabecalho);

            AcceptButton = _aplicar;
        }

        static void ConfigurarBanner(Panel banner, Color corBorda, Label texto, params Button[] botoes)
        {
            banner.Paint += (s, e) => Tema.PintarBorda(s, e, corBorda, baseBorda: true);
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var dir = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.RightToLeft, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
            foreach (var b in botoes)
            {
                b.Font = Tema.FontePequena;
                b.Padding = new Padding(10, 3, 10, 3);
                b.Margin = new Padding(6, 7, 0, 0);
                dir.Controls.Add(b);
            }
            grid.Controls.Add(texto, 0, 0);
            grid.Controls.Add(dir, 1, 0);
            banner.Controls.Add(grid);
        }

        void ConfigurarOwnerDrawLista()
        {
            _lista.DrawColumnHeader += (s, e) =>
            {
                using (var bg = new SolidBrush(Tema.SuperficieAlt)) e.Graphics.FillRectangle(bg, e.Bounds);
                using (var pen = new Pen(Tema.Borda)) e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                var rect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 12), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, Tema.FontePequena, rect, Tema.TextoSecundario, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            };
            _lista.DrawItem += (s, e) =>
            {
                Color fundo = e.Item.Selected ? Tema.Selecao : (e.ItemIndex % 2 == 0 ? Tema.Superficie : Tema.SuperficieAlt);
                using (var bg = new SolidBrush(fundo)) e.Graphics.FillRectangle(bg, e.Bounds);
            };
            _lista.DrawSubItem += (s, e) =>
            {
                Color fundo = e.Item.Selected ? Tema.Selecao : (e.ItemIndex % 2 == 0 ? Tema.Superficie : Tema.SuperficieAlt);
                using (var bg = new SolidBrush(fundo)) e.Graphics.FillRectangle(bg, e.Bounds);

                var estado = e.Item.Tag as EstadoMod;
                Color cor = Tema.Texto;
                if (e.ColumnIndex == 1) cor = Tema.TextoSecundario;
                else if (e.ColumnIndex == 2) cor = Tema.TextoSecundario;
                else if (e.ColumnIndex == 3) cor = estado?.Remoto?.PreLancamento == true ? Tema.InfoTexto : Tema.Texto;
                else if (e.ColumnIndex == 4 && estado != null) cor = CorDaSituacao(estado.Situacao);

                var rect = e.Bounds;
                if (e.ColumnIndex == 0)
                {
                    int boxSize = 14;
                    int bx = rect.X + 8;
                    int by = rect.Y + (rect.Height - boxSize) / 2;
                    var boxRect = new Rectangle(bx, by, boxSize, boxSize);
                    bool marcado = e.Item.Checked;
                    using (var bBg = new SolidBrush(marcado ? Tema.Primario : Tema.Campo)) e.Graphics.FillRectangle(bBg, boxRect);
                    using (var pen = new Pen(marcado ? Tema.PrimarioHover : Tema.Borda)) e.Graphics.DrawRectangle(pen, boxRect);
                    if (marcado)
                    {
                        using (var pen = new Pen(Color.White, 1.8f))
                        {
                            e.Graphics.DrawLine(pen, bx + 3, by + 7, bx + 6, by + 10);
                            e.Graphics.DrawLine(pen, bx + 6, by + 10, bx + 11, by + 4);
                        }
                    }
                    rect = new Rectangle(bx + boxSize + 8, rect.Y, Math.Max(0, rect.Width - boxSize - 20), rect.Height);
                }
                else
                {
                    rect = new Rectangle(rect.X + 8, rect.Y, Math.Max(0, rect.Width - 12), rect.Height);
                }

                Font fonte = (e.ColumnIndex == 0 && estado?.Mod.Obrigatorio == true) ? Tema.FonteSubtitulo : Tema.FonteCorpo;
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, fonte, rect, cor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            };
            _lista.Resize += (s, e) => AjustarUltimaColuna();
        }

        static Color CorDaSituacao(Situacao sit)
        {
            switch (sit)
            {
                case Situacao.Atualizado: return Tema.SucessoTexto;
                case Situacao.Atualizacao:
                case Situacao.Diferente:
                case Situacao.LocalNovo: return Tema.AvisoTexto;
                case Situacao.LocalAtualizado: return Tema.InfoTexto;
                case Situacao.Erro: return Tema.ErroTexto;
                default: return Tema.TextoSecundario;
            }
        }

        void AjustarUltimaColuna()
        {
            if (_lista.Columns.Count < 5) return;
            int fixas = _lista.Columns[0].Width + _lista.Columns[1].Width + _lista.Columns[2].Width + _lista.Columns[3].Width;
            int restante = _lista.ClientSize.Width - fixas;
            if (restante > 180) _lista.Columns[4].Width = restante;
        }

        void ConfigurarEventos()
        {
            _beta.Checked = Config.Ler("beta") == "1";
            _dev.Checked = Local.Ativo;
            _editarPastasDev.Visible = _dev.Checked;

            _dev.CheckedChanged += (s, e) => AoTrocarDev();
            _editarPastasDev.LinkClicked += (s, e) => { if (EditarPastasDev()) Verificar(false); };
            _escolher.Click += (s, e) => EscolherPasta();
            _btnEscolherBanner.Click += (s, e) => EscolherPasta();
            _verificar.Click += (s, e) => Verificar(true);
            _aplicar.Click += (s, e) => Aplicar();
            _btnAtualizarTudo.Click += (s, e) => Aplicar();
            _jogar.Click += (s, e) => Jogar();
            _removerTudo.Click += (s, e) => RemoverTudo();
            _abrirMods.Click += (s, e) => { if (_jogo != null) AbrirPasta(Path.Combine(_jogo, "Mods")); };
            _beta.CheckedChanged += (s, e) => { Config.Gravar("beta", _beta.Checked ? "1" : "0"); Verificar(false); };

            _btnAtualizarInstalador.Click += (s, e) => AtualizarInstalador();
            _chipUpdateDispensado.LinkClicked += (s, e) => AtualizarInstalador();
            _btnDispensarInstalador.Click += (s, e) =>
            {
                _avisoInstaladorDispensado = true;
                AtualizarBanners();
            };

            _simpleMode.Click += (s, e) => SimpleModeRequested?.Invoke();
            _toggleLog.Click += (s, e) => AlternarLog(!_logAberto);

            _busca.GotFocus += (s, e) =>
            {
                if (_busca.Text == PlaceholderBusca) { _busca.Text = ""; _busca.ForeColor = Tema.Texto; }
            };
            _busca.LostFocus += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(_busca.Text)) { _busca.Text = PlaceholderBusca; _busca.ForeColor = Tema.TextoDesabilitado; }
            };
            _busca.TextChanged += (s, e) => { if (_busca.Focused || _busca.Text != PlaceholderBusca) RepopularListaVisual(); };

            _fTodos.Click += (s, e) => DefinirFiltro(FiltroLista.Todos);
            _fInstalados.Click += (s, e) => DefinirFiltro(FiltroLista.Instalados);
            _fAtualizacoes.Click += (s, e) => DefinirFiltro(FiltroLista.Atualizacoes);
            _fComunidade.Click += (s, e) => DefinirFiltro(FiltroLista.Comunidade);

            _lista.ItemCheck += AoMarcar;
            _lista.ItemChecked += AoMarcado;
            _lista.SelectedIndexChanged += (s, e) => MostrarDetalhe();
            _detalheLink.LinkClicked += (s, e) => AbrirUrl(_detalheLink.Tag as string);

            Shown += (s, e) => { ActiveControl = _lista; AjustarUltimaColuna(); Verificar(true); };
        }

        void AlternarLog(bool abrir)
        {
            _logAberto = abrir;
            _painelLog.Visible = abrir;
            _toggleLog.Text = abrir ? "▾ Log" : "▸ Log";
        }

        void DefinirFiltro(FiltroLista f)
        {
            _filtro = f;
            AtualizarEstiloFiltros();
            RepopularListaVisual();
        }

        void AtualizarEstiloFiltros()
        {
            var mapa = new[]
            {
                (_fTodos, FiltroLista.Todos),
                (_fInstalados, FiltroLista.Instalados),
                (_fAtualizacoes, FiltroLista.Atualizacoes),
                (_fComunidade, FiltroLista.Comunidade),
            };
            foreach (var (btn, tipo) in mapa)
            {
                bool ativo = _filtro == tipo;
                btn.BackColor = ativo ? Tema.Primario : Tema.BotaoSecundario;
                btn.FlatAppearance.BorderColor = ativo ? Tema.Primario : Tema.Borda;
                btn.FlatAppearance.MouseOverBackColor = ativo ? Tema.PrimarioHover : Tema.BotaoSecundarioHover;
                btn.ForeColor = ativo ? Color.White : Tema.Texto;
            }
        }

        // ---------------------------------------------------------------- consulta

        void Verificar(bool releerCatalogo)
        {
            if (_ocupado) return;
            _aceitarPre = _beta.Checked;
            _pastasDev = _dev.Checked ? Local.Pastas : null;
            Rodar("Verificando catálogo e atualizações...", () =>
            {
                if (releerCatalogo || _cat == null)
                {
                    _cat = Catalogo.Carregar(Log);
                    Log("Catálogo: " + _cat.Fonte + " (" + _cat.Mods.Count + " mods).");
                }
                Rede.EsquecerReleases();
                if (_jogo == null) _jogo = Jogo.Procurar(_cat, _args);
                Avaliar();
                try
                {
                    var l = _cat.Instalador != null ? Rede.UltimoLancamento(_cat.Instalador, _aceitarPre) : null;
                    var vl = Versoes.Ler(l?.Versao);
                    _novoInstalador = vl != null && vl > Versoes.Ler(Programa.Versao) ? l : null;
                }
                catch { _novoInstalador = null; }
            });
        }

        void Avaliar()
        {
            _estados = new List<EstadoMod>();
            _versaoJogo = _versaoMelon = null;
            _reg = null;
            if (!Jogo.Valida(_jogo, _cat)) return;
            Config.Gravar("jogo", _jogo);
            _versaoJogo = Jogo.Versao(_jogo, _cat, out _);
            _versaoMelon = Jogo.VersaoMelon(_jogo);
            _reg = Registro.Abrir(_jogo);
            _reg.AvisarIgnorados(Log);
            var builds = _pastasDev != null ? Local.Builds(_pastasDev) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in _cat.Mods)
            {
                string nome = Path.GetFileNameWithoutExtension(m.Origem.Arquivo);
                builds.TryGetValue(nome, out var local);
                builds.Remove(nome);
                _estados.Add(Instalacao.Avaliar(m, _jogo, _reg, _aceitarPre, local));
            }
            foreach (var b in builds.OrderBy(b => b.Key))
                _estados.Add(Instalacao.Avaliar(Local.ForaDoCatalogo(b.Key, b.Value), _jogo, _reg, _aceitarPre, b.Value));
        }

        void AoTrocarDev()
        {
            if (_dev.Checked && Local.Pastas.Count == 0 && !EditarPastasDev())
            {
                _dev.Checked = false;
                return;
            }
            Local.Ativo = _dev.Checked;
            _editarPastasDev.Visible = _dev.Checked;
            Verificar(false);
        }

        bool EditarPastasDev()
        {
            var novas = Local.EditarPastas(this, Local.Pastas);
            if (novas == null) return false;
            Local.Pastas = novas;
            return novas.Count > 0;
        }

        void Preencher()
        {
            bool valido = _cat != null && Jogo.Valida(_jogo, _cat);
            _pasta.Text = _jogo ?? "";

            // Chips do cabeçalho
            if (!valido)
            {
                DefinirChip(_chipJogo, "● Jogo não encontrado", Tema.BannerErroFundo, Tema.ErroTexto);
                DefinirChip(_chipMelon, "● MelonLoader —", Tema.Campo, Tema.TextoSecundario);
            }
            else
            {
                if (_versaoJogo != null)
                    DefinirChip(_chipJogo, "● Jogo v" + _versaoJogo, Color.FromArgb(20, 44, 30), Tema.SucessoTexto);
                else
                    DefinirChip(_chipJogo, "● Versão desconhecida", Tema.BannerAvisoFundo, Tema.AvisoTexto);

                if (_versaoMelon == null)
                    DefinirChip(_chipMelon, "● MelonLoader ausente", Tema.BannerAvisoFundo, Tema.AvisoTexto);
                else if (_versaoMelon == _cat.MelonVersao)
                    DefinirChip(_chipMelon, "● MelonLoader " + _versaoMelon, Color.FromArgb(20, 44, 30), Tema.SucessoTexto);
                else
                    DefinirChip(_chipMelon, "● MelonLoader " + _versaoMelon + " → " + _cat.MelonVersao, Tema.BannerAvisoFundo, Tema.AvisoTexto);
            }

            // Sincroniza conjunto de marcados (primeira carga ou após avaliação)
            _marcados.Clear();
            bool primeiraVez = _reg == null || _reg.Mods.Count == 0;
            foreach (var e in _estados)
                if (e.Mod.Obrigatorio || e.Presente || (primeiraVez && e.Mod.Padrao))
                    _marcados.Add(e.Mod.Id);
            NormalizarConjunto();

            AtualizarContadoresFiltros();
            RepopularListaVisual();
            AtualizarBanners();
            AtualizarBotaoAplicar();
            MostrarDetalhe();
            Habilitar();
        }

        static void DefinirChip(Label chip, string texto, Color fundo, Color cor)
        {
            chip.Text = texto;
            chip.BackColor = fundo;
            chip.ForeColor = cor;
        }

        void AtualizarContadoresFiltros()
        {
            int total = _estados.Count;
            int inst = _estados.Count(e => e.Presente);
            int upds = _estados.Count(TemAtualizacao);
            int com = _estados.Count(e => e.Mod.Community);

            _fTodos.Text = total > 0 ? $"Todos ({total})" : "Todos";
            _fInstalados.Text = inst > 0 ? $"Instalados ({inst})" : "Instalados";
            _fAtualizacoes.Text = upds > 0 ? $"Atualizações ({upds})" : "Atualizações";
            _fComunidade.Text = com > 0 ? $"Comunidade ({com})" : "Comunidade";
            AtualizarEstiloFiltros();
        }

        static bool TemAtualizacao(EstadoMod e)
            => e.Situacao == Situacao.Atualizacao || e.Situacao == Situacao.LocalNovo;

        void AtualizarBanners()
        {
            bool valido = _cat != null && Jogo.Valida(_jogo, _cat);

            // Banner 1: atualização do próprio launcher
            if (_novoInstalador != null && !_avisoInstaladorDispensado)
            {
                _lblBannerInstalador.Text = $"Nova versão do PBSLoader disponível: v{Programa.Versao} → v{_novoInstalador.Versao}";
                _bannerInstalador.Visible = true;
                _chipUpdateDispensado.Visible = false;
            }
            else
            {
                _bannerInstalador.Visible = false;
                if (_novoInstalador != null)
                {
                    _chipUpdateDispensado.Text = $"↑ Atualizar para v{_novoInstalador.Versao}";
                    _chipUpdateDispensado.Visible = true;
                }
                else _chipUpdateDispensado.Visible = false;
            }

            // Banner 2: atualizações de mods marcados / MelonLoader
            if (valido && _cat != null)
            {
                var pendentesUpdate = new List<string>();
                if (_versaoMelon != null && _versaoMelon != _cat.MelonVersao)
                    pendentesUpdate.Add("MelonLoader " + _cat.MelonVersao);
                foreach (var e in _estados.Where(x => _marcados.Contains(x.Mod.Id) && (x.Situacao == Situacao.Atualizacao || x.Situacao == Situacao.LocalNovo)))
                    pendentesUpdate.Add(e.Mod.Nome);

                if (pendentesUpdate.Count > 0)
                {
                    string nomes = string.Join(", ", pendentesUpdate.Take(3)) + (pendentesUpdate.Count > 3 ? $" +{pendentesUpdate.Count - 3}" : "");
                    _lblBannerUpdates.Text = pendentesUpdate.Count == 1
                        ? $"1 atualização disponível: {nomes}"
                        : $"{pendentesUpdate.Count} atualizações disponíveis: {nomes}";
                    _bannerUpdates.Visible = true;
                }
                else _bannerUpdates.Visible = false;
            }
            else _bannerUpdates.Visible = false;

            // Banner 3: jogo não encontrado ou versão desconhecida
            if (!valido)
            {
                _lblBannerJogo.Text = "Jogo não encontrado automaticamente. Selecione a pasta onde está o " + (_cat?.Executavel ?? "Proton Bus Simulator.exe") + ".";
                _bannerJogo.BackColor = Tema.BannerErroFundo;
                _lblBannerJogo.ForeColor = Tema.ErroTexto;
                _btnEscolherBanner.Visible = true;
                _bannerJogo.Visible = true;
            }
            else if (_versaoJogo == null)
            {
                _lblBannerJogo.Text = "Versão do jogo desconhecida pelo catálogo: os mods foram testados em outra build e podem não funcionar.";
                _bannerJogo.BackColor = Tema.BannerAvisoFundo;
                _lblBannerJogo.ForeColor = Tema.AvisoTexto;
                _btnEscolherBanner.Visible = false;
                _bannerJogo.Visible = true;
            }
            else _bannerJogo.Visible = false;
        }

        void RepopularListaVisual()
        {
            string selecionadoId = _lista.SelectedItems.Count > 0 ? ((EstadoMod)_lista.SelectedItems[0].Tag).Mod.Id : null;
            string termo = _busca.Text == PlaceholderBusca ? "" : _busca.Text.Trim();

            _marcando = true;
            _lista.BeginUpdate();
            _lista.Items.Clear();
            foreach (var e in _estados)
            {
                if (_filtro == FiltroLista.Instalados && !e.Presente) continue;
                if (_filtro == FiltroLista.Atualizacoes && !TemAtualizacao(e)) continue;
                if (_filtro == FiltroLista.Comunidade && !e.Mod.Community) continue;
                if (termo.Length > 0 &&
                    e.Mod.Nome.IndexOf(termo, StringComparison.OrdinalIgnoreCase) < 0 &&
                    e.Mod.Autor.IndexOf(termo, StringComparison.OrdinalIgnoreCase) < 0 &&
                    e.Mod.Descricao.IndexOf(termo, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                var it = new ListViewItem(e.Mod.Nome + (e.Mod.Obrigatorio ? " (obrigatório)" : "")) { Tag = e };
                it.SubItems.Add(e.Mod.Estado);
                it.SubItems.Add(e.Instalado?.Versao ?? (e.Presente ? "?" : "—"));
                it.SubItems.Add(e.Local != null ? "local" : e.Remoto != null ? e.Remoto.Versao + (e.Remoto.PreLancamento ? " (teste)" : "") : "—");
                it.SubItems.Add(TextoSituacao(e));
                it.Checked = _marcados.Contains(e.Mod.Id);
                if (selecionadoId != null && string.Equals(e.Mod.Id, selecionadoId, StringComparison.OrdinalIgnoreCase))
                    it.Selected = true;
                _lista.Items.Add(it);
            }
            _lista.EndUpdate();
            _marcando = false;
            AjustarUltimaColuna();
        }

        void AtualizarBotaoAplicar()
        {
            int mudancas = ContarAcoesPendentes(out bool temInstalacaoOuUpdate);
            if (mudancas == 0)
            {
                _aplicar.Text = "Tudo atualizado";
                _aplicar.BackColor = Tema.BotaoSecundario;
                _aplicar.FlatAppearance.BorderColor = Tema.Borda;
                _aplicar.FlatAppearance.MouseOverBackColor = Tema.BotaoSecundarioHover;
                _aplicar.ForeColor = Tema.TextoSecundario;
            }
            else
            {
                _aplicar.Text = temInstalacaoOuUpdate ? $"Aplicar ({mudancas})" : $"Remover ({mudancas})";
                _aplicar.BackColor = Tema.Primario;
                _aplicar.FlatAppearance.BorderColor = Tema.Primario;
                _aplicar.FlatAppearance.MouseOverBackColor = Tema.PrimarioHover;
                _aplicar.ForeColor = Color.White;
            }
        }

        int ContarAcoesPendentes(out bool temInstalacaoOuUpdate)
        {
            temInstalacaoOuUpdate = false;
            if (_cat == null || !Jogo.Valida(_jogo, _cat)) return 0;
            int total = 0;
            if (_versaoMelon != _cat.MelonVersao) { total++; temInstalacaoOuUpdate = true; }
            foreach (var e in _estados)
            {
                bool quer = _marcados.Contains(e.Mod.Id);
                if (quer && e.PrecisaInstalar) { total++; temInstalacaoOuUpdate = true; }
                else if (!quer && e.Presente) total++;
            }
            return total;
        }

        string TextoSituacao(EstadoMod e)
        {
            string s;
            switch (e.Situacao)
            {
                case Situacao.NaoInstalado: s = e.Local != null ? "Não instalado (build local)" : "Não instalado"; break;
                case Situacao.Atualizado: s = "Atualizado"; break;
                case Situacao.Atualizacao: s = "Atualização: " + e.Instalado.Versao + " → " + e.Remoto.Versao; break;
                case Situacao.Diferente: s = e.Remoto != null ? "Diferente do release (Aplicar restaura)" : "Instalado (sem release)"; break;
                case Situacao.SemLancamento: s = "Sem release publicado"; break;
                case Situacao.LocalAtualizado: s = "Build local atualizado"; break;
                case Situacao.LocalNovo: s = "Build local mais novo (Aplicar copia)"; break;
                default: s = "Erro ao consultar"; break;
            }
            if (_versaoJogo != null && e.Mod.VersoesDoJogo.Count > 0 && !e.Mod.VersoesDoJogo.Contains(_versaoJogo))
                s += " · não testado na v" + _versaoJogo;
            return s;
        }

        void MostrarDetalhe()
        {
            if (_lista.SelectedItems.Count == 0)
            {
                _detalheTitulo.Text = "Selecione um mod para ver detalhes";
                _detalheLink.Visible = false;
                _detalheTexto.Text = _estados.Count > 0
                    ? "Marque os mods desejados na lista acima e clique em \"Aplicar\". Desmarcar um mod instalado remove os arquivos dele."
                    : "";
                return;
            }
            var e = (EstadoMod)_lista.SelectedItems[0].Tag;
            _detalheTitulo.Text = e.Mod.Nome + (e.Mod.Autor.Length > 0 ? "  ·  por " + e.Mod.Autor : "");
            string texto = e.Mod.Descricao;
            if (e.Mod.Dependencias.Count > 0) texto += "  Requer: " + string.Join(", ", e.Mod.Dependencias) + ".";
            if (e.Mod.Community) texto += e.Mod.Trusted ? "  [Comunidade · autor confiável]" : "  [Comunidade · sem revisão]";
            if (e.Detalhe.Length > 0) texto += "  (" + e.Detalhe + ")";
            _detalheTexto.Text = texto;
            _detalheLink.Tag = e.Mod.Pagina;
            _detalheLink.Visible = e.Mod.Pagina != null;
        }

        // ---------------------------------------------------------------- marcação com dependências

        void AoMarcar(object s, ItemCheckEventArgs a)
        {
            if (_marcando) return;
            var e = (EstadoMod)_lista.Items[a.Index].Tag;
            if (e.Mod.Obrigatorio && a.NewValue == CheckState.Unchecked) a.NewValue = CheckState.Checked;
        }

        void AoMarcado(object s, ItemCheckedEventArgs a)
        {
            if (_marcando) return;
            var e = (EstadoMod)a.Item.Tag;
            _marcando = true;
            try
            {
                if (a.Item.Checked)
                {
                    _marcados.Add(e.Mod.Id);
                }
                else
                {
                    if (_estados.Any(x => x.Mod.Obrigatorio && Depende(x.Mod, e.Mod.Id)))
                        _marcados.Add(e.Mod.Id);
                    else
                    {
                        _marcados.Remove(e.Mod.Id);
                        foreach (var x in _estados)
                            if (_marcados.Contains(x.Mod.Id) && Depende(x.Mod, e.Mod.Id))
                                _marcados.Remove(x.Mod.Id);
                    }
                }
                NormalizarConjunto();
                foreach (ListViewItem it in _lista.Items)
                    it.Checked = _marcados.Contains(((EstadoMod)it.Tag).Mod.Id);
            }
            finally { _marcando = false; }
            AtualizarBanners();
            AtualizarBotaoAplicar();
        }

        void NormalizarConjunto()
        {
            var querer = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in _estados)
                if (_marcados.Contains(e.Mod.Id) || e.Mod.Obrigatorio)
                    Incluir(e.Mod, querer);
            foreach (var id in querer) _marcados.Add(id);
        }

        void Incluir(ModDoCatalogo m, HashSet<string> querer)
        {
            if (!querer.Add(m.Id)) return;
            foreach (var dep in m.Dependencias)
                if (_cat.Mod(dep) is ModDoCatalogo d) Incluir(d, querer);
        }

        bool Depende(ModDoCatalogo m, string id) => DependeDe(m, id, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        bool DependeDe(ModDoCatalogo m, string id, HashSet<string> vistos)
        {
            if (!vistos.Add(m.Id)) return false;
            foreach (var dep in m.Dependencias)
            {
                if (string.Equals(dep, id, StringComparison.OrdinalIgnoreCase)) return true;
                var d = _cat.Mod(dep);
                if (d != null && DependeDe(d, id, vistos)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- ações

        void Aplicar()
        {
            if (!Pronto()) return;
            Instalacao.GravarConfiaveis(_cat, _jogo, Log);
            NormalizarConjunto();

            var instalar = new List<EstadoMod>();
            var remover = new List<EstadoMod>();
            var semRelease = new List<string>();
            foreach (var e in _estados)
            {
                bool quer = _marcados.Contains(e.Mod.Id);
                if (quer && e.PrecisaInstalar) instalar.Add(e);
                else if (quer && e.Remoto == null && e.Local == null && !e.Presente) semRelease.Add(e.Mod.Nome);
                else if (!quer && e.Presente) remover.Add(e);
            }
            bool melon = _versaoMelon != _cat.MelonVersao;

            if (!melon && instalar.Count == 0 && remover.Count == 0)
            {
                MessageBox.Show(this, semRelease.Count > 0
                        ? "Nada para fazer. Sem release publicado ainda: " + string.Join(", ", semRelease) + "."
                        : "Está tudo atualizado conforme a lista.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var resumo = new List<string>();
            if (melon) resumo.Add(_versaoMelon == null ? "Instalar o MelonLoader " + _cat.MelonVersao
                : "Trocar o MelonLoader " + _versaoMelon + " pelo " + _cat.MelonVersao + " (a pasta MelonLoader é recriada)");
            resumo.AddRange(instalar.Select(e => (e.Situacao == Situacao.NaoInstalado ? "Instalar " : "Atualizar ") + e.Mod.Nome + " " + (e.Local != null ? "(build local)" : e.Remoto.Versao)));
            resumo.AddRange(remover.Select(e => "Remover " + e.Mod.Nome));
            if (semRelease.Count > 0) resumo.Add("(sem release, ficam de fora: " + string.Join(", ", semRelease) + ")");
            string warning = Instalacao.UnreviewedWarning(instalar);
            if (warning != null) resumo.Add("\n" + warning);
            var icon = warning != null ? MessageBoxIcon.Warning : MessageBoxIcon.Question;
            if (MessageBox.Show(this, string.Join("\n", resumo), "Confirmar alterações", MessageBoxButtons.OKCancel, icon) != DialogResult.OK)
                return;

            Rodar("Aplicando alterações...", () =>
            {
                try
                {
                    if (melon) Instalacao.InstalarMelon(_cat, _jogo, Log);
                    foreach (var e in instalar) Instalacao.Instalar(e, _jogo, _reg, Log);
                    foreach (var e in remover) Instalacao.Remover(e, _jogo, _reg, Log);
                    _reg.Salvar();
                    Log("Pronto. Todas as alterações foram aplicadas.");
                }
                finally { Avaliar(); }
            });
        }

        void RemoverTudo()
        {
            if (!Pronto()) return;
            var presentes = _estados.Where(e => e.Presente).ToList();
            string msg = "Remover " + (presentes.Count > 0 ? string.Join(", ", presentes.Select(e => e.Mod.Nome)) + " e " : "") +
                "o MelonLoader?\n\nAs configurações (pasta UserData) e mods que não vieram do catálogo ficam.";
            if (MessageBox.Show(this, msg, "Desinstalar tudo", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            Rodar("Desinstalando...", () =>
            {
                try
                {
                    foreach (var e in presentes) Instalacao.Remover(e, _jogo, _reg, Log);
                    Instalacao.RemoverMelon(_jogo, Log);
                    Log("Desinstalação concluída.");
                }
                finally { Avaliar(); }
            });
        }

        void AtualizarInstalador()
        {
            if (_novoInstalador == null || _ocupado) return;
            var novo = _novoInstalador;
            Rodar("Baixando o PBSLoader " + novo.Versao + "...", () =>
            {
                string baixado = AutoAtualizacao.Baixar(novo);
                BeginInvoke((Action)(() =>
                {
                    try { AutoAtualizacao.Trocar(baixado, _jogo ?? ""); }
                    catch (Exception ex) { Log("Erro ao trocar o instalador: " + ex.Message); AlternarLog(true); }
                }));
            });
        }

        bool Pronto()
        {
            if (_ocupado || _cat == null) return false;
            if (!Jogo.Valida(_jogo, _cat))
            {
                MessageBox.Show(this, "Escolha a pasta do jogo primeiro.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            if (Jogo.Aberto(_cat, _jogo))
            {
                MessageBox.Show(this, "Feche o jogo antes. Com ele aberto, as DLLs dos mods estão em uso e não podem ser trocadas.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            return true;
        }

        void EscolherPasta()
        {
            if (_ocupado) return;
            using (var d = new OpenFileDialog
            {
                Title = "Onde está o jogo?",
                Filter = (_cat?.Executavel ?? "Proton Bus Simulator.exe") + "|" + (_cat?.Executavel ?? "Proton Bus Simulator.exe") + "|Programas (*.exe)|*.exe",
                InitialDirectory = Directory.Exists(_jogo ?? "") ? _jogo : "",
            })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string pasta = Path.GetDirectoryName(d.FileName);
                if (!File.Exists(Path.Combine(pasta, "GameAssembly.dll")))
                {
                    MessageBox.Show(this, "Essa pasta não parece ser a do jogo: falta o GameAssembly.dll ao lado do executável.", Text,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                _jogo = pasta;
                Verificar(false);
            }
        }

        void Jogar()
        {
            if (_cat == null || !Jogo.Valida(_jogo, _cat)) return;
            Process.Start(new ProcessStartInfo(Path.Combine(_jogo, _cat.Executavel)) { WorkingDirectory = _jogo, UseShellExecute = true });
        }

        // ---------------------------------------------------------------- infraestrutura

        void Rodar(string titulo, Action trabalho)
        {
            _ocupado = true;
            _progresso.Visible = true;
            Habilitar();
            UseWaitCursor = true;
            Log(titulo);
            bool erro = false;
            Task.Run(() =>
            {
                try { trabalho(); }
                catch (UnauthorizedAccessException ex)
                {
                    erro = true;
                    Log("Sem permissão para escrever na pasta do jogo (" + ex.Message + "). Se ele está em \"Arquivos de Programas\", abra o instalador como administrador.");
                }
                catch (Exception ex) { erro = true; Log("Erro: " + ex.Message); }
            }).ContinueWith(_ =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((Action)(() =>
                {
                    if (IsDisposed) return;
                    _ocupado = false;
                    _progresso.Visible = false;
                    UseWaitCursor = false;
                    if (erro) AlternarLog(true);
                    Preencher();
                    EscolherModDoSite();
                    Capturar();
                }));
            });
        }

        // --captura=arquivo.png: grava a janela depois da primeira verificação e fecha (para conferir o layout).
        void Capturar()
        {
            string arg = _args.FirstOrDefault(a => a.StartsWith("--captura="));
            if (arg == null) return;
            if (_lista.Items.Count > 0) _lista.Items[_lista.Items.Count - 1].Selected = true;
            using (var b = new Bitmap(Width, Height))
            {
                DrawToBitmap(b, new Rectangle(0, 0, Width, Height));
                b.Save(arg.Substring("--captura=".Length), System.Drawing.Imaging.ImageFormat.Png);
            }
            Close();
        }

        void EscolherModDoSite()
        {
            if (_estados.Count == 0) return;
            while (_pendentes.Count > 0) TentarEscolher(_pendentes.Dequeue());
            if (_escolhidoDoSite || _modDoSite == null) return;
            _escolhidoDoSite = true;
            TentarEscolher(_modDoSite);
        }

        bool TentarEscolher(string id)
        {
            var estado = _estados.FirstOrDefault(e => string.Equals(e.Mod.Id, id, StringComparison.OrdinalIgnoreCase));
            if (estado == null)
            {
                Log("O site pediu o mod \"" + id + "\", mas ele não está no catálogo.");
                return false;
            }
            _marcados.Add(estado.Mod.Id);
            NormalizarConjunto();
            _filtro = FiltroLista.Todos;
            _busca.Text = PlaceholderBusca;
            _busca.ForeColor = Tema.TextoDesabilitado;
            RepopularListaVisual();
            foreach (ListViewItem it in _lista.Items)
            {
                if (string.Equals(((EstadoMod)it.Tag).Mod.Id, estado.Mod.Id, StringComparison.OrdinalIgnoreCase))
                {
                    it.Selected = true;
                    it.Focused = true;
                    it.EnsureVisible();
                    break;
                }
            }
            AtualizarBanners();
            AtualizarBotaoAplicar();
            Log("O site pediu o mod \"" + estado.Mod.Nome + "\": marcado para instalar — clique em \"Aplicar\".");
            return true;
        }

        /// <summary>Mensagem de outra instância (via pipe): um id para pré-selecionar, ou vazio para vir à frente.</summary>
        public void ReceberDoSite(string mensagem)
        {
            if (InvokeRequired) { BeginInvoke((Action<string>)ReceberDoSite, mensagem); return; }
            var id = (mensagem ?? "").Trim();
            if (id.Length == 0) { Activate(); WindowState = FormWindowState.Normal; return; }
            if (!Protocolo.IdValido(id)) { Log("O site pediu um id de mod inválido."); return; }
            if (_ocupado) { _pendentes.Enqueue(id); return; }
            _pendentes.Enqueue(id);
            EscolherModDoSite();
        }

        void Habilitar()
        {
            bool valido = _cat != null && Jogo.Valida(_jogo, _cat);
            foreach (var c in new Control[] { _aplicar, _abrirMods, _jogar, _removerTudo, _lista, _btnAtualizarTudo }) c.Enabled = !_ocupado && valido;
            foreach (var c in new Control[] { _simpleMode, _escolher, _btnEscolherBanner, _verificar, _beta, _dev, _editarPastasDev, _btnAtualizarInstalador, _btnDispensarInstalador }) c.Enabled = !_ocupado;
        }

        void Log(string linha)
        {
            if (InvokeRequired) { BeginInvoke((Action<string>)Log, linha); return; }
            _log.AppendText((_log.TextLength > 0 ? Environment.NewLine : "") + linha);
            _statusRodape.Text = linha.Length > 72 ? linha.Substring(0, 69) + "..." : linha;
        }

        static void AbrirPasta(string pasta)
        {
            Directory.CreateDirectory(pasta);
            Process.Start(new ProcessStartInfo(pasta) { UseShellExecute = true });
        }

        static void AbrirUrl(string url)
        {
            if (url != null && url.StartsWith("https://")) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
    }
}
