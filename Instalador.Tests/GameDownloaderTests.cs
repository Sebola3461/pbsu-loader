using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;

namespace PbsuLoader.Testes
{
    public sealed class GameDownloaderTests : IDisposable
    {
        static readonly byte[] File1 = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 31 >> 3)).ToArray();
        readonly PastaDeTeste _folder = new PastaDeTeste();
        readonly List<string> _log = new List<string>();
        readonly CancellationTokenSource _cancel = new CancellationTokenSource();

        string Partial => Path.Combine(_folder.Raiz, "jogo.parcial");

        public void Dispose() { _folder.Dispose(); _cancel.Dispose(); }

        void Download(string url, Action<long> onReceived = null)
        {
            var package = new GamePackage(new[] { url }, File1.Length, 1, new string('0', 64), "Jogo");
            new GameDownloader(package, _log.Add, onReceived ?? (_ => { }), _cancel.Token) { RetryDelay = _ => TimeSpan.Zero }.Download(url, Partial);
        }

        static Func<long, FakeReply> Whole => from => FakeFileServer.Range(File1, from);
        static Func<long, FakeReply> CutAfter(int bytes) => from => FakeFileServer.Range(File1, from, bytes);
        static Func<long, FakeReply> Html => _ => new FakeReply { ContentType = "text/html; charset=utf-8", Body = new byte[2000] };
        static Func<long, FakeReply> Status(int status) => _ => new FakeReply { Status = status };

        [Fact]
        public void BaixaOArquivoInteiroEInformaOProgresso()
        {
            long last = 0;
            using (var server = new FakeFileServer(Whole)) Download(server.Url, received => last = received);

            Assert.Equal(File1, File.ReadAllBytes(Partial));
            Assert.Equal(File1.Length, last);
        }

        [Fact]
        public void ConexaoCortada_ContinuaDeOndeParou()
        {
            using (var server = new FakeFileServer(CutAfter(100_000), Whole))
            {
                Download(server.Url);
                Assert.Equal(new long[] { 0, 100_000 }, server.RequestedOffsets);
            }
            Assert.Equal(File1, File.ReadAllBytes(Partial));
        }

        [Fact]
        public void ParcialDeOutraExecucao_EhAproveitado()
        {
            File.WriteAllBytes(Partial, File1.Take(250_000).ToArray());
            using (var server = new FakeFileServer(Whole))
            {
                Download(server.Url);
                Assert.Equal(new long[] { 250_000 }, server.RequestedOffsets);
            }
            Assert.Equal(File1, File.ReadAllBytes(Partial));
        }

        [Fact]
        public void ParcialJaCompleto_NaoVaiARede()
        {
            File.WriteAllBytes(Partial, File1);
            using (var server = new FakeFileServer(Whole))
            {
                Download(server.Url);
                Assert.Empty(server.RequestedOffsets);
            }
        }

        [Fact]
        public void ParcialMaiorQueOArquivo_Recomeca()
        {
            File.WriteAllBytes(Partial, new byte[File1.Length + 10]);
            using (var server = new FakeFileServer(Whole)) Download(server.Url);
            Assert.Equal(File1, File.ReadAllBytes(Partial));
        }

        static Func<long, FakeReply> IgnoresResume => _ => FakeFileServer.Range(File1, 0);

        [Fact]
        public void ServidorQueSempreIgnoraARetomada_RecomecaDoZeroNaTerceiraVez()
        {
            File.WriteAllBytes(Partial, new byte[1000]);
            using (var server = new FakeFileServer(IgnoresResume))
            {
                Download(server.Url);
                Assert.Equal(new long[] { 1000, 1000, 1000 }, server.RequestedOffsets);
            }
            Assert.Equal(File1, File.ReadAllBytes(Partial));
        }

        [Fact]
        public void RecomecoNoMeio_NaoGastaAsTentativasDaProximaQueda()
        {
            File.WriteAllBytes(Partial, new byte[1000]);
            Func<long, FakeReply> restartsAndCuts = _ => FakeFileServer.Range(File1, 0, 200_000);
            using (var server = new FakeFileServer(IgnoresResume, IgnoresResume, restartsAndCuts, IgnoresResume, Whole))
            {
                Download(server.Url);
                Assert.Equal(new long[] { 1000, 1000, 1000, 200_000, 200_000 }, server.RequestedOffsets);
            }
            Assert.Equal(File1, File.ReadAllBytes(Partial));
        }

        [Fact]
        public void ServidorQueIgnoraARetomadaUmaVez_NaoPerdeOQueJaBaixou()
        {
            File.WriteAllBytes(Partial, File1.Take(250_000).ToArray());
            long lowest = long.MaxValue;
            using (var server = new FakeFileServer(IgnoresResume, Whole))
            {
                Download(server.Url, received => lowest = Math.Min(lowest, received));
                Assert.Equal(new long[] { 250_000, 250_000 }, server.RequestedOffsets);
            }
            Assert.Equal(250_000, lowest);
            Assert.Equal(File1, File.ReadAllBytes(Partial));
        }

        [Fact]
        public void PaginaDeAvisoNoLugarDoZip_ViraFonteBloqueadaEGuardaOParcial()
        {
            File.WriteAllBytes(Partial, File1.Take(5000).ToArray());
            using (var server = new FakeFileServer(Html))
            {
                var e = Assert.Throws<GameInstallException>(() => Download(server.Url));
                Assert.Equal(GameInstallError.SourceBlocked, e.Error);
                Assert.Single(server.RequestedOffsets);
            }
            Assert.Equal(5000, new FileInfo(Partial).Length);
        }

        [Theory]
        [InlineData(403)]
        [InlineData(404)]
        [InlineData(429)]
        public void RecusaDoServidor_NaoInsiste(int status)
        {
            using (var server = new FakeFileServer(Status(status)))
            {
                Assert.Equal(GameInstallError.SourceBlocked, Assert.Throws<GameInstallException>(() => Download(server.Url)).Error);
                Assert.Single(server.RequestedOffsets);
            }
        }

        [Fact]
        public void ErroPassageiroDoServidor_TentaDeNovo()
        {
            using (var server = new FakeFileServer(Status(503), Status(408), Whole)) Download(server.Url);
            Assert.Equal(File1, File.ReadAllBytes(Partial));
        }

        [Fact]
        public void SemProgressoVariasVezes_DesisteComFalhaDeRede()
        {
            using (var server = new FakeFileServer(Status(500)))
            {
                Assert.Equal(GameInstallError.NetworkFailure, Assert.Throws<GameInstallException>(() => Download(server.Url)).Error);
                Assert.Equal(6, server.RequestedOffsets.Count);
            }
        }

        [Fact]
        public void ArquivoDeOutroTamanho_NaoEhGravado()
        {
            using (var server = new FakeFileServer(_ => new FakeReply { Body = new byte[10] }))
                Assert.Equal(GameInstallError.SourceChanged, Assert.Throws<GameInstallException>(() => Download(server.Url)).Error);
            Assert.Equal(0, new FileInfo(Partial).Length);
        }

        [Theory]
        [InlineData("Content-Range: bytes 7-299999/300000\r\n")]
        [InlineData("Content-Range: bytes 1000-299999/999\r\n")]
        [InlineData("")]
        public void RetomadaComFaixaErrada_NaoEhEmendada(string header)
        {
            File.WriteAllBytes(Partial, new byte[1000]);
            using (var server = new FakeFileServer(_ => new FakeReply { Status = 206, ExtraHeaders = header, Body = new byte[10] }))
                Assert.Equal(GameInstallError.SourceChanged, Assert.Throws<GameInstallException>(() => Download(server.Url)).Error);
            Assert.Equal(1000, new FileInfo(Partial).Length);
        }

        [Fact]
        public void Cancelar_ParaEGuardaOParcial()
        {
            using (var server = new FakeFileServer(CutAfter(100_000)))
                Assert.Throws<OperationCanceledException>(() => Download(server.Url, received => { if (received > 0) _cancel.Cancel(); }));
            Assert.True(new FileInfo(Partial).Length > 0);
        }

        [Fact]
        public void RespostaSemTamanho_NaoApagaOParcial()
        {
            File.WriteAllBytes(Partial, new byte[1000]);
            using (var server = new FakeFileServer(_ => new FakeReply { ContentType = "text/plain", DeclaredLength = -1, Body = new byte[10] }))
                Assert.Equal(GameInstallError.SourceChanged, Assert.Throws<GameInstallException>(() => Download(server.Url)).Error);
            Assert.Equal(1000, new FileInfo(Partial).Length);
        }

        [Fact]
        public void ParcialEmUso_NaoViraQuedaDeConexao()
        {
            using (var server = new FakeFileServer(Whole))
            using (new FileStream(Partial, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Equal(GameInstallError.FileUnavailable, Assert.Throws<GameInstallException>(() => Download(server.Url)).Error);
                Assert.Empty(server.RequestedOffsets);
            }
        }

        [Fact]
        public void EsperaEntreTentativas_CresceAteOTeto()
        {
            var package = new GamePackage(new[] { "http://127.0.0.1/" }, 1, 1, "", "Jogo");
            var delay = new GameDownloader(package, _log.Add, _ => { }, _cancel.Token).RetryDelay;
            Assert.Equal(new[] { 2d, 4d, 30d }, new[] { 1, 2, 9 }.Select(f => delay(f).TotalSeconds));
        }
    }
}
