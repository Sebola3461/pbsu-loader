using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using Xunit;

namespace PbsuLoader.Testes
{
    public sealed class SimpleModeControllerTests
    {
        const string Suggested = @"C:\Proton Bus Simulator", Game = @"D:\Jogo";
        readonly FakeLauncherServices _services = new FakeLauncherServices();
        readonly List<SimpleModeState> _history = new List<SimpleModeState>();
        int _launched;

        SimpleModeController Controller(Action<Action> run = null)
        {
            var controller = new SimpleModeController(_services, run ?? (work => work()));
            controller.Changed += () => _history.Add(controller.State);
            controller.GameLaunched += () => _launched++;
            return controller;
        }

        SimpleModeController Started()
        {
            var controller = Controller();
            controller.Start();
            _services.Calls.Clear();
            _history.Clear();
            return controller;
        }

        [Fact]
        public void SemJogo_SugereAPastaComOEspaco()
        {
            var state = Started().State;
            Assert.Equal(SimpleStep.ChooseFolder, state.Step);
            Assert.Equal(Suggested, state.Folder);
            Assert.Same(_services.Space, state.Space);
        }

        [Fact]
        public void JogoEmDia_FicaProntoSemPassarPelaInstalacao()
        {
            _services.InstalledGame = Game;
            var controller = Started();
            Assert.Equal(SimpleStep.Ready, controller.State.Step);
            controller.Play();
            Assert.Equal(new[] { "launch " + Game }, _services.Calls);
            Assert.Equal(1, _launched);
        }

        [Fact]
        public void JogoSemMelon_PedePreparacao()
        {
            _services.InstalledGame = Game;
            _services.Statuses.Enqueue(FakeLauncherServices.MissingMelon());
            Assert.Equal(SimpleStep.NeedsPreparation, Started().State.Step);
        }

        [Fact]
        public void Instalar_BaixaPreparaETerminaPronto_SemAbrirOJogo()
        {
            var controller = Started();
            _services.OnInstall = (progress, cancel) =>
            {
                progress(new GameInstallProgress { Phase = GameInstallPhase.Downloading, Done = 1, Total = 4 });
                progress(new GameInstallProgress { Phase = GameInstallPhase.Extracting, Done = 2, Total = 4 });
            };
            controller.Install();

            Assert.Equal(new[] { "install " + Suggested, "check " + Suggested, "apply", "check " + Suggested }, _services.Calls);
            Assert.True(controller.State.Setup.IsComplete);
            Assert.Equal(SimpleStep.Ready, controller.State.Step);
            Assert.Equal(new[] { SimpleStep.Installing, SimpleStep.Preparing, SimpleStep.Ready }, _history.Select(s => s.Step).Distinct());
            Assert.Contains(_history, s => s.Phase == GameInstallPhase.Extracting && s.Done == 2 && s.Total == 4);
            Assert.Contains(_history, s => s.Step == SimpleStep.Preparing && s.Done == 1 && s.Total == 2);
            Assert.Equal(0, _launched);
        }

        [Fact]
        public void InstalarDoZip_PassaOArquivoDoJogador()
        {
            var controller = Started();
            controller.InstallFromZip(@"E:\jogo.zip");
            Assert.Equal("install " + Suggested + @" from E:\jogo.zip", _services.Calls[0]);
        }

        [Fact]
        public void Pausar_VoltaParaAEscolhaSemErro()
        {
            var controller = Started();
            _services.OnInstall = (progress, cancel) =>
            {
                controller.Cancel();
                Assert.True(controller.State.Stopping);
                cancel.ThrowIfCancellationRequested();
            };
            controller.Install();
            Assert.Equal(SimpleStep.ChooseFolder, controller.State.Step);
            Assert.Null(controller.State.ErrorKey);

            _services.OnInstall = (progress, cancel) => cancel.ThrowIfCancellationRequested();
            controller.Install();
            Assert.Equal(SimpleStep.Ready, controller.State.Step);
        }

