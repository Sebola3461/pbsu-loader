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
        /// <summary>Uma versão nova do launcher já foi aberta: esta precisa sair.</summary>
        public event Action LauncherReplaced;

        public SimpleModeController(ILauncherServices services, Action<Action> runInBackground = null)
        {
            _services = services;
            _runInBackground = runInBackground ?? (work => Task.Run(work));
        }

        /// <param name="playWhenReady">Abre o jogo assim que ele estiver em dia, ou como está se não der para atualizar.</param>
        public void Start(bool playWhenReady = false) => Run(SimpleStep.Checking, SimpleStep.ChooseFolder, () =>
        {
            _catalog = _services.LoadCatalog();
            if (_services.UpdateLauncher(_catalog)) { LauncherReplaced?.Invoke(); return; }
            string game = _services.FindGame(_catalog);
            if (game != null) { ShowGame(game, playWhenReady); return; }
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
                bool isFirstTime = State.Setup != null && !State.Setup.MelonInstalled;
                var status = Prepare(folder);
                Launch(folder, isFirstTime ? AddShortcut(folder, status) : status);
            });
        }

        /// <summary>Atualiza também os mods trocados à mão e os que o jogador tinha voltado de versão.</summary>
        public void UpdateEverything() => ChangeMods(SimpleStep.Preparing, folder => Prepare(folder, includeHeld: true));

        public void RollBack() => ChangeMods(SimpleStep.Preparing, _services.RollBack);

        /// <summary>Os mods que o jogador pode ligar e desligar, ou null se a pasta não pôde ser lida.</summary>
        public ModSelection SelectMods()
        {
            if (State.IsBusy || _catalog == null) return null;
            try { return new ModSelection(_services.ListMods(_catalog, State.Folder)); }
            catch (Exception e) when (e is UnauthorizedAccessException || e is IOException || e is FormatException)
            {
                _services.Log("Não consegui ler a pasta dos mods: " + e.Message);
                Update(s => { s.ErrorKey = "error.unexpected"; s.ErrorDetail = e.Message; });
                return null;
            }
        }

        public void SaveMods(ModSelection selection)
        {
            if (selection.HasChanges) ChangeMods(SimpleStep.Checking, folder => _services.ApplyMods(folder, selection));
        }

        void ChangeMods(SimpleStep busyStep, Action<string> change)
        {
            string folder = State.Folder;
            Run(busyStep, State.Step, () =>
            {
                if (IsBlockedByRunningGame(folder)) return;
                change(folder);
                ShowSetup(_services.CheckSetup(_catalog, folder, false));
            });
        }

        public void CreateShortcut()
        {
            string folder = State.Folder;
            Run(SimpleStep.Checking, State.Step, () => ShowSetup(AddShortcut(folder, State.Setup)));
        }

        SetupStatus AddShortcut(string folder, SetupStatus status)
        {
            try
            {
                _services.CreateShortcut(_catalog, folder);
                return _services.CheckSetup(_catalog, folder, false);
            }
            catch (Exception e)
            {
                _services.Log("Não consegui criar o atalho: " + e.Message);
                Update(s => { s.ErrorKey = "error.shortcut"; s.ErrorDetail = e.Message; });
                return status;
            }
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
            Update(s => s.Stopping = true, s => s.Step == SimpleStep.Installing || s.Step == SimpleStep.Preparing);
            if (State.IsBusy) _cancel.Cancel();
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
                ShowSetup(AddShortcut(folder, Prepare(folder)));
            });
        }

        SetupStatus Prepare(string folder, bool includeHeld = false)
        {
            Apply(_services.CheckSetup(_catalog, folder, includeHeld));
            return _services.CheckSetup(_catalog, folder, false);
        }

        void Apply(SetupStatus status)
            => _services.ApplySetup(_catalog, status, (done, total) => Update(s => { s.Done = done; s.Total = total; }));

        bool IsBlockedByRunningGame(string folder)
        {
            if (!_services.IsGameRunning(_catalog, folder)) return false;
            Update(s => { s.Step = _stepAfterFailure; s.ErrorKey = "error.game_running"; });
            return true;
        }

        void Launch(string folder, SetupStatus status)
        {
            if (_cancel.IsCancellationRequested) { ShowSetup(status); return; }
            _services.Launch(_catalog, folder);
            Update(s => { s.Step = SimpleStep.Ready; s.Setup = status; });
            GameLaunched?.Invoke();
        }

        void ShowGame(string folder, bool play = false)
        {
            _stepAfterFailure = SimpleStep.NeedsPreparation;
            Update(s => { s.Folder = folder; s.Setup = null; });
            var status = _services.CheckSetup(_catalog, folder, false);
            if (_services.IsGameRunning(_catalog, folder))
            {
                if (play) Update(s => s.ErrorKey = "error.game_running");
                ShowSetup(status);
                return;
            }
            if (status.CanUpdateByItself) status = UpdateByItself(folder, status);
            if (play && status.IsPlayable) Launch(folder, status);
            else ShowSetup(status);
        }

        // O jogo já abria antes: uma atualização que falha não pode tirar isso do jogador.
        SetupStatus UpdateByItself(string folder, SetupStatus status)
        {
            Update(s => s.Step = SimpleStep.Preparing);
            try { Apply(status); }
            catch (Exception e)
            {
                _services.Log("Não consegui atualizar: " + e);
                Update(s => { s.ErrorKey = "error.update_failed"; s.ErrorDetail = e.Message; });
            }
            return _services.CheckSetup(_catalog, folder, false);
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
                _services.ForgetNetworkFailures();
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
            var setup = _stepAfterFailure == SimpleStep.ChooseFolder ? State.Setup : RecheckAfterFailure();
            var step = _stepAfterFailure == SimpleStep.Ready && setup?.IsComplete != true ? SimpleStep.NeedsPreparation : _stepAfterFailure;
            Update(s => { s.Step = step; s.Space = space; s.Setup = setup; s.ErrorKey = errorKey; s.ErrorDetail = detail; });
        }

        // Parte dos mods pode ter entrado antes da falha: a tela mostra o que ainda falta e se já dá para jogar.
        SetupStatus RecheckAfterFailure()
        {
            try { return _services.CheckSetup(_catalog, State.Folder, false); }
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
