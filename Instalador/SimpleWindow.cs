using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using PBSLoaderCommonInterface.Localization;

namespace PbsuLoader
{
    /// <summary>Tela inicial do launcher: um botão que instala, prepara ou abre o jogo, conforme o que falta.</summary>
    sealed class SimpleWindow : Form
    {
        // O Label recua o próprio texto alguns pixels; caixas e botões recebem o mesmo recuo para alinhar.
        const int LabelInset = 3;
        const int PageMargin = 24, FolderButtonGap = 8;

        readonly SimpleModeController _controller;
        readonly LauncherLog _log;
        readonly Label _kicker = CreateLabel(Tema.FonteRotulo, Tema.AcentoTexto, 0);
        readonly Label _title = CreateLabel(Tema.FonteTituloGrande, Tema.Texto, 6, -LabelInset);
        readonly Label _message = CreateLabel(Tema.FonteCorrida, Tema.TextoSecundario, 16);
        readonly TableLayoutPanel _folderRow = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(LabelInset, 0, 0, 8) };
        readonly TextBox _folder = new TextBox { ReadOnly = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, BackColor = Tema.Campo, ForeColor = Tema.Texto, BorderStyle = BorderStyle.FixedSingle, Font = Tema.FonteCorrida, TabStop = false };
        readonly AccentButton _changeFolder = new AccentButton { Font = Tema.FonteRotulo };
        readonly Label _folderNote = CreateLabel(Tema.FonteCorpo, Tema.TextoSecundario, 12);
        readonly FlatProgressBar _progress = new FlatProgressBar { Height = 10, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(LabelInset, 8, 0, 8) };
        readonly Label _progressText = CreateLabel(Tema.FonteCorpo, Tema.TextoSecundario, 12);
        readonly Label _error = CreateLabel(Tema.FonteCorpo, Tema.ErroTexto, 12);
        readonly AccentButton _primary = new AccentButton { Font = Tema.FonteBotaoGrande, MinimumSize = new Size(220, 46) };
        readonly FlowLayoutPanel _links = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 12, 0, 0), WrapContents = true, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        readonly LinkLabel _logLink = CreateLink();
        readonly LinkLabel _advancedLink = CreateLink();
        readonly Dictionary<UiLanguage, LinkLabel> _languageLinks = new Dictionary<UiLanguage, LinkLabel>();

        LauncherText _text = new LauncherText(LauncherText.SavedLanguage());
        SimpleAction _primaryAction;
        readonly Stopwatch _sincePrimaryChanged = Stopwatch.StartNew();
        bool _closeWhenIdle;

        /// <summary>Aberto pelo atalho do jogo: atualiza e já abre o jogo, sem esperar clique.</summary>
        public bool PlayWhenReady;
        /// <summary>O jogador pediu a janela com a lista de mods.</summary>
        public event Action AdvancedModeRequested;
        public event Action BecameIdle;
        /// <summary>Pasta do jogo já instalado que está na tela, ou null.</summary>
        public string GameFolder => _controller.State.Step == SimpleStep.Ready || _controller.State.Step == SimpleStep.NeedsPreparation ? _controller.State.Folder : null;
        /// <summary>Nenhum trabalho em andamento: a janela pode ser trocada.</summary>
        public bool IsIdle => !_controller.State.IsBusy;

        /// <summary>O segundo clique de um duplo clique em "Instalar" não pode acertar o "Pausar" que toma o lugar dele.</summary>
        internal TimeSpan DoubleClickGuard = TimeSpan.FromMilliseconds(SystemInformation.DoubleClickTime);

        internal Button PrimaryButton => _primary;
        internal LinkLabel AdvancedLink => _advancedLink;
        internal IEnumerable<LinkLabel> ActionLinks => _links.Controls.OfType<LinkLabel>();

        // Os diálogos do Windows travam um teste; ele troca estes por respostas prontas.
        internal Func<string> PickInstallFolder, PickGameExecutable, PickZip;
        /// <summary>Mostra a lista e devolve se o jogador salvou.</summary>
        internal Func<ModSelection, bool> EditMods;
        internal Action<string> OpenFile = path => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();

        public SimpleWindow(SimpleModeController controller, LauncherLog log)
        {
            _controller = controller;
            _log = log;
            Font = Tema.FonteCorpo;
            BackColor = Tema.FundoPagina;
            ForeColor = Tema.Texto;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(760, 520);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch (Exception e) when (e is ArgumentException || e is IOException) { } // aberto de um caminho de rede: fica o ícone padrão
            HandleCreated += (s, e) => Tema.AplicarBarraEscura(this);

            PickInstallFolder = AskInstallFolder;
            EditMods = AskMods;
            PickGameExecutable = () => AskFile("folder.pick_game", GameExecutable + "|" + GameExecutable);
            PickZip = () => AskFile("folder.pick_zip", "Zip (*.zip)|*.zip");

            BuildLayout();
            ConnectEvents();
            Render();
        }

        string GameExecutable => _controller.GameExecutable ?? "Proton Bus Simulator.exe";

        static Label CreateLabel(Font font, Color color, int bottomMargin, int leftMargin = 0) => new Label
        {
            AutoSize = true, Font = font, ForeColor = color, Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Margin = new Padding(leftMargin, 0, 0, bottomMargin), UseMnemonic = false,
        };

        static LinkLabel CreateLink() => new LinkLabel
        {
            AutoSize = true, Font = Tema.FonteCorpo, LinkColor = Tema.TextoSecundario, ActiveLinkColor = Tema.Texto,
            LinkBehavior = LinkBehavior.HoverUnderline, Margin = new Padding(0, 0, 20, 6),
        };

        void BuildLayout()
        {
            _folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _changeFolder.Margin = Padding.Empty;
            _folderRow.Controls.Add(_folder, 0, 0);
            _folderRow.Controls.Add(_changeFolder, 1, 0);

            _primary.Margin = new Padding(LabelInset, 4, 0, 0);

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, BackColor = Tema.Superficie, Padding = new Padding(28, 22, 28, 0) };
            body.Paint += PaintCardTop;
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var row in new Control[] { _kicker, _title, _message, _folderRow, _folderNote, _progress, _progressText, _error, _primary, _links, new Panel { Height = 0 } })
            {
                body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                body.Controls.Add(row);
            }
            body.RowStyles[body.RowStyles.Count - 1] = new RowStyle(SizeType.Percent, 100);
            var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(PageMargin, 16, PageMargin, 20) };
            page.Paint += PaintStripes;
            page.Controls.Add(body);
            Controls.Add(page);
            Controls.Add(BuildFooter());
            Controls.Add(BuildHeader());
            AcceptButton = _primary;
        }

        Control BuildHeader()
        {
            var header = new TableLayoutPanel { Dock = DockStyle.Top, Height = 60, ColumnCount = 2, RowCount = 1, Padding = new Padding(PageMargin + 24, 0, PageMargin - 12, 0) };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            header.Paint += PaintBrandMark;
            var brand = CreateLabel(Tema.FonteTituloGrande, Tema.Texto, 0, -LabelInset);
            brand.Text = "PBSLOADER";
            var languages = BuildLanguages();
            header.Controls.Add(brand, 0, 0);
            header.Controls.Add(languages, 1, 0);
            return header;
        }

        Control BuildLanguages()
        {
            var languages = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.None, Margin = Padding.Empty };
            foreach (var language in UiLanguageCodes.All)
            {
                var link = CreateLink();
                link.Text = UiLanguageCodes.ToTag(language).ToUpperInvariant();
                link.AccessibleName = LanguageName(language);
                link.Margin = new Padding(0, 0, 12, 0);
                link.LinkClicked += (s, e) => ChangeLanguage(language);
                _languageLinks[language] = link;
                languages.Controls.Add(link);
            }
            return languages;
        }

        Control BuildFooter()
        {
            var footer = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 38, ColumnCount = 2, RowCount = 1, BackColor = Tema.Rodape, Padding = new Padding(PageMargin, 0, PageMargin, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _advancedLink.Anchor = AnchorStyles.Left;
            _advancedLink.Margin = Padding.Empty;
            var version = new Label { Text = "v" + Programa.Versao, AutoSize = true, ForeColor = Tema.TextoSecundario, Font = Tema.FontePequena, Anchor = AnchorStyles.None };
            footer.Controls.Add(_advancedLink, 0, 0);
            footer.Controls.Add(version, 1, 0);
            return footer;
        }

        static void PaintBrandMark(object sender, PaintEventArgs e)
        {
            var header = (Control)sender;
            float unit = header.DeviceDpi / 96f;
            PointF At(float x, float y) => new PointF(x * unit, y * unit);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var accent = new SolidBrush(Tema.Primario))
                e.Graphics.FillPolygon(accent, new[] { At(PageMargin + 8, 12), At(PageMargin + 14, 12), At(PageMargin + 6, 48), At(PageMargin, 48) });
            using (var line = new Pen(Tema.Borda))
                e.Graphics.DrawLine(line, At(PageMargin, 59), new PointF(header.Width - PageMargin * unit, 59 * unit));
        }

        static void PaintStripes(object sender, PaintEventArgs e)
        {
            var page = (Control)sender;
            int spacing = 24 * page.DeviceDpi / 96;
            using (var stripe = new Pen(Tema.Superficie))
                for (int x = 0; x < page.Width + page.Height; x += spacing) e.Graphics.DrawLine(stripe, x, 0, x - page.Height, page.Height);
        }

        static void PaintCardTop(object sender, PaintEventArgs e)
        {
            var card = (Control)sender;
            using (var accent = new SolidBrush(Tema.Primario)) e.Graphics.FillRectangle(accent, 0, 0, card.Width, 3 * card.DeviceDpi / 96);
        }

        static string LanguageName(UiLanguage language)
            => language == UiLanguage.Spanish ? "Español" : language == UiLanguage.English ? "English" : "Português";

        void ConnectEvents()
        {
            _controller.Changed += OnControllerChanged;
            _controller.GameLaunched += OnLauncherLeaving;
            _controller.LauncherReplaced += OnLauncherLeaving;
            Shown += (s, e) => _controller.Start(PlayWhenReady);
            _primary.Click += (s, e) => { if (_sincePrimaryChanged.Elapsed >= DoubleClickGuard) Execute(_primaryAction); };
            _changeFolder.Click += (s, e) => WithChoice(PickInstallFolder, _controller.ChooseFolder);
            _advancedLink.LinkClicked += (s, e) => AdvancedModeRequested?.Invoke();
            _logLink.LinkClicked += (s, e) => OpenFile(_log.FilePath);
        }

        void OnControllerChanged() => OnWindowThread(() =>
        {
            Render();
            if (!IsIdle) return;
            if (_closeWhenIdle) Close();
            else BecameIdle?.Invoke();
        });

        void OnLauncherLeaving() => OnWindowThread(Close);

        void OnWindowThread(Action action)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (!InvokeRequired) { action(); return; }
            try { BeginInvoke((Action)(() => { if (!IsDisposed) action(); })); }
            catch (InvalidOperationException) { } // a janela fechou entre a checagem e a chamada
        }

        internal void Execute(SimpleAction action)
        {
            switch (action)
            {
                case SimpleAction.Retry: _controller.Start(); break;
                case SimpleAction.Install: _controller.Install(); break;
                case SimpleAction.InstallFromZip: WithChoice(PickZip, _controller.InstallFromZip); break;
                case SimpleAction.LocateGame: WithChoice(PickGameExecutable, exe => _controller.LocateGame(Path.GetDirectoryName(exe))); break;
                case SimpleAction.PrepareAndPlay: _controller.PrepareAndPlay(); break;
                case SimpleAction.Play: _controller.Play(); break;
                case SimpleAction.Cancel: _controller.Cancel(); break;
                case SimpleAction.ChooseMods: ChooseMods(); break;
                case SimpleAction.UpdateEverything: _controller.UpdateEverything(); break;
                case SimpleAction.RollBack: _controller.RollBack(); break;
                case SimpleAction.CreateShortcut: _controller.CreateShortcut(); break;
            }
        }

        void ChooseMods()
        {
            var selection = _controller.SelectMods();
            if (selection != null && EditMods(selection)) _controller.SaveMods(selection);
        }

        bool AskMods(ModSelection selection)
        {
            using (var window = new ModsWindow(selection, _text)) return window.ShowDialog(this) == DialogResult.OK;
        }

        static void WithChoice(Func<string> pick, Action<string> use)
        {
            string choice = pick();
            if (choice != null) use(choice);
        }

        string AskInstallFolder()
        {
            using (var dialog = new FolderBrowserDialog { Description = _text["folder.pick_install"], ShowNewFolderButton = true })
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
        }

        string AskFile(string titleKey, string filter)
        {
            using (var dialog = new OpenFileDialog { Title = _text[titleKey], Filter = filter })
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
        }

        void ChangeLanguage(UiLanguage language)
        {
            LauncherText.SaveLanguage(language);
            ShowIn(language);
        }

        internal void ShowIn(UiLanguage language)
        {
            _text = new LauncherText(language);
            Render();
        }

        void Render()
        {
            var screen = SimpleModeScreen.From(_controller.State, _text);
            SuspendLayout();
            Text = "PBSLoader";
            SetText(_kicker, Kicker(screen.Kicker));
            SetText(_title, screen.Title.ToUpperInvariant());
            SetText(_message, screen.Message);
            _folder.Text = screen.Folder ?? "";
            _folderRow.Visible = screen.Folder != null;
            _changeFolder.Text = _text["folder.change"];
            _changeFolder.Visible = screen.CanChangeFolder;
            _folder.Margin = new Padding(0, 0, screen.CanChangeFolder ? FolderButtonGap : 0, 0);
            SetText(_folderNote, screen.FolderNote);
            _folderNote.ForeColor = screen.FolderNoteIsProblem ? Tema.AvisoTexto : Tema.TextoSecundario;
            _progress.Visible = screen.ShowsProgress;
            _progress.Value = screen.Progress;
            _progress.AccessibleName = screen.Title;
            SetText(_progressText, screen.ProgressText);
            SetText(_error, screen.Error);
            RenderPrimary(screen.Primary);
            RenderLinks(screen);
            _advancedLink.Text = _text["link.advanced"];
            _advancedLink.Visible = !_controller.State.IsBusy;
            foreach (var link in _languageLinks) link.Value.LinkColor = link.Key == _text.Language ? Tema.Texto : Tema.TextoDesabilitado;
            ResumeLayout(true);
        }

        static string Kicker(string text) => "/ " + text.ToUpperInvariant();

        static void SetText(Label label, string text)
        {
            label.Text = text ?? "";
            label.Visible = !string.IsNullOrEmpty(text);
        }

        void RenderPrimary(ScreenButton button)
        {
            bool changed = _primaryAction != button.Action;
            _primaryAction = button.Action;
            _primary.Text = button.Text ?? "";
            _primary.Visible = button.Action != SimpleAction.None;
            _primary.Enabled = button.Enabled;
            _primary.IsAccent = button.Action != SimpleAction.Cancel;
            if (!changed) return;
            _sincePrimaryChanged.Restart();
            // Com o botão escondido, o foco cai no idioma, e Enter trocaria a língua em vez de instalar.
            ActiveControl = _primary.Visible && _primary.Enabled ? _primary : null;
        }

        void RenderLinks(SimpleModeScreen screen)
        {
            string shown = string.Join("|", ActionLinks.Select(l => l.Text));
            string wanted = string.Join("|", screen.Links.Select(l => l.Text).Concat(screen.Error != null ? new[] { _text["link.log"] } : new string[0]));
            // O progresso redesenha dez vezes por segundo; recriar os links tiraria o foco do teclado de cada um.
            if (shown == wanted) return;
            var old = ActionLinks.Where(l => l != _logLink).ToList();
            _links.Controls.Clear();
            old.ForEach(l => l.Dispose());
            foreach (var button in screen.Links)
            {
                var link = CreateLink();
                link.Text = button.Text;
                link.LinkClicked += (s, e) => Execute(button.Action);
                _links.Controls.Add(link);
            }
            _logLink.Text = _text["link.log"];
            if (screen.Error != null) _links.Controls.Add(_logLink);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            var step = _controller.State.Step;
            bool wouldLeaveHalfWritten = step == SimpleStep.Installing || step == SimpleStep.Preparing;
            if (wouldLeaveHalfWritten && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                _closeWhenIdle = true;
            }
            _controller.Cancel();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _controller.Changed -= OnControllerChanged;
                _controller.GameLaunched -= OnLauncherLeaving;
                _controller.LauncherReplaced -= OnLauncherLeaving;
                _logLink.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
