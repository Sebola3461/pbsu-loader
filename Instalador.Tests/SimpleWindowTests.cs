using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using PBSLoaderCommonInterface.Localization;
using Xunit;

namespace PbsuLoader.Testes
{
    public sealed class SimpleWindowTests : IDisposable
    {
        readonly FakeLauncherServices _services = new FakeLauncherServices();
        readonly PastaDeTeste _folder = new PastaDeTeste();
        LauncherLog Log => new LauncherLog(Path.Combine(_folder.Raiz, "launcher.log"));

        public void Dispose() => _folder.Dispose();

        static void OnWindowThread(Action test)
        {
            ExceptionDispatchInfo failure = null;
            var thread = new Thread(() =>
            {
                try { test(); }
                catch (Exception e) { failure = ExceptionDispatchInfo.Capture(e); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "a janela travou");
            failure?.Throw();
        }

        void WithWindow(Action<SimpleWindow, SimpleModeController> test, Action<Action> run = null) => OnWindowThread(() =>
        {
            var controller = new SimpleModeController(_services, run ?? (work => work()));
            using (var window = new SimpleWindow(controller, Log))
            {
                window.ShowIn(UiLanguage.Portuguese);
                window.ShowInTaskbar = false;
                window.DoubleClickGuard = TimeSpan.Zero;
                window.Opacity = 0;
                window.Show();
                Application.DoEvents();
                test(window, controller);
            }
        });

        static LinkLabel Link(SimpleWindow window, string text) => window.ActionLinks.Single(l => l.Text == text);

        [Fact]
        public void AoAbrir_MostraInstalar_EOBotaoInstala() => WithWindow((window, controller) =>
        {
            Assert.Equal("Instalar", window.PrimaryButton.Text);
            Assert.True(window.PrimaryButton.Enabled && window.PrimaryButton.Visible);
            window.PrimaryButton.PerformClick();
            Assert.Contains(_services.Calls, c => c.StartsWith("install "));
            Assert.Equal("Jogar", window.PrimaryButton.Text);
        });

        [Fact]
        public void BotaoPrincipal_RecebeOFocoEIgnoraOSegundoCliqueDoDuplo() => WithWindow((window, controller) =>
        {
            Assert.Same(window.PrimaryButton, window.ActiveControl);
            window.DoubleClickGuard = TimeSpan.FromMinutes(1);
            window.PrimaryButton.PerformClick();
            Assert.Empty(_services.Calls);
            window.DoubleClickGuard = TimeSpan.Zero;
            window.PrimaryButton.PerformClick();
            Assert.NotEmpty(_services.Calls);
        });

        [Fact]
        public void Jogar_AbreOJogoEFechaOLauncher()
        {
            _services.InstalledGame = @"D:\Jogo";
            WithWindow((window, controller) =>
            {
                window.PrimaryButton.PerformClick();
                Assert.Contains(@"launch D:\Jogo", _services.Calls);
                Assert.True(window.IsDisposed || !window.Visible);
            });
        }

        [Fact]
        public void TrocarIdioma_AtualizaBotoesELinks() => WithWindow((window, controller) =>
        {
            window.ShowIn(UiLanguage.English);
            Assert.Equal("Install", window.PrimaryButton.Text);
            Assert.Equal("Advanced mode", window.AdvancedLink.Text);
            Assert.NotNull(Link(window, "I already have the game installed"));
        });

        [Fact]
        public void Erro_MostraOLinkDoRegistro() => WithWindow((window, controller) =>
        {
            string opened = null;
            window.OpenFile = path => opened = path;
            _services.OnInstall = (progress, cancel) => throw new GameInstallException(GameInstallError.NetworkFailure, "caiu");
            window.PrimaryButton.PerformClick();
            Assert.NotNull(Link(window, "Abrir registro"));
            Assert.Null(opened);
            _services.OnInstall = (progress, cancel) => { };
            window.PrimaryButton.PerformClick();
            Assert.DoesNotContain(window.ActionLinks, l => l.Text == "Abrir registro");
        });

        [Fact]
        public void EscolhasDoJogador_ChegamAoControlador() => WithWindow((window, controller) =>
        {
            window.PickGameExecutable = () => null;
            window.Execute(SimpleAction.LocateGame);
            Assert.Null(controller.State.ErrorKey);
            window.PickGameExecutable = () => @"E:\nada\Proton Bus Simulator.exe";
            window.Execute(SimpleAction.LocateGame);
            Assert.Equal("error.not_game_folder", controller.State.ErrorKey);
            window.PickZip = () => @"E:\jogo.zip";
            window.Execute(SimpleAction.InstallFromZip);
            Assert.Contains(_services.Calls, c => c.EndsWith(@"from E:\jogo.zip"));
            window.Execute(SimpleAction.PrepareAndPlay);
            Assert.Contains(_services.Calls, c => c.StartsWith("launch"));
        });

        [Fact]
        public void FecharDuranteODownload_ParaPrimeiroEFechaDepois()
        {
            Action pending = null;
            bool cancelled = false;
            _services.OnInstall = (progress, cancel) => { cancelled = cancel.IsCancellationRequested; cancel.ThrowIfCancellationRequested(); };
            WithWindow((window, controller) =>
            {
                pending();
                window.PrimaryButton.PerformClick();
                Assert.Equal("Pausar", window.PrimaryButton.Text);
                Assert.False(window.IsIdle);
                Assert.False(window.AdvancedLink.Visible);
                window.Close();
                Assert.False(window.IsDisposed);
                Assert.True(controller.State.Stopping);
                pending();
                Assert.True(cancelled);
                Assert.True(window.IsDisposed);
            }, work => pending = work);
        }

        [Fact]
        public void MudancaDeOutraThread_ChegaNaJanela()
        {
            WithWindow((window, controller) =>
            {
                var limit = DateTime.UtcNow.AddSeconds(10);
                while (controller.State.IsBusy || window.PrimaryButton.Text != "Instalar")
                {
                    Assert.True(DateTime.UtcNow < limit, "a janela não recebeu a mudança");
                    Application.DoEvents();
                    Thread.Sleep(5);
                }
            }, work => System.Threading.Tasks.Task.Run(work));
        }

        [Fact]
        public void BarraDeProgresso_PreencheEAnima() => OnWindowThread(() =>
        {
            Assert.Equal("Segoe UI", Tema.CriarFonte(new[] { "Fonte Que Não Existe", "Segoe UI" }, 9f, System.Drawing.FontStyle.Regular).Name);
            using (var bar = new FlatProgressBar { Width = 200, Height = 10 })
            using (var picture = new System.Drawing.Bitmap(200, 10))
            {
                bar.Value = 0.5;
                Assert.Equal(100, bar.FilledArea.Width);
                bar.DrawToBitmap(picture, bar.ClientRectangle);
                Assert.Equal(Tema.PrimarioHover.ToArgb(), picture.GetPixel(50, 5).ToArgb());
                Assert.Equal(Tema.Campo.ToArgb(), picture.GetPixel(150, 5).ToArgb());
                bar.Value = null;
                Assert.Equal(50, bar.FilledArea.Width);
            }
        });

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false, "--avancado")]
        [InlineData(true, false, "pbsloader://mod/x")]
        [InlineData(true, false, "--captura=a.png")]
        [InlineData(true, true)]
        public void ModoInicial_DependeDosArgumentos(bool advanced, bool developer, params string[] args)
            => Assert.Equal(advanced, LauncherContext.StartsInAdvancedMode(args, developer));

