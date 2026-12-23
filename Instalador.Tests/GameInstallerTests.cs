using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using Xunit;

namespace PbsuLoader.Testes
{
    public sealed class GameInstallerTests : IDisposable
    {
        static readonly string[] ValidEntries =
        {
            "ajuda - help/leia.txt", "PBSU V307/", "PBSU V307/Proton Bus Simulator.exe", "PBSU V307/GameAssembly.dll", "PBSU V307/Dados/a.bin",
        };
        readonly PastaDeTeste _folder = new PastaDeTeste();
        readonly List<string> _log = new List<string>();
        readonly List<GameInstallPhase> _phases = new List<GameInstallPhase>();
        readonly CancellationTokenSource _cancel = new CancellationTokenSource();
        long _availableSpace = long.MaxValue;
        string _driveFormat = "NTFS";

        string Target => Path.Combine(_folder.Raiz, "Proton Bus");
        string Work => Target + GameInstaller.WorkFolderSuffix;
        string PartialOf(string zip) => Path.Combine(Work, "jogo-" + Rede.Sha256(zip).Substring(0, 12) + ".parcial");

        public void Dispose() { _folder.Dispose(); _cancel.Dispose(); }

        GameInstaller Installer(string zip, string url = "http://127.0.0.1:9/", Action<GameInstallProgress> onProgress = null)
            => Installer(zip, new[] { url }, onProgress);

        GameInstaller Installer(string zip, string[] urls, Action<GameInstallProgress> onProgress = null)
        {
            return new GameInstaller(new Catalogo { Package = PackageOf(zip, urls) }, _log.Add, onProgress ?? (p => _phases.Add(p.Phase)), _cancel.Token)
            {
                AvailableSpace = _ => _availableSpace,
                DriveFormat = _ => _driveFormat,
                RetryDelay = _ => TimeSpan.Zero,
                MoveRetryDelay = () => TimeSpan.Zero,
                ProgressInterval = TimeSpan.Zero,
            };
        }

        static GamePackage PackageOf(string zip, params string[] urls)
            => new GamePackage(urls, new FileInfo(zip).Length, 1000, Rede.Sha256(zip), "PBSU V307");

        static GameInstallError ErrorOf(Action install) => Assert.Throws<GameInstallException>(install).Error;

        static Func<long, FakeReply> Serving(string zip) => from => FakeFileServer.Range(File.ReadAllBytes(zip), from);

        [Fact]
        public void Baixa_Confere_ExtraiELimpaAPastaDeTrabalho()
        {
            string zip = _folder.Zip(ValidEntries);
            using (var server = new FakeFileServer(Serving(zip))) Installer(zip, server.Url).InstallFromDownload(Target);

            Assert.True(Jogo.Valida(Target, new Catalogo()));
            Assert.True(File.Exists(Path.Combine(Target, "Dados", "a.bin")));
            Assert.True(File.Exists(Path.Combine(Target, "ajuda - help", "leia.txt")));
            Assert.False(Directory.Exists(Work));
            Assert.Equal(new[] { GameInstallPhase.Downloading, GameInstallPhase.Verifying, GameInstallPhase.Extracting }, _phases.Distinct());
        }

        [Fact]
        public void ZipDoJogador_InstalaSemApagarOArquivoDele()
        {
            string zip = _folder.Zip(ValidEntries);
            Directory.CreateDirectory(Target);

            Installer(zip).InstallFromZip(Target, zip);

            Assert.True(Jogo.Valida(Target, new Catalogo()));
            Assert.True(File.Exists(zip));
        }

        [Fact]
        public void ZipDoJogadorErrado_EhRecusadoEFicaNoLugar()
        {
            string right = _folder.Zip(ValidEntries), wrong = _folder.Zip("outro.txt");

            Assert.Equal(GameInstallError.CorruptPackage, ErrorOf(() => Installer(right).InstallFromZip(Target, wrong)));

            Assert.True(File.Exists(wrong));
            Assert.False(Directory.Exists(Target));
            Assert.False(Directory.Exists(Work));
        }