        [Fact]
        public void ErroNoDownload_VoltaParaAEscolhaComOMotivo()
        {
            var controller = Started();
            _services.OnInstall = (progress, cancel) => throw new GameInstallException(GameInstallError.SourceBlocked, "bloqueado");
            controller.Install();
            Assert.Equal(SimpleStep.ChooseFolder, controller.State.Step);
            Assert.Equal("error.install.SourceBlocked", controller.State.ErrorKey);
            Assert.Contains(_services.LogLines, l => l.Contains("bloqueado"));
        }

        [Fact]
        public void ErroNosModsDepoisDoJogoInstalado_NaoPedeParaInstalarOJogoDeNovo()
        {
            var controller = Started();
            _services.OnApply = () => throw new WebException("sem rede");
            controller.Install();
            Assert.Equal(SimpleStep.NeedsPreparation, controller.State.Step);
            Assert.Equal(Suggested, controller.State.Folder);
            Assert.Equal("error.network", controller.State.ErrorKey);

            _services.OnApply = () => { };
            _services.Calls.Clear();
            controller.PrepareAndPlay();
            Assert.Equal(new[] { "check " + Suggested, "apply", "check " + Suggested, "launch " + Suggested }, _services.Calls);
            Assert.Null(controller.State.ErrorKey);
            Assert.Equal(1, _launched);
        }

        [Fact]
        public void FecharDuranteAPreparacao_TerminaOsModsENaoAbreOJogo()
        {
            _services.InstalledGame = Game;
            _services.Statuses.Enqueue(FakeLauncherServices.MissingMelon());
            var controller = Started();
            _services.OnApply = controller.Cancel;
            controller.PrepareAndPlay();
            Assert.Contains(_history, s => s.Step == SimpleStep.Preparing && s.Stopping);
            Assert.DoesNotContain(_services.Calls, c => c.StartsWith("launch"));
            Assert.Equal(0, _launched);
            Assert.Equal(SimpleStep.Ready, controller.State.Step);
        }

        [Fact]
        public void AntesDeAbrirOJogo_NaoAnunciaQueEstaLivre()
        {
            _services.InstalledGame = Game;
            _services.Statuses.Enqueue(FakeLauncherServices.MissingMelon());
            var controller = Started();
            controller.Changed += () => { if (!controller.State.IsBusy) Assert.Contains("launch " + Game, _services.Calls); };
            controller.PrepareAndPlay();
            Assert.Equal(1, _launched);
        }

        [Fact]
        public void ModFaltando_DepoisDaFalhaMostraOQueRestaParaDeixarJogar()
        {
            var controller = Started();
            var partial = new SetupStatus { MelonInstalled = true, Unavailable = new[] { "Extra" } };
            _services.Statuses.Enqueue(FakeLauncherServices.MissingMelon());
            _services.Statuses.Enqueue(partial);
            _services.OnApply = () => throw new RequiredModsUnavailableException(new[] { "Extra" });
            controller.Install();
            Assert.Equal("error.mods_unavailable", controller.State.ErrorKey);
            Assert.Same(partial, controller.State.Setup);
        }

        [Fact]
        public async System.Threading.Tasks.Task PausarAoMesmoTempoQueOProgresso_NuncaPrendeATela()
        {
            for (int round = 0; round < 200; round++)
            {
                var controller = new SimpleModeController(_services, work => work());
                controller.Start();
                System.Threading.Tasks.Task cancelling = null;
                _services.OnInstall = (progress, cancel) =>
                {
                    cancelling = System.Threading.Tasks.Task.Run(() => controller.Cancel());
                    for (int i = 0; i < 50; i++) progress(new GameInstallProgress { Done = i, Total = 50 });
                    throw new OperationCanceledException();
                };
                controller.Install();
                await cancelling;
                Assert.Equal(SimpleStep.ChooseFolder, controller.State.Step);
            }
        }

