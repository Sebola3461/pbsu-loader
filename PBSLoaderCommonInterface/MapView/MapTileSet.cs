using System;
using System.Collections.Generic;
using System.Threading;
using PBSLoaderCommonMultiplayer.Protocol.Visual;

namespace PBSLoaderCommonInterface.MapView
{
    /// <summary>Um quadrado do mapa em BC1 com todos os mips, pronto para virar textura.</summary>
    internal sealed record MapTile(int Column, int Row, byte[] Chain);

    /// <summary>
    /// A imagem do mapa dividida em quadrados para subir à placa de vídeo aos poucos. O que sobra nos quadrados da
    /// borda norte e leste fica na cor de fundo.
    /// </summary>
    internal sealed class MapTileSet
    {
        internal const int TileSide = 1024;

        MapTileSet(MapImage image, IReadOnlyList<MapTile> tiles)
        {
            Bounds = image.Bounds;
            MetresPerPixel = image.Bounds.Width / image.Width;
            Tiles = tiles;
        }

        internal MapBounds Bounds { get; }
        internal float MetresPerPixel { get; }
        internal IReadOnlyList<MapTile> Tiles { get; }

        internal static MapTileSet From(MapImage image, (byte R, byte G, byte B) background, CancellationToken cancellation)
        {
            var tiles = new List<MapTile>();
            var pixels = new byte[TileSide * TileSide * 4];
            for (int row = 0; row * TileSide < image.Height; row++)
                for (int column = 0; column * TileSide < image.Width; column++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    CopyTile(image, column * TileSide, row * TileSide, background, pixels);
                    tiles.Add(new MapTile(column, row, Compress(pixels)));
                }
            return new MapTileSet(image, tiles);
        }

        static void CopyTile(MapImage image, int left, int bottom, (byte R, byte G, byte B) background, byte[] pixels)
        {
            for (int y = 0; y < TileSide; y++)
                for (int x = 0; x < TileSide; x++)
                {
                    int target = (y * TileSide + x) * 4;
                    bool inside = left + x < image.Width && bottom + y < image.Height;
                    int source = inside ? ((bottom + y) * image.Width + left + x) * MapImage.BytesPerPixel : 0;
                    (pixels[target], pixels[target + 1], pixels[target + 2]) =
                        inside ? (image.Rgb[source], image.Rgb[source + 1], image.Rgb[source + 2]) : background;
                    pixels[target + 3] = 255;
                }
        }

        static byte[] Compress(byte[] pixels)
        {
            var chain = new byte[ChainBytes()];
            byte[] level = pixels;
            int offset = 0;
            for (int side = TileSide; side >= 1; side /= 2)
            {
                int length = LevelBytes(side);
                Bc1Encoder.EncodeLevel(level, side, side, chain.AsSpan(offset, length));
                offset += length;
                if (side > 1) level = Bc1Encoder.DownsampleBox(level, side, side, side / 2, side / 2);
            }
            return chain;
        }

        static int ChainBytes()
        {
            int total = 0;
            for (int side = TileSide; side >= 1; side /= 2) total += LevelBytes(side);
            return total;
        }

        static int LevelBytes(int side)
        {
            int blocks = Math.Max(1, side / 4);
            return blocks * blocks * 8;
        }
    }
}
