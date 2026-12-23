using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace PbsuLoader
{
    /// <summary>
    /// Fluxo da tela inicial: acha o jogo ou o instala, põe os mods obrigatórios e abre. Os comandos vêm da thread da
    /// janela; <see cref="Changed"/> e <see cref="GameLaunched"/> saem da thread do trabalho.
    /// </summary>
    sealed class SimpleModeController
    {
        readonly ILauncherServices _services;
        readonly Action<Action> _runInBackground;
        readonly Stopwatch _clock = Stopwatch.StartNew();
        Catalogo _catalog;
        readonly object _stateLock = new object();
        CancellationTokenSource _cancel = new CancellationTokenSource();
        TransferEstimate _estimate;
        SimpleStep _stepAfterFailure;
        bool _started;

        public SimpleModeState State { get; private set; } = new SimpleModeState();
        public string GameExecutable => _catalog?.Executavel;
        public event Action Changed;
        public event Action GameLaunched;

        public SimpleModeController(ILauncherServices services, Action<Action> runInBackground = null)
        {
            _services = services;
            _runInBackground = runInBackground ?? (work => Task.Run(work));
        }

        public void Start() => Run(SimpleStep.Checking, SimpleStep.ChooseFolder, () =>
        {
            _catalog = _services.LoadCatalog();
            string game = _services.FindGame(_catalog);
            if (game != null) { ShowGame(game); return; }
            string suggested = _services.SuggestFolder(_catalog);
            if (_services.IsGameFolder(_catalog, suggested)) ShowGame(suggested);
            else ShowFolderChoice(suggested);
        });

        /// <summary>Pasta apontada pelo jogador: onde instalar ou, se o jogo já estiver nela, a instalação a usar.</summary>
        public void ChooseFolder(string picked)
        {
            if (State.IsBusy || _catalog == null) return;
            if (_services.IsGameFolder(_catalog, picked)) { UseGame(picked); return; }
            try
            {
                string folder = InstallFolder.From(picked, f => _services.IsGameFolder(_catalog, f));
                if (_services.IsGameFolder(_catalog, folder)) UseGame(folder);
                else ShowFolderChoice(folder);
            }
            catch (Exception e) when (e is UnauthorizedAccessException || e is IOException)
            {
                _services.Log("Pasta recusada: " + e.Message);
                Update(s => { s.ErrorKey = "error.no_permission"; s.ErrorDetail = e.Message; });
            }
        }

        /// <summary>O jogador disse que o jogo já está instalado em <paramref name="folder"/>.</summary>
        public void LocateGame(string folder)
        {
            if (State.IsBusy || _catalog == null) return;
            if (_services.IsGameFolder(_catalog, folder)) UseGame(folder);
            else Update(s => s.ErrorKey = "error.not_game_folder");
        }

        public void Install() => InstallFrom(null);

        public void InstallFromZip(string zipPath) => InstallFrom(zipPath);

        public void PrepareAndPlay()
        {
            string folder = State.Folder;
            Run(SimpleStep.Preparing, SimpleStep.NeedsPreparation, () =>
            {
                if (IsBlockedByRunningGame(folder)) return;
                var status = Prepare(folder);
                if (_cancel.IsCancellationRequested) ShowSetup(status);
                else Launch(folder, status);
            });
        }

        /// <summary>Abre o jogo como está, mesmo com atualização pendente.</summary>
        public void Play()
        {
            string folder = State.Folder;
            Run(SimpleStep.Checking, State.Step, () => Launch(folder, State.Setup));
        }

        /// <summary>
        /// Para o download ou a extração, e o que já baixou fica para a próxima vez. Os mods terminam de ser instalados,
        /// para nenhum ficar pela metade, mas o jogo não abre depois.
        /// </summary>
        public void Cancel()
        {
            if (Update(s => s.Stopping = true, s => s.Step == SimpleStep.Installing || s.Step == SimpleStep.Preparing)) _cancel.Cancel();
        }

        void UseGame(string folder) => Run(SimpleStep.Checking, State.Step, () => ShowGame(folder));

        void InstallFrom(string playerZip)
        {
            string folder = State.Folder;
            Run(SimpleStep.Installing, SimpleStep.ChooseFolder, () =>
            {
                _estimate = null;
                _services.InstallGame(_catalog, folder, playerZip, ShowInstallProgress, _cancel.Token);
                _stepAfterFailure = SimpleStep.NeedsPreparation;
                Update(s => { s.Step = SimpleStep.Preparing; s.Done = s.Total = 0; });
                ShowSetup(Prepare(folder));
            });
        }

        SetupStatus Prepare(string folder)
        {
            var status = _services.CheckSetup(_catalog, folder);
            _services.ApplySetup(_catalog, status, (done, total) => Update(s => { s.Done = done; s.Total = total; }));
            return _services.CheckSetup(_catalog, folder);
        }

        bool IsBlockedByRunningGame(string folder)
        {
            if (!_services.IsGameRunning(_catalog, folder)) return false;
            Update(s => { s.Step = SimpleStep.NeedsPreparation; s.ErrorKey = "error.game_running"; });
            return true;
        }

        void Launch(string folder, SetupStatus status)
        {
            _services.Launch(_catalog, folder);
            Update(s => { s.Step = SimpleStep.Ready; s.Setup = status; });
            GameLaunched?.Invoke();
        }

        void ShowGame(string folder)
        {
            _stepAfterFailure = SimpleStep.NeedsPreparation;
            Update(s => { s.Folder = folder; s.Setup = null; });
            ShowSetup(_services.CheckSetup(_catalog, folder));
        }

        void ShowSetup(SetupStatus status)
        {
            Update(s => { s.Step = status.IsComplete ? SimpleStep.Ready : SimpleStep.NeedsPreparation; s.Setup = status; });
        }

        void ShowFolderChoice(string folder)
        {
            var space = _services.SpaceFor(_catalog, folder);
            Update(s => { s.Step = SimpleStep.ChooseFolder; s.Folder = folder; s.Space = space; s.Setup = null; s.ErrorKey = null; });
        }

        void ShowInstallProgress(GameInstallProgress progress)
        {
            if (_estimate == null || progress.Phase != State.Phase) _estimate = new TransferEstimate();
            _estimate.Add(_clock.Elapsed, progress.Done, progress.Total);
            Update(s =>
            {
                s.Phase = progress.Phase;
                s.Done = progress.Done;
                s.Total = progress.Total;
                s.BytesPerSecond = _estimate.BytesPerSecond;
                s.Remaining = _estimate.Remaining;
            });
        }

        void Run(SimpleStep busyStep, SimpleStep stepAfterFailure, Action work)
        {
            if (_started && State.IsBusy) return;
            _started = true;
            _stepAfterFailure = stepAfterFailure;
            _cancel = new CancellationTokenSource();
            Update(s =>
            {
                s.Step = busyStep;
                s.ErrorKey = s.ErrorDetail = null;
                s.Phase = GameInstallPhase.Downloading;
                s.Done = s.Total = 0;
                s.BytesPerSecond = null;
                s.Remaining = null;
                s.Stopping = false;
            });
            _runInBackground(() =>
            {
                try { work(); }
                catch (OperationCanceledException) { ReturnAfterFailure(null, null); }
                catch (Exception e)
                {
                    _services.Log("Erro: " + e);
                    ReturnAfterFailure(ErrorKeyOf(e), e.Message);
                }
            });
        }

        void ReturnAfterFailure(string errorKey, string detail)
        {
            var space = _stepAfterFailure == SimpleStep.ChooseFolder && State.Folder != null ? _services.SpaceFor(_catalog, State.Folder) : null;
            var setup = _stepAfterFailure == SimpleStep.NeedsPreparation ? RecheckAfterFailure() : State.Setup;
            Update(s => { s.Step = _stepAfterFailure; s.Space = space; s.Setup = setup; s.ErrorKey = errorKey; s.ErrorDetail = detail; });
        }

        // Parte dos mods pode ter entrado antes da falha: a tela mostra o que ainda falta e se já dá para jogar.
        SetupStatus RecheckAfterFailure()
        {
            try { return _services.CheckSetup(_catalog, State.Folder); }
            catch (Exception e)
            {
                _services.Log("Não consegui conferir a pasta depois do erro: " + e.Message);
                return null;
            }
        }

        internal static string ErrorKeyOf(Exception e)
        {
            switch (e)
            {
                case GameInstallException install: return "error.install." + install.Error;
                case RequiredModsUnavailableException _: return "error.mods_unavailable";
                case UnauthorizedAccessException _: return "error.no_permission";
                case WebException _: return "error.network";
                default: return "error.unexpected";
            }
        }

        // A janela e o trabalho alteram o estado ao mesmo tempo: sem a trava, um apagaria a mudança do outro.
        bool Update(Action<SimpleModeState> change, Func<SimpleModeState, bool> condition = null)
        {
            lock (_stateLock)
            {
                if (condition != null && !condition(State)) return false;
                var next = State.Copy();
                change(next);
                State = next;
            }
            Changed?.Invoke();
            return true;
        }
    }
}