        [Fact]
        public void DownloadCorrompido_RecomecaUmaVez()
        {
            string zip = _folder.Zip(ValidEntries);
            var corrupt = File.ReadAllBytes(zip);
            corrupt[corrupt.Length / 2] ^= 0xFF;
            using (var server = new FakeFileServer(from => FakeFileServer.Range(corrupt, from), Serving(zip)))
            {
                Installer(zip, server.Url).InstallFromDownload(Target);
                Assert.Equal(new long[] { 0, 0 }, server.RequestedOffsets);
            }
            Assert.True(Jogo.Valida(Target, new Catalogo()));
        }

        [Fact]
        public void DownloadSempreCorrompido_DesisteSemCriarAPastaDoJogo()
        {
            string zip = _folder.Zip(ValidEntries);
            using (var server = new FakeFileServer(_ => FakeFileServer.Range(new byte[new FileInfo(zip).Length], 0)))
                Assert.Equal(GameInstallError.CorruptPackage, ErrorOf(() => Installer(zip, server.Url).InstallFromDownload(Target)));
            Assert.False(Directory.Exists(Target));
            Assert.False(Directory.Exists(Work));
        }

        [Fact]
        public void FonteBloqueada_GuardaOParcialParaAProximaVez()
        {
            string zip = _folder.Zip(ValidEntries);
            Directory.CreateDirectory(Work);
            File.WriteAllBytes(PartialOf(zip), File.ReadAllBytes(zip).Take(50).ToArray());
            using (var server = new FakeFileServer(_ => new FakeReply { ContentType = "text/html" }))
                Assert.Equal(GameInstallError.SourceBlocked, ErrorOf(() => Installer(zip, server.Url).InstallFromDownload(Target)));
            Assert.Equal(50, new FileInfo(PartialOf(zip)).Length);
        }

        [Fact]
        public void CancelarNaExtracao_NaoDeixaPastaDoJogoEReaproveitaODownload()
        {
            string zip = _folder.Zip(ValidEntries);
            using (var server = new FakeFileServer(Serving(zip)))
            {
                var canceled = Installer(zip, server.Url, p => { if (p.Phase == GameInstallPhase.Extracting) _cancel.Cancel(); });
                Assert.Throws<OperationCanceledException>(() => canceled.InstallFromDownload(Target));
            }
            Assert.False(Directory.Exists(Target));
            Assert.Equal(new[] { PartialOf(zip) }, Directory.GetFileSystemEntries(Work));
            Assert.Equal(new FileInfo(zip).Length, new FileInfo(PartialOf(zip)).Length);
        }

