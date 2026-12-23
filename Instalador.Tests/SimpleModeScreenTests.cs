using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PBSLoaderCommonInterface.Localization;
using Xunit;

namespace PbsuLoader.Testes
{
    public sealed class SimpleModeScreenTests
    {
        const long GB = 1L << 30;
        static readonly LauncherText Portuguese = new LauncherText(UiLanguage.Portuguese);

        static SimpleModeScreen Show(SimpleModeState state) => SimpleModeScreen.From(state, Portuguese);

        static SimpleModeState Choosing(long available = 100 * GB, long downloaded = 0) => new SimpleModeState
        {
            Step = SimpleStep.ChooseFolder,
            Folder = @"C:\Jogo",
            Space = new FolderSpace { Required = 10 * GB - downloaded, PackageSize = 5 * GB, Downloaded = downloaded, Available = available },
        };

        static EstadoMod Mod(string name, Situacao situation) => new EstadoMod { Mod = new ModDoCatalogo { Nome = name }, Situacao = situation };

        [Fact]
        public void Escolha_OfereceInstalarEMostraOEspaco()
        {
            var screen = Show(Choosing());
            Assert.Equal("Instalar", screen.Primary.Text);
            Assert.True(screen.Primary.Enabled);
            Assert.True(screen.CanChangeFolder);
            Assert.Equal("Precisa de 10,0 GB livres. Este disco tem 100,0 GB.", screen.FolderNote);
            Assert.False(screen.FolderNoteIsProblem);
            Assert.Equal(new[] { SimpleAction.LocateGame, SimpleAction.InstallFromZip }, screen.Links.Select(l => l.Action));
        }

        [Fact]
        public void Escolha_SemEspaco_TravaOBotaoEExplica()
        {
            var screen = Show(Choosing(available: 2 * GB));
            Assert.False(screen.Primary.Enabled);
            Assert.True(screen.FolderNoteIsProblem);
            Assert.StartsWith("Falta espaço", screen.FolderNote);
        }

        [Fact]
        public void Escolha_DiscoSemLeitura_NaoTravaOBotao()
        {
            var state = Choosing();
            state.Space.Available = null;
            var screen = Show(state);
            Assert.True(screen.Primary.Enabled);
            Assert.Equal("Precisa de 10,0 GB livres.", screen.FolderNote);
        }

        [Fact]
        public void Escolha_ComDownloadParado_OfereceContinuar()
        {
            var screen = Show(Choosing(downloaded: GB));
            Assert.Equal("Continuar instalação", screen.Primary.Text);
            Assert.Contains("1,0 GB de 5,0 GB", screen.Message);
        }

        [Fact]
        public void Escolha_SemPacoteNoCatalogo_SoPedeAPastaDoJogo()
        {
            var state = Choosing();
            state.Space = new FolderSpace();
            var screen = Show(state);
            Assert.Equal(SimpleAction.LocateGame, screen.Primary.Action);
            Assert.False(screen.CanChangeFolder);
            Assert.Empty(screen.Links);
        }

        [Fact]
        public void FalhaAoComecar_OfereceTentarDeNovoComODetalhe()
        {
            var screen = Show(new SimpleModeState { Step = SimpleStep.ChooseFolder, ErrorKey = "error.unexpected", ErrorDetail = "x {0} y" });
            Assert.Equal(SimpleAction.Retry, screen.Primary.Action);
            Assert.Equal("Algo deu errado: x {0} y", screen.Error);
        }

        [Fact]
        public void Baixando_MostraTamanhoVelocidadeETempo()
        {
            var screen = Show(new SimpleModeState
            {
                Step = SimpleStep.Installing, Done = GB, Total = 4 * GB, BytesPerSecond = 10 << 20, Remaining = TimeSpan.FromSeconds(301),
            });
            Assert.Equal(0.25, screen.Progress);
            Assert.Equal("1,0 GB de 4,0 GB  ·  10,0 MB/s  ·  faltam uns 6 min", screen.ProgressText);
            Assert.Equal("Pausar", screen.Primary.Text);
        }

        [Theory]
        [InlineData(GameInstallPhase.Verifying, "Conferindo o download")]
        [InlineData(GameInstallPhase.Extracting, "Instalando o jogo")]
        public void OutrasFases_CancelamENaoMostramVelocidade(object phase, string title)
        {
            var screen = Show(new SimpleModeState { Step = SimpleStep.Installing, Phase = (GameInstallPhase)phase, Done = 1, Total = GB, BytesPerSecond = 1 });
            Assert.Equal(title, screen.Title);
            Assert.Equal("Cancelar", screen.Primary.Text);
            Assert.DoesNotContain("/s", screen.ProgressText);
        }

        [Fact]
        public void Parando_TravaOBotao()
        {
            var screen = Show(new SimpleModeState { Step = SimpleStep.Installing, Stopping = true });
            Assert.False(screen.Primary.Enabled);
            Assert.Equal("Parando...", screen.Primary.Text);
            Assert.Null(screen.Progress);
            Assert.Equal("", screen.ProgressText);
        }

        [Fact]
        public void Preparando_ContaOsItensESemBotao()
        {
            var screen = Show(new SimpleModeState { Step = SimpleStep.Preparing, Done = 2, Total = 5 });
            Assert.Equal("2 de 5 itens", screen.ProgressText);
            Assert.Equal(SimpleAction.None, screen.Primary.Action);
            Assert.Equal("", Show(new SimpleModeState { Step = SimpleStep.Preparing }).ProgressText);
            Assert.Contains("não será aberto", Show(new SimpleModeState { Step = SimpleStep.Preparing, Stopping = true }).Message);
            Assert.True(Show(new SimpleModeState()).ShowsProgress);
        }