        [Fact]
        public void PastaSugeridaQueJaTemOJogo_EUsada()
        {
            _services.GameFolders.Add(Suggested);
            Assert.Equal(SimpleStep.Ready, Started().State.Step);
        }

        [Fact]
        public void JogoAberto_NaoMexeNosMods()
        {
            _services.InstalledGame = Game;
            _services.Statuses.Enqueue(FakeLauncherServices.MissingMelon());
            var controller = Started();
            _services.GameRunning = true;
            controller.PrepareAndPlay();
            Assert.Empty(_services.Calls);
            Assert.Equal("error.game_running", controller.State.ErrorKey);
            Assert.Equal(SimpleStep.NeedsPreparation, controller.State.Step);
        }

        [Fact]
        public void PastaApontada_ComJogo_UsaAInstalacaoQueJaExiste()
        {
            var controller = Started();
            _services.GameFolders.Add(Game);
            controller.ChooseFolder(Game);
            Assert.Equal(SimpleStep.Ready, controller.State.Step);
            Assert.Equal(Game, controller.State.Folder);
        }

        [Fact]
        public void PastaApontada_SemJogo_ViraODestinoELimpaOErro()
        {
            var controller = Started();
            controller.LocateGame(@"E:\nada");
            Assert.Equal("error.not_game_folder", controller.State.ErrorKey);
            controller.ChooseFolder(@"Q:\");
            Assert.Equal(@"Q:\PBSLoader", controller.State.Folder);
            Assert.Null(controller.State.ErrorKey);
        }

        [Fact]
        public void LocalizarJogo_Valido_UsaAPasta()
        {
            var controller = Started();
            _services.GameFolders.Add(Game);
            controller.LocateGame(Game);
            Assert.Equal(Game, controller.State.Folder);
            Assert.Equal(SimpleStep.Ready, controller.State.Step);
        }

        [Fact]
        public void Ocupado_IgnoraOutrosComandos()
        {
            Action pending = null;
            var controller = Controller(work => pending = work);
            controller.Start();
            controller.ChooseFolder(Game);
            controller.LocateGame(Game);
            controller.Install();
            controller.Cancel();
            Assert.False(controller.State.Stopping);
            Assert.Empty(_services.Calls);
            pending();
            Assert.Equal(SimpleStep.ChooseFolder, controller.State.Step);
        }

        [Fact]
        public void FalhaAoComecar_PermiteTentarDeNovo()
        {
            _services.OnLoadCatalog = () => throw new InvalidOperationException("quebrou");
            var controller = Controller();
            controller.Start();
            Assert.Equal("error.unexpected", controller.State.ErrorKey);
            Assert.Null(controller.State.Folder);
            controller.ChooseFolder(Game);
            controller.LocateGame(Game);
            Assert.Null(controller.State.Folder);

            _services.OnLoadCatalog = () => new Catalogo();
            controller.Start();
            Assert.Equal(Suggested, controller.State.Folder);
            Assert.Null(controller.State.ErrorKey);
        }

        [Fact]
        public void ChaveDoErro_SeguePeloTipo()
        {
            Assert.Equal("error.mods_unavailable", SimpleModeController.ErrorKeyOf(new RequiredModsUnavailableException(new[] { "X" })));
            Assert.Equal("error.no_permission", SimpleModeController.ErrorKeyOf(new UnauthorizedAccessException()));
            Assert.Equal("error.unexpected", SimpleModeController.ErrorKeyOf(new IOException()));
        }

        [Fact]
        public void SemExecutorInformado_RodaForaDaThreadDaJanela()
        {
            var controller = new SimpleModeController(_services);
            using (var ready = new System.Threading.ManualResetEventSlim())
            {
                controller.Changed += () => { if (!controller.State.IsBusy) ready.Set(); };
                controller.Start();
                Assert.True(ready.Wait(TimeSpan.FromSeconds(10)));
            }
            Assert.Equal("Proton Bus Simulator.exe", controller.GameExecutable);
        }
    }
}
