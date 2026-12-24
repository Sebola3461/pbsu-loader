using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using PBSLoaderCommonInterface.MapView;
using Xunit;

namespace PBSLoaderCommonInterface.Tests.MapView
{
    public sealed class MapImageBuilderTests : IDisposable
    {
        static readonly (byte, byte, byte) Gray = (100, 100, 100);
        static readonly (byte, byte, byte) Red = (200, 0, 0);
        static readonly (byte, byte, byte) Blue = (0, 0, 200);
        static readonly (byte, byte, byte) Background = (24, 28, 33);

        readonly MapFixture _map = new();
        readonly List<string> _log = new();

        public void Dispose() => _map.Dispose();

        static ThreeDsWriter Colors() => new ThreeDsWriter().Material("chao", Gray).Material("vermelho", Red).Material("azul", Blue);

        MapImage Build(ThreeDsWriter writer)
        {
            writer.Save(_map.Model);
            return MapImageBuilder.Build(_map.Source, workers: 1, _log.Add, CancellationToken.None);
        }

        [Fact]
        public void HigherSurfaceCoversLowerOneWhateverTheOrder()
        {
            MapImage image = Build(MapFixture.Ground(Colors().Floor("teto", "vermelho", 10, 10, 30, 30, 8), "chao").Floor("baixo", "azul", 50, 50, 70, 70, -2));

            Assert.Equal(Red, MapFixture.PixelAt(image, 20, 20));
            Assert.Equal(Gray, MapFixture.PixelAt(image, 60, 60));
        }

        [Fact]
        public void NorthAndEastKeepTheirSides()
        {
            MapImage image = Build(MapFixture.Ground(Colors(), "chao").Floor("leste", "vermelho", 80, 10, 95, 25, 1).Floor("norte", "azul", 10, 80, 25, 95, 1));

            Assert.Equal(Red, MapFixture.PixelAt(image, 88, 18));
            Assert.Equal(Blue, MapFixture.PixelAt(image, 18, 88));
        }

        [Fact]
        public void FacesTurnedDownAndWallsAreIgnored()
        {
            MapImage image = Build(MapFixture.Ground(Colors(), "chao").Floor("forro", "vermelho", 10, 10, 30, 30, 5, facingUp: false)
                .Mesh("parede", "azul", new[] { (50f, 50f, 0f), (70f, 50f, 0f), (70f, 50.5f, 30f) }, new ushort[] { 0, 1, 2 }));

            Assert.Equal(Gray, MapFixture.PixelAt(image, 20, 20));
            Assert.Equal(Gray, MapFixture.PixelAt(image, 66, 50.2f));
        }

        [Theory]
        [InlineData("_gps_LINHA 10_")]
        [InlineData("ponto01_trigger")]
        [InlineData("carro_rand_50_")]
        public void ObjectsThePlayerDoesNotSeeStayOut(string name)
        {
            MapImage image = Build(MapFixture.Ground(Colors(), "chao").Floor(name, "vermelho", 10, 10, 30, 30, 5));

            Assert.Equal(Gray, MapFixture.PixelAt(image, 20, 20));
        }

        [Fact]
        public void MostlyTransparentMaterialShowsWhatIsBelow()
        {
            MapImage image = Build(MapFixture.Ground(Colors().Material("vidro", Blue, transparencyPercent: 80), "chao").Floor("cobertura", "vidro", 10, 10, 30, 30, 5));

            Assert.Equal(Gray, MapFixture.PixelAt(image, 20, 20));
        }

        [Fact]
        public void HorizonPlaneDoesNotStretchTheFrame()
        {
            MapImage image = Build(MapFixture.Ground(Colors(), "chao").Floor("base", "azul", -12000, -12000, 12000, 12000, -12));

            Assert.InRange(image.Bounds.Width, 100, 400);
            Assert.Equal(Blue, MapFixture.PixelAt(image, image.Bounds.MinX + 5, image.Bounds.MinZ + 5));
        }

        [Fact]
        public void LongNarrowMapKeepsTheSameScaleOnBothAxes()
        {
            MapImage image = new TopViewRasterizer(new MapBounds(-70, 0, 70, 20040), 20040f / 4096, Background).ToImage();

            Assert.Equal(image.Bounds.Width / image.Width, image.Bounds.Depth / image.Height, 0.0005f);
        }

