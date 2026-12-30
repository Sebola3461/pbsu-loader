using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Xunit;

namespace PbsuLoader.Testes
{
    [Collection("PastaDeConfianca")]
    public sealed class GameShortcutTests : IDisposable
    {
        readonly PastaDeTeste _folder = new PastaDeTeste();
        readonly Func<string, int, string> _readReleases = Rede.ReadReleases;
        readonly TimeSpan _timeout = Rede.TextTimeout;
        readonly string _launcher;
        readonly List<string> _restarted = new List<string>();

        public GameShortcutTests()
        {
            _launcher = Path.Combine(_folder.Raiz, "baixado.exe");
            File.Copy(typeof(Programa).Assembly.Location, _launcher);
        }

        public void Dispose()
        {
            Rede.ReadReleases = _readReleases;
            Rede.TextTimeout = _timeout;
            Rede.EsquecerReleases();
            _folder.Dispose();
        }

        LauncherServices Services(params string[] args) => new LauncherServices(args, new LauncherLog(Path.Combine(_folder.Raiz, "l.log")))
        {
            LauncherFile = _launcher, LauncherVersion = "0.3.1", Desktop = _folder.Raiz,
            Restart = again => _restarted.AddRange(again), DownloadLauncher = release => _folder.Temporary("launcher " + release.Versao),
        };

        static Catalogo WithLauncher(string version, string digest = "\"sha256:abc\"")
        {
            Rede.EsquecerReleases();
            Rede.ReadReleases = (repo, page) => "[{\"tag_name\":\"l-v" + version + "\",\"assets\":[{\"name\":\"P.exe\",\"digest\":" + digest + ",\"browser_download_url\":\"https://x/P.exe\"}]}]";
            return new Catalogo { Instalador = new Origem { Repo = "a/b", Tag = "l-v", Arquivo = "P.exe" } };
        }

        [Fact]
        public void Atalho_AbreOJogoPeloLauncherIndicado()
        {
            string game = Path.Combine(_folder.Raiz, "Jogo do João");
            Directory.CreateDirectory(game);
            GameShortcut.Create(_launcher, game, _folder.Raiz);
            Assert.Empty(Directory.GetFiles(game));
            string link = Encoding.Unicode.GetString(File.ReadAllBytes(GameShortcut.PathIn(_folder.Raiz)));
            string shifted = Encoding.Unicode.GetString(File.ReadAllBytes(GameShortcut.PathIn(_folder.Raiz)).Skip(1).ToArray());
            Assert.Contains("\"--jogar\" \"" + game + "\"", link + shifted);

            Assert.True(GameShortcut.OpensGame(_folder.Raiz, game));
            Assert.False(GameShortcut.OpensGame(_folder.Raiz, _folder.Jogo));
            Assert.False(GameShortcut.OpensGame(game, game));
            File.Delete(_launcher);
            Assert.False(GameShortcut.OpensGame(_folder.Raiz, game));
        }

        string InGame => GameShortcut.LauncherIn(_folder.Jogo);

        LauncherServices ServicesDownloading(Func<Lancamento, string> download)
        {
            var services = Services();
            services.DownloadLauncher = download;
            return services;
        }

        [Fact]
        public void CriarAtalho_BaixaOLauncherPublicadoParaAPastaDoJogo()
        {
            string downloaded = null;
            var services = ServicesDownloading(release => downloaded = _folder.Temporary("launcher " + release.Versao));
            File.WriteAllText(InGame, "sem versão");
            services.CreateShortcut(WithLauncher("0.4.0"), _folder.Jogo);

            Assert.Equal("launcher 0.4.0", File.ReadAllText(InGame));
            Assert.False(File.Exists(downloaded));
            Assert.False(File.Exists(InGame + ".novo"));
            Assert.True(File.Exists(_launcher));
            File.Delete(_launcher);
            Assert.True(GameShortcut.OpensGame(_folder.Raiz, _folder.Jogo));
        }

        [Fact]
        public void CriarAtalho_LauncherDaPastaEmDia_NaoEBaixadoDeNovo()
        {
            File.Copy(_launcher, InGame);
            ServicesDownloading(release => throw new InvalidOperationException("não devia baixar")).CreateShortcut(WithLauncher("0.3.1"), _folder.Jogo);
            File.Delete(_launcher);
            Assert.True(GameShortcut.OpensGame(_folder.Raiz, _folder.Jogo));
        }

        [Theory]
        [InlineData("0.4.0", "null")]
        [InlineData("0.3.0", "\"sha256:abc\"")]
        public void CriarAtalho_SemReleaseQueSirva_UsaOLauncherAberto(string version, string digest)
        {
            Services().CreateShortcut(WithLauncher(version, digest), _folder.Jogo);
            Assert.False(File.Exists(InGame));
            Assert.True(GameShortcut.OpensGame(_folder.Raiz, _folder.Jogo));
        }

        public static IEnumerable<object[]> DownloadFailures => new[]
        {
            new object[] { new WebException("caiu") },
            new object[] { new InvalidDataException("não confere") },
            new object[] { new UnauthorizedAccessException("negado") },
            new object[] { new FormatException("não é JSON") },
        };

        [Theory]
        [MemberData(nameof(DownloadFailures))]
        public void CriarAtalho_DownloadFalhou_UsaOLauncherAberto(Exception failure)
        {
            ServicesDownloading(release => throw failure).CreateShortcut(WithLauncher("0.4.0"), _folder.Jogo);
            Assert.False(File.Exists(InGame));
            Assert.True(GameShortcut.OpensGame(_folder.Raiz, _folder.Jogo));
        }

