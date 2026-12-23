using System;
using System.Linq;
using System.Windows.Forms;

namespace PbsuLoader
{
    /// <summary>Uma janela por vez: a tela inicial ou o modo avançado. Fechar a que está aberta encerra o launcher.</summary>
    sealed class LauncherContext : ApplicationContext
    {
        const string AdvancedArgument = "--avancado";

        string[] _args;
        readonly LauncherLog _log;
        readonly Func<string[], ILauncherServices> _createServices;
        string _modFromSite;

        public LauncherContext(string[] args) : this(args, Local.Ativo, LauncherLog.Default(), null) { }

        internal LauncherContext(string[] args, bool developerMode, LauncherLog log, Func<string[], ILauncherServices> createServices)
        {
            _createServices = createServices ?? (current => new LauncherServices(current, log));
            _args = args;
            _log = log;
            if (StartsInAdvancedMode(args, developerMode)) ShowAdvanced(null);
            else ShowSimple();
        }

        /// <summary>Quem veio do site por um mod, usa builds locais ou pediu pela linha de comando já abre na lista de mods.</summary>
        internal static bool StartsInAdvancedMode(string[] args, bool developerMode)
            => !args.Contains(GameShortcut.PlayArgument) && (developerMode || args.Contains(AdvancedArgument) || args.Any(a => a.StartsWith("--captura=") || Protocolo.IdDoArgumento(a) != null));

        /// <summary>O pedido do atalho para um launcher que já está aberto, ou null se estes argumentos não pedem para jogar.</summary>
        internal static string PlayMessage(string[] args)
            => args.Contains(GameShortcut.PlayArgument) ? GameShortcut.PlayArgument + " " + args.FirstOrDefault(a => !a.StartsWith("--")) : null;

        void PlayFromShortcut(string folder)
        {
            bool isIdle = MainForm is SimpleWindow simple ? simple.IsIdle : ((Janela)MainForm).IsIdle;
            if (isIdle) ShowSimple(new[] { GameShortcut.PlayArgument, folder }.Where(a => a.Length > 0).ToArray());
        }

        internal void ShowSimple() => ShowSimple(null);

        void ShowSimple(string[] args)
        {
            KeepGameFolder((MainForm as Janela)?.GameFolder);
            if (args != null) _args = args;
            var window = new SimpleWindow(new SimpleModeController(_createServices(_args)), _log)
            {
                PlayWhenReady = _args.Contains(GameShortcut.PlayArgument),
            };
            // O pedido de abrir o jogo vale uma vez: quem volta do modo avançado não quer que ele abra sozinho.
            _args = _args.Where(a => a != GameShortcut.PlayArgument).ToArray();
            window.AdvancedModeRequested += () => ShowAdvanced(null);
            window.BecameIdle += () => { if (_modFromSite != null) ShowAdvanced(_modFromSite); };
            SwitchTo(window);
        }

        internal void ShowAdvanced(string modId)
        {
            _modFromSite = null;
            KeepGameFolder((MainForm as SimpleWindow)?.GameFolder);
            var window = new Janela(modId == null ? _args : _args.Concat(new[] { Protocolo.Esquema + "://mod/" + modId }).ToArray());
            window.SimpleModeRequested += ShowSimple;
            SwitchTo(window);
        }

        // A pasta e o mod da linha de comando valem só para a primeira janela; as outras seguem com o jogo que estava na tela.
        void KeepGameFolder(string folder)
        {
            if (MainForm == null) return;
            var flags = _args.Where(a => a.StartsWith("--"));
            _args = (folder == null ? flags : flags.Concat(new[] { folder })).ToArray();
        }

        void SwitchTo(Form next)
        {
            var previous = MainForm;
            MainForm = next;
            next.Show();
            previous?.Close();
        }

        /// <summary>Mensagem de outra instância, em qualquer thread: id de um mod do site ou vazio para vir à frente.</summary>
        public void Receive(string message)
        {
            var window = MainForm;
            if (window == null || !window.IsHandleCreated) return;
            try { window.BeginInvoke((Action)(() => HandleMessage(message))); }
            catch (InvalidOperationException) { } // a janela fechou: o launcher está encerrando
        }

        internal void HandleMessage(string message)
        {
            string text = message ?? "";
            if (text.StartsWith(GameShortcut.PlayArgument, StringComparison.Ordinal))
            {
                MainForm.WindowState = FormWindowState.Normal;
                MainForm.Activate();
                PlayFromShortcut(text.Substring(GameShortcut.PlayArgument.Length).Trim());
                return;
            }
            if (MainForm is Janela advanced) { advanced.ReceberDoSite(message); return; }
            string id = (message ?? "").Trim();
            MainForm.WindowState = FormWindowState.Normal;
            MainForm.Activate();
            if (id.Length == 0 || !Protocolo.IdValido(id) || !(MainForm is SimpleWindow simple)) return;
            if (simple.IsIdle) ShowAdvanced(id);
            else _modFromSite = id;
        }
    }
}