        [Fact]
        public void TransparentStripDoesNotStretchTheFrame()
        {
            MapImage plain = Build(MapFixture.Ground(Colors(), "chao"));
            MapImage withStrip = Build(MapFixture.Ground(Colors().Material("limite", Blue, transparencyPercent: 100), "chao").Floor("barreira", "limite", 100, 0, 2000, 60, 0));

            Assert.Equal(plain.Bounds, withStrip.Bounds);
        }

        [Fact]
        public void EmptyAreaKeepsTheBackground()
        {
            MapImage image = Build(MapFixture.Ground(Colors(), "chao"));

            Assert.Equal(Background, MapFixture.PixelAt(image, image.Bounds.MinX + 5, image.Bounds.MinZ + 5));
        }

        [Fact]
        public void TextureColorsFollowTheUvMapping()
        {
            _map.Texture("telhado.bmp", 64, 64, (x, _) => x < 32 ? Red : Blue);

            MapImage image = Build(MapFixture.Ground(Colors().Material("telhado.001telhado.bmp.001"), "chao").Floor("casa", "telhado.001telhado.bmp.001", 20, 20, 60, 60, 4));

            Assert.Equal(Red, MapFixture.PixelAt(image, 25, 40));
            Assert.Equal(Blue, MapFixture.PixelAt(image, 55, 40));
        }

        [Fact]
        public void RepeatedFineTextureIsAveragedInsteadOfFlickering()
        {
            _map.Texture("xadrez.bmp", 128, 128, (x, y) => (x + y) % 2 == 0 ? ((byte)200, (byte)200, (byte)200) : ((byte)0, (byte)0, (byte)0));

            MapImage image = Build(MapFixture.Ground(Colors().Material("xadrez"), "chao").Floor("piso", "xadrez", 10, 10, 26, 26, 1));

            (byte r, _, _) = MapFixture.PixelAt(image, 18, 18);
            Assert.InRange(r, 90, 110);
        }

        [Fact]
        public void UnknownMaterialAndMissingGroupStillAppear()
        {
            MapImage image = Build(MapFixture.Ground(Colors(), "chao").Floor("a", "inexistente", 10, 10, 30, 30, 1).Floor("b", null, 50, 50, 70, 70, 1));

            Assert.Equal((128, 128, 128), MapFixture.PixelAt(image, 20, 20));
            Assert.Equal((128, 128, 128), MapFixture.PixelAt(image, 60, 60));
        }

        [Fact]
        public void BrokenValuesAndTruncatedObjectsDoNotStopTheMap()
        {
            ThreeDsWriter writer = MapFixture.Ground(Colors(), "chao")
                .Mesh("invalido", "vermelho", new[] { (float.NaN, 0f, 5f), (float.PositiveInfinity, 9f, 5f), (30f, 30f, 5f) }, new ushort[] { 0, 1, 2 })
                .Mesh("indice", "vermelho", new[] { (0f, 0f, 5f), (9f, 0f, 5f), (9f, 9f, 5f) }, new ushort[] { 0, 1, 40 })
                .Raw(0x4000, new byte[] { (byte)'x', 0, 0x00, 0x41, 0x0A, 0, 0, 0, 0x10, 0x41 })
                .Raw(0x1234, new byte[3]);

            Assert.Equal(Gray, MapFixture.PixelAt(Build(writer), 20, 20));
        }

        [Fact]
        public void RouteAndBusStopMarkersStayOut()
        {
            string tile = Path.GetDirectoryName(_map.Model);
            foreach ((string folder, string prefix) in new[] { ("aivehicles", "trafego 1"), ("aipeople", "calcada"), ("busstops", "ponto") })
            {
                Directory.CreateDirectory(Path.Combine(tile, folder));
                File.WriteAllText(Path.Combine(tile, folder, "rota.txt"), $"[from_3d]\nreadFrom3D=1\nprefix={prefix}\n");
            }

            MapImage image = Build(MapFixture.Ground(Colors(), "chao")
                .Floor("trafego 1.007", "vermelho", 10, 10, 20, 20, 1).Floor("Calcada", "vermelho", 30, 30, 40, 40, 1).Floor("PONTO.000", "vermelho", 30, 10, 40, 20, 1)
                .Floor("trafego 12.001", "azul", 50, 50, 60, 60, 1).Floor("calcada.praca", "azul", 70, 70, 80, 80, 1));

            Assert.Equal(Gray, MapFixture.PixelAt(image, 15, 15));
            Assert.Equal(Gray, MapFixture.PixelAt(image, 35, 35));
            Assert.Equal(Gray, MapFixture.PixelAt(image, 35, 15));
            Assert.Equal(Blue, MapFixture.PixelAt(image, 55, 55));
            Assert.Equal(Blue, MapFixture.PixelAt(image, 75, 75));
        }

