using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using PBSLoaderCommonInterface.MapView;
using Xunit;

namespace PBSLoaderCommonInterface.Tests.MapView
{
    public sealed class MapImageJobTests : IDisposable
    {
        readonly MapFixture _map = new();
        readonly ConcurrentQueue<string> _log = new();

        public MapImageJobTests() => SaveMap(100);

        public void Dispose() => _map.Dispose();

        void SaveMap(byte gray) => MapFixture.Ground(new ThreeDsWriter().Material("chao", (gray, gray, gray)), "chao").Save(_map.Model);

        string CacheFile => Directory.GetFiles(Path.Combine(_map.Root, "cache")).Single();

        int TimesDrawn => _log.Count(line => line.Contains("desenhando"));

        MapTileSet Run(string name = "Cidade", MapImageCache cache = null)
        {
            using var job = new MapImageJob(_map.Maps, name, cache ?? _map.Cache, _log.Enqueue);
            Assert.True(SpinWait.SpinUntil(() => job.State != MapImageState.Drawing, TimeSpan.FromSeconds(20)));
            Assert.Equal(name, job.MapName);
            Assert.Equal(job.Tiles != null ? MapImageState.Ready : MapImageState.Unavailable, job.State);
            return job.Tiles;
        }

        [Fact]
        public void SecondLoadComesFromDiskWithTheSamePixels()
        {
            MapTileSet drawn = Run();
            MapTileSet read = Run();

            Assert.Equal(Assert.Single(drawn.Tiles).Chain, Assert.Single(read.Tiles).Chain);
            Assert.Equal(drawn.Bounds, read.Bounds);
            Assert.Equal(1, TimesDrawn);
            Assert.Contains("pronto em", _log.Last());
        }

        [Fact]
        public void ChangedMapIsDrawnAgainOverTheOldFile()
        {
            byte[] before = Run().Tiles[0].Chain;
            SaveMap(180);
            File.SetLastWriteTimeUtc(_map.Model, DateTime.UtcNow.AddMinutes(5));

            Assert.NotEqual(before, Run().Tiles[0].Chain);
            Assert.NotNull(CacheFile);
        }

        [Fact]
        public void NewTextureInvalidatesTheImage()
        {
            byte[] before = Run().Tiles[0].Chain;
            _map.Texture("chao.bmp", 4, 4, (_, _) => (10, 20, 30));

            Assert.NotEqual(before, Run().Tiles[0].Chain);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(6)]
        [InlineData(90)]
        public void CutCacheFileIsReplaced(int keptBytes)
        {
            Run();
            File.WriteAllBytes(CacheFile, File.ReadAllBytes(CacheFile)[..keptBytes]);

            Assert.NotNull(Run());
            Assert.Equal(2, TimesDrawn);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(4)]
        [InlineData(41)]
        [InlineData(45)]
        public void CacheFileWithForeignHeaderIsReplaced(int offset)
        {
            Run();
            byte[] bytes = File.ReadAllBytes(CacheFile);
            bytes[offset + 3] = 0x7F;
            File.WriteAllBytes(CacheFile, bytes);

            Assert.NotNull(Run());
            Assert.Equal(2, TimesDrawn);
        }

        [Fact]
        public void ChangedRouteMarkersRedrawTheMap()
        {
            Run();
            string stops = Path.Combine(Path.GetDirectoryName(_map.Model), "busstops");
            Directory.CreateDirectory(stops);
            File.WriteAllText(Path.Combine(stops, "ponto.txt"), "prefix=ponto\n");

            Run();

            Assert.Equal(2, TimesDrawn);
        }

        [Fact]
        public void CacheFileWithBrokenTextLengthIsReplaced()
        {
            Run();
            byte[] bytes = File.ReadAllBytes(CacheFile);
            for (int i = 8; i < 14; i++) bytes[i] = 0xFF;
            File.WriteAllBytes(CacheFile, bytes);

            Assert.NotNull(Run());
            Assert.Equal(2, TimesDrawn);
        }

        [Fact]
        public void ImageIsKeptWhenItCannotBeSaved()
        {
            string blocked = Path.Combine(_map.Root, "arquivo");
            File.WriteAllText(blocked, "");

            Assert.NotNull(Run(cache: new MapImageCache(blocked)));
            Assert.Single(_log, line => line.Contains("sem espaço ou permissão"));
        }

        [Fact]
        public void MapWithoutModFilesHasNoImage()
        {
            Assert.Null(Run("Mapa do jogo"));
            Assert.Empty(_log);
        }

        [Fact]
        public void UnreadableModelIsReportedAndDoesNotThrow()
        {
            using FileStream locked = new(_map.Model, FileMode.Open, FileAccess.Read, FileShare.None);

            Assert.Null(Run());
            Assert.Contains("não pôde ser desenhado", _log.Last());
        }

        [Fact]
        public void MapWithoutDetailHasNoImage()
        {
            new ThreeDsWriter().Floor("pouco", null, 0, 0, 5, 5, 0).Save(_map.Model);

            Assert.Null(Run());
        }

        [Fact]
        public void DisposedJobEndsWithoutImage()
        {
            using var gate = new ManualResetEventSlim();
            var job = new MapImageJob(_map.Maps, "Cidade", _map.Cache, _ => gate.Wait());
            job.Dispose();
            gate.Set();

            Assert.True(SpinWait.SpinUntil(() => job.State != MapImageState.Drawing, TimeSpan.FromSeconds(20)));
        }
    }
}
