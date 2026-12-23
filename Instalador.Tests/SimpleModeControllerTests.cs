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

            Assert.Equal(new[] { "install " + Suggested, "check " + Suggested, "apply", "check " + Suggested, "shortcut " + Suggested, "check " + Suggested }, _services.Calls);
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

        static SetupStatus Outdated() => new SetupStatus
        {
            MelonInstalled = true, HasLoader = true, Pending = new[] { new EstadoMod { Mod = new ModDoCatalogo { Nome = "Utils" }, Situacao = Situacao.Atualizacao, ArquivoNoJogo = true } },
        };

        SimpleModeController Opened(bool play, params SetupStatus[] statuses)
        {
            _services.InstalledGame = Game;
            foreach (var status in statuses) _services.Statuses.Enqueue(status);
            var controller = Controller();
            controller.Start(play);
            return controller;
        }

        [Fact]
        public void VersaoNova_EntraSozinhaAoAbrirOLauncher()
        {
            var controller = Opened(false, Outdated());
            Assert.Equal(new[] { "check " + Game, "apply", "check " + Game }, _services.Calls);
            Assert.Equal(SimpleStep.Ready, controller.State.Step);
            Assert.Equal(0, _launched);
        }

        [Fact]
        public void PeloAtalho_AtualizaEAbre()
        {
            Opened(true, Outdated());
            Assert.Equal(new[] { "check " + Game, "apply", "check " + Game, "launch " + Game }, _services.Calls);
            Assert.Equal(1, _launched);
        }

        [Theory]
        [InlineData(true, 1)]
        [InlineData(false, 0)]
        public void AtualizacaoQueFalha_NaoImpedeDeJogar(bool play, int launched)
        {
            _services.OnApply = () => throw new WebException("sem rede");
            var controller = Opened(play, Outdated(), Outdated());
            Assert.Equal(launched, _launched);
            Assert.Equal("error.update_failed", controller.State.ErrorKey);
            if (!play) Assert.Equal(SimpleStep.NeedsPreparation, controller.State.Step);
        }

        [Fact]
        public void PeloAtalho_ModSemArquivoQueNaoBaixa_NaoAbreQuebrado()
        {
            _services.OnApply = () => throw new WebException("sem rede");
            var damaged = Outdated();
            damaged.IsDamaged = true;
            var controller = Opened(true, damaged, damaged);
            Assert.Contains("apply", _services.Calls);
            Assert.Equal(0, _launched);
            Assert.Equal(SimpleStep.NeedsPreparation, controller.State.Step);
        }

        [Fact]
        public void JogoComMelonMasSemOsMods_EsperaOJogadorAceitar()
        {
            var foreign = Outdated();
            foreign.HasLoader = false;
            Assert.Equal(SimpleStep.NeedsPreparation, Opened(false, foreign).State.Step);
            Assert.DoesNotContain("apply", _services.Calls);
        }

        [Fact]
        public void ComandoQueFalhaNoMeio_ConfereAPastaDeNovo()
        {
            var controller = Opened(false);
            _services.OnApply = () => throw new IOException("em uso");
            _services.Statuses.Enqueue(Outdated());
            _services.Statuses.Enqueue(Outdated());
            int retries = _services.NetworkRetries;
            controller.UpdateEverything();
            Assert.Equal(SimpleStep.NeedsPreparation, controller.State.Step);
            Assert.Equal("error.unexpected", controller.State.ErrorKey);
            Assert.Equal(retries + 1, _services.NetworkRetries);
        }

        [Fact]
        public void PeloAtalho_SemOsMods_MostraATelaEmVezDeAbrir()
        {
            Assert.Equal(SimpleStep.NeedsPreparation, Opened(true, FakeLauncherServices.MissingMelon()).State.Step);
            Assert.Equal(0, _launched);
        }

        [Fact]
        public void PeloAtalho_JogoJaAberto_SoAvisa()
        {
            _services.GameRunning = true;
            var controller = Opened(true, Outdated());
            Assert.Equal("error.game_running", controller.State.ErrorKey);
            Assert.Equal(new[] { "check " + Game }, _services.Calls);
        }

        [Fact]
        public void PeloAtalho_FecharNoMeio_NaoAbreOJogo()
        {
            var controller = Controller();
            _services.InstalledGame = Game;
            _services.Statuses.Enqueue(Outdated());
            _services.OnApply = controller.Cancel;
            controller.Start(true);
            Assert.Equal(0, _launched);
            Assert.False(controller.State.IsBusy);
        }

        [Fact]
        public void LauncherAtualizado_SaiSemMexerNoJogo()
        {
            _services.LauncherWasUpdated = true;
            _services.InstalledGame = Game;
            var controller = Controller();
            int replaced = 0;
            controller.LauncherReplaced += () => replaced++;
            controller.Start(true);
            Assert.Equal(1, replaced);
            Assert.Empty(_services.Calls);
        }

        [Fact]
        public void PrepararPelaPrimeiraVez_CriaOAtalho_SeFalharAbreAssimMesmo()
        {
            var controller = Opened(false, FakeLauncherServices.MissingMelon());
            _services.OnChange = call => throw new IOException("sem permissão");
            controller.PrepareAndPlay();
            Assert.Contains("shortcut " + Game, _services.Calls);
            Assert.Equal(1, _launched);
        }

        [Fact]
        public void ComandosDaTelaPronta_ChegamAosServicosEVoltamParaEla()
        {
            _services.Mods.Add(new OptionalMod { Id = "a", Name = "A", Enabled = true });
            var controller = Opened(false);
            _services.Calls.Clear();
            var selection = controller.SelectMods();
            controller.SaveMods(selection);
            Assert.Empty(_services.Calls);
            selection.Set("a", false);
            controller.SaveMods(selection);
            controller.RollBack();
            controller.CreateShortcut();
            controller.UpdateEverything();
            string check = "check " + Game;
            Assert.Equal(new[] { "mods ", check, "rollback " + Game, check, "shortcut " + Game, check, check + " held", "apply", check, check }, _services.Calls);
            Assert.Equal(SimpleStep.Ready, controller.State.Step);
            Assert.Null(controller.State.ErrorKey);
        }

        [Fact]
        public void TelaPronta_ErroOuJogoAberto_ContinuaPronta()
        {
            var controller = Opened(false);
            _services.OnChange = call => throw new IOException("arquivo em uso");
            Assert.Null(controller.SelectMods());
            Assert.Equal("arquivo em uso", controller.State.ErrorDetail);
            controller.RollBack();
            Assert.Equal("error.unexpected", controller.State.ErrorKey);
            controller.CreateShortcut();
            Assert.Equal("error.shortcut", controller.State.ErrorKey);
            _services.GameRunning = true;
            controller.RollBack();
            Assert.Equal("error.game_running", controller.State.ErrorKey);
            Assert.Equal(SimpleStep.Ready, controller.State.Step);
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