        [Fact]
        public void CriarAtalho_SemInternet_UsaOLauncherQueJaEstaNaPasta()
        {
            File.Copy(_launcher, InGame);
            var offline = WithLauncher("99.0.0");
            offline.Fonte = Catalogo.EmbeddedSource;
            Services().CreateShortcut(offline, _folder.Jogo);
            File.Delete(_launcher);
            Assert.True(GameShortcut.OpensGame(_folder.Raiz, _folder.Jogo));
        }

        [Fact]
        public void CriarAtalho_SemInternetEComLauncherAntigoNaPasta_UsaOAberto()
        {
            File.Copy(_launcher, InGame);
            var offline = WithLauncher("99.0.0");
            offline.Fonte = Catalogo.EmbeddedSource;
            var services = Services();
            services.LauncherVersion = "99.0.0";
            services.CreateShortcut(offline, _folder.Jogo);
            File.Delete(InGame);
            Assert.True(GameShortcut.OpensGame(_folder.Raiz, _folder.Jogo));
        }

        [Fact]
        public void LauncherDaPastaEmUso_ContinuaInteiroEOAtalhoFunciona()
        {
            File.Copy(_launcher, InGame);
            using (new FileStream(InGame, FileMode.Open, FileAccess.Read, FileShare.Read))
                Services().CreateShortcut(WithLauncher("99.0.0"), _folder.Jogo);
            Assert.Equal(new FileInfo(_launcher).Length, new FileInfo(InGame).Length);
            Assert.False(File.Exists(InGame + ".novo"));
            Assert.True(GameShortcut.OpensGame(_folder.Raiz, _folder.Jogo));
        }

        [Fact]
        public void LauncherNovo_TrocaOExeEReabreComOsMesmosArgumentos()
        {
            Assert.True(Services("--jogar", @"D:\Jogo").UpdateLauncher(WithLauncher("0.4.0")));
            Assert.Equal("launcher 0.4.0", File.ReadAllText(_launcher));
            Assert.Equal(new[] { "baixado.exe", "baixado.exe.old" }, Directory.GetFiles(_folder.Raiz, "baixado*").Select(Path.GetFileName).OrderBy(n => n));
            Assert.Equal(new[] { "--jogar", @"D:\Jogo" }, _restarted);
        }

        [Fact]
        public void LauncherEmDia_SemConferencia_OuRecemAtualizado_FicaComoEsta()
        {
            Assert.False(Services().UpdateLauncher(WithLauncher("0.3.1")));
            Assert.False(Services().UpdateLauncher(WithLauncher("0.4.0", "null")));
            Assert.False(Services(AutoAtualizacao.UpdatedArgument).UpdateLauncher(WithLauncher("0.4.0")));
            var offline = WithLauncher("0.4.0");
            offline.Fonte = Catalogo.EmbeddedSource;
            Assert.False(Services().UpdateLauncher(offline));
            var broken = Services();
            broken.DownloadLauncher = release => throw new WebException("caiu");
            Assert.False(broken.UpdateLauncher(WithLauncher("0.4.0")));
            Assert.Empty(_restarted);
            Assert.False(File.Exists(_launcher + ".old"));
        }

        [Fact]
        public void LinhaDeComando_ProtegeEspacosEBarraFinal()
            => Assert.Equal("\"--jogar\" \"D:\\Meu Jogo\"", AutoAtualizacao.CommandLine(new[] { "--jogar", @"D:\Meu Jogo\", "" }));

        [Fact]
        public void RepositorioForaDoAr_EConsultadoUmaVezSo()
        {
            int asked = 0;
            Rede.EsquecerReleases();
            Rede.ReadReleases = (repo, page) => { asked++; throw new WebException("caiu"); };
            var origin = new Origem { Repo = "a/b", Arquivo = "x.dll" };
            for (int i = 0; i < 3; i++) Assert.Throws<WebException>(() => Rede.UltimoLancamento(origin, false));
            Assert.Equal(1, asked);
            Rede.ForgetFailures();
            Assert.Throws<WebException>(() => Rede.UltimoLancamento(origin, false));
            Assert.Equal(2, asked);
        }

        [Fact]
        public void VersaoAntiga_EProcuradaEmTodasAsPaginas()
        {
            Rede.EsquecerReleases();
            string Release(string digest) => "{\"assets\":[{\"digest\":\"sha256:" + digest + "\"}]}";
            Rede.ReadReleases = (repo, page) => page > 2 ? throw new WebException("caiu") : "[" + string.Join(",", Enumerable.Repeat(Release("p" + page), 50)) + "]";
            var origin = new Origem { Repo = "a/b", Arquivo = "x.dll" };
            Assert.True(Rede.WasPublished(origin, "P2"));
            Assert.False(Rede.WasPublished(origin, "p3"));
        }

        [Fact]
        public void ServidorQueNaoResponde_EstouraOPrazo()
        {
            var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                Rede.TextTimeout = TimeSpan.FromMilliseconds(300);
                var e = Assert.Throws<WebException>(() => Rede.BaixarTexto("http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/"));
                Assert.Equal(WebExceptionStatus.Timeout, e.Status);
            }
            finally { listener.Stop(); }
        }
    }
}