        [Fact]
        public void SameMaterialNameKeepsTheColorOfEachFile()
        {
            new ThreeDsWriter().Material("chao", Blue).Floor("praca", "chao", 10, 10, 30, 30, 2).Save(Path.Combine(Path.GetDirectoryName(_map.Model), "outro.3ds"));

            MapImage image = Build(MapFixture.Ground(Colors(), "chao"));

            Assert.Equal(Blue, MapFixture.PixelAt(image, 20, 20));
            Assert.Equal(Gray, MapFixture.PixelAt(image, 60, 60));
        }

        [Fact]
        public void TextureWithoutReaderFallsBackToTheMaterialColorAndIsReported()
        {
            File.WriteAllBytes(Path.Combine(_map.Textures, "foto.png"), new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 });

            MapImage image = Build(MapFixture.Ground(Colors().Material("foto", Red), "chao").Floor("placa", "foto", 10, 10, 30, 30, 2));

            Assert.Equal(Red, MapFixture.PixelAt(image, 20, 20));
            Assert.Contains("foto.png", Assert.Single(_log));
        }

        [Fact]
        public void TextureStretchedOverTheGroundKeepsItsDetail()
        {
            _map.Texture("satelite.bmp", 512, 512, (x, _) => x / 2 % 2 == 0 ? Red : Blue);

            MapImage image = Build(MapFixture.Ground(Colors().Material("satelite", texture: "satelite.bmp"), "chao").Floor("foto", "satelite", 0, 0, 200, 200, 1));

            for (float x = 90; x < 110; x += 0.5f) Assert.Contains(MapFixture.PixelAt(image, x, 100), new[] { Red, Blue });
        }

        [Theory]
        [InlineData(0x3D3D)]
        [InlineData(0x4000)]
        [InlineData(0xAFFF)]
        public void EndlesslyNestedBlocksDoNotBreakTheReader(int outer)
        {
            MapImage image = Build(MapFixture.Ground(Colors().Raw((ushort)outer, Nested((ushort)outer, 200_000)), "chao"));

            Assert.Equal(Gray, MapFixture.PixelAt(image, 50, 50));
        }

        static byte[] Nested(ushort outer, int levels)
        {
            // O objeto tem o nome (vazio) antes dos sub-blocos.
            int name = outer == 0x4000 ? 1 : 0;
            ushort inner = outer switch { 0x4000 => 0x4100, 0xAFFF => 0xA200, _ => outer };
            var content = new byte[name + levels * 6];
            for (int i = 0; i < levels; i++)
            {
                int start = name + i * 6;
                BitConverter.TryWriteBytes(content.AsSpan(start), inner);
                BitConverter.TryWriteBytes(content.AsSpan(start + 2), content.Length - start);
            }
            return content;
        }

        [Fact]
        public void MapWithOnlyAHorizonHasNoImage()
        {
            Assert.Null(Build(Colors().Floor("horizonte", "chao", -12000, -12000, 12000, 12000, 0)));
        }

        [Fact]
        public void FileThatIsNotAModelIsIgnored()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_map.Model));
            File.WriteAllText(_map.Model, "isto não é um 3ds");

            Assert.Null(MapImageBuilder.Build(_map.Source, 1, _log.Add, CancellationToken.None));
        }

        [Fact]
        public void CancellationStopsTheWork()
        {
            MapFixture.Ground(Colors(), "chao").Save(_map.Model);

            Assert.ThrowsAny<OperationCanceledException>(() => MapImageBuilder.Build(_map.Source, 1, _log.Add, new CancellationToken(canceled: true)));
        }
    }
}