        [Fact]
        public void TelaDeInstalacao_NaoSeApresentaComoOJogo()
        {
            foreach (var language in UiLanguageCodes.All)
            {
                var text = new LauncherText(language);
                Assert.Contains("PBSLoader", SimpleModeScreen.From(Choosing(), text).Title);
                Assert.DoesNotContain("Proton Bus", SimpleModeScreen.From(Choosing(), text).Title);
                Assert.Contains("MEP", SimpleModeScreen.From(Choosing(), text).Message);
            }
        }

        [Fact]
        public void PrimeiraPreparacao_ListaOQueFalta()
        {
            var setup = new SetupStatus { GameVersion = "307", NeedsMelon = true, Pending = new[] { Mod("Utils", Situacao.NaoInstalado) }, Unavailable = new[] { "Extra" } };
            var screen = Show(new SimpleModeState { Step = SimpleStep.NeedsPreparation, Setup = setup });
            Assert.Equal("Preparar e jogar", screen.Primary.Text);
            Assert.Equal("O launcher vai instalar: MelonLoader, Utils.\nNão consegui obter agora: Extra. Confira a internet.", screen.Message);
            Assert.Equal(new[] { SimpleAction.LocateGame }, screen.Links.Select(l => l.Action));
            Assert.Null(screen.FolderNote);
        }

        [Fact]
        public void AtualizacaoQueFalhou_DeixaJogarSemAtualizar()
        {
            var setup = new SetupStatus { MelonInstalled = true, Pending = new[] { Mod("Utils", Situacao.Diferente) } };
            var screen = Show(new SimpleModeState { Step = SimpleStep.NeedsPreparation, Setup = setup });
            Assert.Equal("Atualizar e jogar", screen.Primary.Text);
            Assert.Equal(new[] { SimpleAction.Play, SimpleAction.ChooseMods, SimpleAction.LocateGame }, screen.Links.Select(l => l.Action));
            Assert.StartsWith("Esta versão do jogo", screen.FolderNote);
        }

        [Fact]
        public void PreparacaoSemConferencia_AindaDeixaTentar()
        {
            var screen = Show(new SimpleModeState { Step = SimpleStep.NeedsPreparation, ErrorKey = "error.network" });
            Assert.Equal(SimpleAction.PrepareAndPlay, screen.Primary.Action);
            Assert.StartsWith("Não consegui baixar", screen.Error);
        }

        [Fact]
        public void Pronto_AvisaDaPrimeiraAbertura()
        {
            var setup = FakeLauncherServices.Complete();
            Assert.DoesNotContain("primeira vez", Show(new SimpleModeState { Step = SimpleStep.Ready, Setup = setup }).Message);
            setup.FirstLaunchPending = true;
            var screen = Show(new SimpleModeState { Step = SimpleStep.Ready, Setup = setup });
            Assert.Contains("primeira vez", screen.Message);
            Assert.Equal(SimpleAction.Play, screen.Primary.Action);
        }

        [Fact]
        public void Pronto_OfereceSoOQueFazSentido()
        {
            var setup = FakeLauncherServices.Complete();
            var screen = Show(new SimpleModeState { Step = SimpleStep.Ready, Setup = setup });
            Assert.Equal(new[] { SimpleAction.ChooseMods, SimpleAction.CreateShortcut, SimpleAction.LocateGame }, screen.Links.Select(l => l.Action));
            Assert.DoesNotContain("atalho", screen.Message);

            setup.HasShortcut = setup.CanRollBack = setup.HoldsMelon = true;
            setup.Held = new[] { Mod("Utils", Situacao.Diferente) };
            screen = Show(new SimpleModeState { Step = SimpleStep.Ready, Setup = setup });
            Assert.Equal(new[] { SimpleAction.ChooseMods, SimpleAction.UpdateEverything, SimpleAction.RollBack, SimpleAction.LocateGame }, screen.Links.Select(l => l.Action));
            Assert.Contains("MelonLoader, Utils", screen.Message);
            Assert.Contains(@"UserData\pbsu-loader\substituidos", screen.Message);
            Assert.Contains("atalho", screen.Message);
        }

        [Fact]
        public void Textos_CompletosNosTresIdiomas_ComErroParaCadaFalha()
        {
            Assert.Empty(LauncherText.Table.Validate());
            foreach (GameInstallError error in Enum.GetValues(typeof(GameInstallError)))
                Assert.True(LauncherText.Table.Contains("error.install." + error), error.ToString());
            foreach (var row in LauncherText.Table.Rows)
                foreach (var language in UiLanguageCodes.All)
                    Assert.Equal(Gaps(row.Pt), Gaps(row.In(language)));
        }

        static IEnumerable<string> Gaps(string text)
            => System.Text.RegularExpressions.Regex.Matches(text, @"\{\d\}").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value).OrderBy(v => v);

        [Fact]
        public void Numeros_SeguemOIdioma()
        {
            var english = new LauncherText(UiLanguage.English);
            Assert.Equal("1.5 GB", english.Size(1.5 * GB));
            Assert.Equal("350 MB", english.Size(350L << 20));
            Assert.Equal("less than 1 min left", english.Remaining(TimeSpan.FromSeconds(20)));
            Assert.Equal("about 2 h 5 min left", english.Remaining(TimeSpan.FromMinutes(125)));
        }

        [Theory]
        [InlineData("pt-PT", UiLanguage.Portuguese)]
        [InlineData("es-AR", UiLanguage.Spanish)]
        [InlineData("fr-FR", UiLanguage.English)]
        public void IdiomaInicial_VemDoWindows(string culture, UiLanguage expected)
            => Assert.Equal(expected, LauncherText.FromWindows(CultureInfo.GetCultureInfo(culture)));
    }
}
