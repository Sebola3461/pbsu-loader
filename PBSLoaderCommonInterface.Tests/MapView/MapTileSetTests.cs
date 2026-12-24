using System;
using System.Linq;
using System.Threading;
using PBSLoaderCommonInterface.MapView;
using Xunit;

namespace PBSLoaderCommonInterface.Tests.MapView
{
    public sealed class MapTileSetTests
    {
        const int Side = MapTileSet.TileSide;
        static readonly (byte, byte, byte) Background = (0, 0, 0);

        static MapImage Image(int width, int height, Func<int, int, (byte R, byte G, byte B)> pixel)
        {
            var rgb = new byte[width * height * 3];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int o = (y * width + x) * 3;
                    (rgb[o], rgb[o + 1], rgb[o + 2]) = pixel(x, y);
                }
            return new MapImage(width, height, new MapBounds(0, 0, width * 2, height * 2), rgb);
        }

        /// <summary>Primeira cor do bloco 4x4, que é a cor do bloco inteiro quando ele é liso.</summary>
        static (int R, int G, int B) BlockColor(MapTile tile, int x, int y)
        {
            int color = BitConverter.ToUInt16(tile.Chain, (y / 4 * (Side / 4) + x / 4) * 8);
            return (color >> 11 << 3, (color >> 5 & 63) << 2, (color & 31) << 3);
        }

        [Fact]
        public void EachTileHoldsItsPartOfTheMapAndTheEdgeIsBackground()
        {
            MapTileSet set = MapTileSet.From(Image(Side + 8, Side, (x, _) => x < Side ? ((byte)248, (byte)0, (byte)0) : ((byte)0, (byte)0, (byte)248)), Background, default);

            Assert.Equal(new[] { (0, 0), (1, 0) }, set.Tiles.Select(t => (t.Column, t.Row)));
            Assert.Equal((248, 0, 0), BlockColor(set.Tiles[0], Side - 1, 500));
            Assert.Equal((0, 0, 248), BlockColor(set.Tiles[1], 4, 500));
            Assert.Equal((0, 0, 0), BlockColor(set.Tiles[1], 8, 500));
            Assert.Equal(2f, set.MetresPerPixel);
        }

        [Fact]
        public void ChainHasEveryMipDownToOnePixel()
        {
            MapTileSet set = MapTileSet.From(Image(16, 16, (_, _) => (248, 248, 248)), (248, 248, 248), default);

            byte[] chain = Assert.Single(set.Tiles).Chain;
            Assert.Equal(Enumerable.Range(0, 11).Sum(level => (int)Math.Pow(Math.Max(1, (Side >> level) / 4), 2) * 8), chain.Length);
            Assert.Equal(0xFFFF, BitConverter.ToUInt16(chain, chain.Length - 8) | 0x0820);
        }

        [Fact]
        public void CancellationStopsTheCompression() =>
            Assert.Throws<OperationCanceledException>(() => MapTileSet.From(Image(16, 16, (_, _) => (1, 1, 1)), Background, new CancellationToken(true)));
    }
}