        [Fact]
        public void ModPedidoPeloSite_EsperaOTrabalhoTerminar() => OnWindowThread(() =>
        {
            using (var context = new LauncherContext(new[] { "C:\\nada", "pbsloader://mod/velho" }, false, Log, args => _services))
            {
                Assert.IsType<Janela>(context.MainForm);
                context.HandleMessage("");
                context.ShowSimple();
                context.HandleMessage("id inválido!");
                context.HandleMessage("meu-mod");
                Assert.IsType<SimpleWindow>(context.MainForm);
                context.Receive("");
                context.MainForm.Close();
                context.Receive("depois de fechar");
            }
        });

        [Fact]
        public void SemEspaco_BotaoDesabilitadoContinuaLegivel()
        {
            _services.Space.Available = 1;
            WithWindow((window, controller) =>
            {
                Assert.False(window.PrimaryButton.Enabled);
                using (var picture = new System.Drawing.Bitmap(window.PrimaryButton.Width, window.PrimaryButton.Height))
                {
                    window.PrimaryButton.DrawToBitmap(picture, window.PrimaryButton.ClientRectangle);
                    int brightest = Enumerable.Range(0, picture.Width).Max(x => (int)picture.GetPixel(x, picture.Height / 2).G);
                    Assert.True(brightest > 120, "texto escuro demais: " + brightest);
                }
            });
        }