        [Fact]
        public void SobraDeExtracaoAnterior_EhRefeita()
        {
            string zip = _folder.Zip(ValidEntries);
            string leftover = Path.Combine(Work, "extraido", "PBSU V307", "velho.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(leftover));
            File.WriteAllText(leftover, "x");

            Installer(zip).InstallFromZip(Target, zip);

            Assert.False(File.Exists(Path.Combine(Target, "velho.txt")));
        }

        [Fact]
        public void PastaComArquivos_EhRecusadaSemMexerNela()
        {
            string zip = _folder.Zip(ValidEntries);
            Directory.CreateDirectory(Target);
            string mine = Path.Combine(Target, "meu.txt");
            File.WriteAllText(mine, "não apagar");

            Assert.Equal(GameInstallError.FolderNotEmpty, ErrorOf(() => Installer(zip).InstallFromZip(Target, zip)));
            Assert.Equal("não apagar", File.ReadAllText(mine));
        }

        [Theory]
        [InlineData(@"C:\")]
        [InlineData(@"\\servidor\pasta\jogo")]
        [InlineData("C:\\jo|go")]
        [InlineData("")]
        public void PastaInvalida_EhRecusada(string folder)
        {
            string zip = _folder.Zip(ValidEntries);
            Assert.Equal(GameInstallError.InvalidFolder, ErrorOf(() => Installer(zip).InstallFromZip(folder, zip)));
        }

        [Fact]
        public void PastaComCaminhoLongo_EhRecusada()
        {
            string zip = _folder.Zip(ValidEntries);
            Assert.Equal(GameInstallError.InvalidFolder, ErrorOf(() => Installer(zip).InstallFromZip(@"C:\" + new string('a', 130), zip)));
        }

        [Fact]
        public void DiscoQueNaoExiste_EhPastaInvalida()
        {
            string zip = _folder.Zip(ValidEntries);
            var installer = Installer(zip);
            installer.DriveFormat = _ => throw new DriveNotFoundException();
            Assert.Equal(GameInstallError.InvalidFolder, ErrorOf(() => installer.InstallFromZip(Target, zip)));
        }

        [Fact]
        public void SemEspaco_NaoCriaNada()
        {
            string zip = _folder.Zip(ValidEntries);
            _availableSpace = GamePackage.ExtraSpace;
            Assert.Equal(GameInstallError.NotEnoughSpace, ErrorOf(() => Installer(zip).InstallFromDownload(Target)));
            Assert.False(Directory.Exists(Work));
        }

        [Fact]
        public void EspacoNecessario_DescontaOQueJaBaixou()
        {
            string zip = _folder.Zip(ValidEntries);
            var package = PackageOf(zip);
            Assert.Equal(0, package.DownloadedAt(Target));
            Assert.False(GameInstaller.WasInterrupted(Target));
            Directory.CreateDirectory(Work);
            File.WriteAllBytes(PartialOf(zip), new byte[40]);
            Assert.Equal(40, package.DownloadedAt(Target));
            Assert.Equal(40, package.DownloadedAt(Target + "\\"));
            Assert.True(GameInstaller.WasInterrupted(Target));

            var installer = Installer(zip);
            _availableSpace = package.TotalSpace - 41;
            Assert.Equal(GameInstallError.NotEnoughSpace, ErrorOf(() => installer.InstallFromDownload(Target)));
        }

        [Fact]
        public void DuasInstalacoesNaMesmaPasta_SoUmaSegue()
        {
            string zip = _folder.Zip(ValidEntries);
            Directory.CreateDirectory(Work);
            using (new FileStream(Path.Combine(Work, "em-uso"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                Assert.Equal(GameInstallError.AlreadyRunning, ErrorOf(() => Installer(zip).InstallFromZip(Target, zip)));
        }

        [Theory]
        [InlineData("../fora.txt")]
        [InlineData("PBSU V307/../../../fora.txt")]
        public void ZipComCaminhoParaFora_NaoEscreveFora(string entry)
        {
            string zip = _folder.Zip(ValidEntries.Concat(new[] { entry }).ToArray());
            Assert.Equal(GameInstallError.CorruptPackage, ErrorOf(() => Installer(zip).InstallFromZip(Target, zip)));
            Assert.Equal("não apagar", File.ReadAllText(_folder.ArquivoFora));
            Assert.False(Directory.Exists(Target));
        }

        [Fact]
        public void ZipSemOJogo_EhRecusado()
        {
            string zip = _folder.Zip("PBSU V307/leia.txt");
            Assert.Equal(GameInstallError.CorruptPackage, ErrorOf(() => Installer(zip).InstallFromZip(Target, zip)));
        }

        [Fact]
        public void ArquivoSeguroPeloAntivirus_TentaMoverDeNovo()
        {
            string zip = _folder.Zip(ValidEntries);
            FileStream held = null;
            var installer = Installer(zip, onProgress: p =>
            {
                string extracted = Path.Combine(Work, "extraido", "PBSU V307", "GameAssembly.dll");
                if (held != null || p.Done != p.Total || p.Phase != GameInstallPhase.Extracting) return;
                held = new FileStream(extracted, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            });
            int retries = 0;
            installer.MoveRetryDelay = () =>
            {
                if (++retries == 2) held.Dispose();
                return TimeSpan.Zero;
            };

            installer.InstallFromZip(Target, zip);

            Assert.Equal(2, retries);
            Assert.True(Jogo.Valida(Target, new Catalogo()));
        }

        [Fact]
        public void DiscoFat32_EhRecusadoAntesDeBaixar()
        {
            string zip = _folder.Zip(ValidEntries);
            _driveFormat = "FAT32";
            var package = new GamePackage(new[] { "http://127.0.0.1:9/" }, 4_823_973_924, 1, Rede.Sha256(zip), "PBSU V307");
            var installer = new GameInstaller(new Catalogo { Package = package }, _log.Add, _ => { }, _cancel.Token) { DriveFormat = _ => _driveFormat };
            Assert.Equal(GameInstallError.UnsupportedDisk, ErrorOf(() => installer.InstallFromDownload(Target)));
            Assert.False(Directory.Exists(Work));
        }

        [Fact]
        public void SobraDeExtracao_EhApagadaAntesDeMedirOEspaco()
        {
            string zip = _folder.Zip(ValidEntries), leftover = Path.Combine(Work, "extraido");
            Directory.CreateDirectory(leftover);
            var installer = Installer(zip);
            installer.AvailableSpace = _ => Directory.Exists(leftover) ? 0 : long.MaxValue;

            installer.InstallFromZip(Target, zip);

            Assert.True(Jogo.Valida(Target, new Catalogo()));
        }

        [Fact]
        public void ParcialDeOutraVersaoDoJogo_EhApagado()
        {
            string zip = _folder.Zip(ValidEntries), old = Path.Combine(Work, "jogo-000000000000.parcial");
            Directory.CreateDirectory(Work);
            File.WriteAllBytes(old, new byte[40]);
            using (var server = new FakeFileServer(Serving(zip)))
            {
                Installer(zip, server.Url).InstallFromDownload(Target);
                Assert.Equal(new long[] { 0 }, server.RequestedOffsets);
            }
            Assert.False(Directory.Exists(Work));
        }

        [Fact]
        public void PrimeiraFonteCorrompida_UsaASegunda()
        {
            string zip = _folder.Zip(ValidEntries);
            using (var bad = new FakeFileServer(_ => FakeFileServer.Range(new byte[new FileInfo(zip).Length], 0)))
            using (var good = new FakeFileServer(Serving(zip)))
            {
                Installer(zip, new[] { bad.Url, good.Url }).InstallFromDownload(Target);
                Assert.Single(bad.RequestedOffsets);
            }
            Assert.True(Jogo.Valida(Target, new Catalogo()));
        }

        [Fact]
        public void PrimeiraFonteBloqueada_ASegundaContinuaDoMesmoPonto()
        {
            string zip = _folder.Zip(ValidEntries);
            using (var first = new FakeFileServer(from => FakeFileServer.Range(File.ReadAllBytes(zip), from, 100), _ => new FakeReply { ContentType = "text/html" }))
            using (var second = new FakeFileServer(Serving(zip)))
            {
                Installer(zip, new[] { first.Url, second.Url }).InstallFromDownload(Target);
                Assert.Equal(new long[] { 100 }, second.RequestedOffsets);
            }
            Assert.True(Jogo.Valida(Target, new Catalogo()));
        }

        [Fact]
        public void ZipDoJogadorInexistenteOuEmUso_TemMotivo()
        {
            string zip = _folder.Zip(ValidEntries);
            Assert.Equal(GameInstallError.FileUnavailable, ErrorOf(() => Installer(zip).InstallFromZip(Target, zip + ".nao-existe")));
            var installer = Installer(zip);
            using (new FileStream(zip, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Equal(GameInstallError.FileUnavailable, ErrorOf(() => installer.InstallFromZip(Target, zip)));
        }

        [Fact]
        public void ParcialPresoNoFim_NaoTransformaSucessoEmErro()
        {
            string zip = _folder.Zip(ValidEntries);
            FileStream held = null;
            using (var server = new FakeFileServer(Serving(zip)))
                Installer(zip, server.Url, p =>
                {
                    if (p.Phase == GameInstallPhase.Extracting && held == null)
                        held = new FileStream(PartialOf(zip), FileMode.Open, FileAccess.Read, FileShare.Read);
                }).InstallFromDownload(Target);
            held.Dispose();

            Assert.True(Jogo.Valida(Target, new Catalogo()));
            Assert.Contains(_log, l => l.Contains("temporário"));
        }

        [Fact]
        public void PastaQueGanhouArquivoDuranteAInstalacao_NaoEhApagada()
        {
            string zip = _folder.Zip(ValidEntries), mine = Path.Combine(Target, "meu.txt");
            var installer = Installer(zip, onProgress: p => { Directory.CreateDirectory(Target); File.WriteAllText(mine, "não apagar"); });
            Assert.Equal(GameInstallError.FileUnavailable, ErrorOf(() => installer.InstallFromZip(Target, zip)));
            Assert.Equal("não apagar", File.ReadAllText(mine));
        }

        [Fact]
        public void Progresso_NaoAvisaACadaPedaco()
        {
            string zip = _folder.Zip(ValidEntries);
            var installer = Installer(zip);
            installer.ProgressInterval = TimeSpan.FromHours(1);
            installer.InstallFromZip(Target, zip);
            Assert.Equal(new[] { GameInstallPhase.Verifying, GameInstallPhase.Extracting, GameInstallPhase.Extracting }, _phases);
        }

        [Fact]
        public void CatalogoSemPacote_NaoCriaOInstalador()
            => Assert.Throws<ArgumentException>(() => new GameInstaller(new Catalogo(), _log.Add, _ => { }, _cancel.Token));
    }

    public class DiskSpaceTests
    {
        [Theory]
        [InlineData("NTFS", 5_000_000_000, true)]
        [InlineData("exFAT", 5_000_000_000, true)]
        [InlineData("FAT32", 5_000_000_000, false)]
        [InlineData("FAT32", 1_000, true)]
        public void Fat32NaoAceitaArquivoDe4GB(string format, long size, bool fits) => Assert.Equal(fits, DiskSpace.FitsInFormat(format, size));

        [Fact]
        public void LeODiscoDaPasta()
        {
            Assert.True(DiskSpace.AvailableAt(Path.GetTempPath()) >= 0);
            Assert.NotEmpty(DiskSpace.FormatAt(Path.GetTempPath()));
        }
    }

    public class GamePackageTests
    {
        const string Valid = "{\"urls\":[\"http://sem-seguranca/x.zip\",\"https://exemplo/x.zip\",3],\"tamanho\":10,\"tamanho_extraido\":20,"
            + "\"sha256\":\"85ae7ed7cca4cacd52fd65c1935bb4583bbc84198fb18770a61fdd5ef026a9c3\",\"pasta\":\"PBSU V307\"}";

        [Fact]
        public void LeOPacoteESoAceitaHttps()
        {
            var package = GamePackage.From(Json.Ler(Valid));
            Assert.Equal(new[] { "https://exemplo/x.zip" }, package.Urls);
            Assert.Equal(10, package.Size);
            Assert.Equal(20, package.ExtractedSize);
        }

        [Theory]
        [InlineData("\"tamanho\":10", "\"tamanho\":0")]
        [InlineData("\"tamanho\":10", "\"tamanho\":1.5")]
        [InlineData("\"tamanho_extraido\":20", "\"x\":20")]
        [InlineData("85ae", "zzzz")]
        [InlineData("85ae", "")]
        [InlineData("https://", "ftp://")]
        [InlineData("PBSU V307", "../fora")]
        [InlineData("PBSU V307", "..")]
        [InlineData("PBSU V307", "")]
        public void PacoteIncompleto_NaoEhOferecido(string original, string replacement)
            => Assert.Null(GamePackage.From(Json.Ler(Valid.Replace(original, replacement))));

        [Fact]
        public void CatalogoDoRepositorio_TemOPacoteDoJogo()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\..\catalogo.json");
            var package = Catalogo.Ler(File.ReadAllText(path)).Package;
            Assert.Equal(4823973924, package.Size);
            Assert.Equal("PBSU V307", package.GameFolder);
        }

        [Fact]
        public void CatalogoSemPacote_ContinuaValido() => Assert.Null(Catalogo.Ler("{\"jogo\":{}}").Package);
    }
}