        [Fact]
        public void ManterAcordado_RodaOTrabalhoERepassaOErro()
        {
            bool ran = false;
            SystemSleep.KeepAwakeDuring(() => ran = true);
            Assert.True(ran);
            Assert.Throws<IOException>(() => SystemSleep.KeepAwakeDuring(() => throw new IOException()));
        }

        [Fact]
        public void EscolherMods_SoGravaQuandoOJogadorSalva()
        {
            _services.InstalledGame = @"D:\Jogo";
            _services.Mods.Add(new OptionalMod { Id = "a", Name = "A", Enabled = true });
            WithWindow((window, controller) =>
            {
                window.EditMods = selection => { selection.Set("a", false); return false; };
                window.Execute(SimpleAction.ChooseMods);
                Assert.DoesNotContain("mods ", _services.Calls);
                window.EditMods = selection => { selection.Set("a", false); return true; };
                window.Execute(SimpleAction.ChooseMods);
                Assert.Contains("mods ", _services.Calls);
                foreach (var action in new[] { SimpleAction.RollBack, SimpleAction.CreateShortcut, SimpleAction.UpdateEverything }) window.Execute(action);
                Assert.Contains(@"check D:\Jogo held", _services.Calls);
            });
        }

        [Fact]
        public void PedidoDeJogar_ValeSoNaPrimeiraJanela() => OnWindowThread(() =>
        {
            using (var context = new LauncherContext(new[] { GameShortcut.PlayArgument, _folder.Raiz }, true, Log, args => _services))
            {
                Assert.True(Assert.IsType<SimpleWindow>(context.MainForm).PlayWhenReady);
                context.ShowAdvanced(null);
                context.ShowSimple();
                Assert.False(((SimpleWindow)context.MainForm).PlayWhenReady);

                // Atalho clicado com o launcher já aberto: ocupado só vem à frente; livre, joga.
                string message = LauncherContext.PlayMessage(new[] { GameShortcut.PlayArgument, _folder.Raiz });
                var busy = context.MainForm;
                context.HandleMessage(message);
                Assert.Same(busy, context.MainForm);
                context.ShowAdvanced(null);
                Assert.True(((Janela)context.MainForm).IsIdle);
                context.HandleMessage(message);
                Assert.True(Assert.IsType<SimpleWindow>(context.MainForm).PlayWhenReady);
                Assert.Null(LauncherContext.PlayMessage(new[] { _folder.Raiz }));
                context.MainForm.Close();
            }
        });

        [Fact]
        public void Contexto_TrocaDeJanelaSemEncerrar() => OnWindowThread(() =>
        {
            using (var context = new LauncherContext(new string[0], false, Log, args => _services))
            {
                bool ended = false;
                context.ThreadExit += (s, e) => ended = true;
                var simple = Assert.IsType<SimpleWindow>(context.MainForm);
                Assert.False(simple.IsIdle);
                context.ShowAdvanced(null);
                var advanced = Assert.IsType<Janela>(context.MainForm);
                Assert.True(simple.IsDisposed);
                context.ShowSimple();
                Assert.True(advanced.IsDisposed);
                Assert.False(ended);
                context.MainForm.Close();
                Assert.True(ended);
            }
        });
    }
}
