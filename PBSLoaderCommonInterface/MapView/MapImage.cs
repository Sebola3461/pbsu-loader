using System;

namespace PBSLoaderCommonInterface.MapView
{
    /// <summary>Retângulo do mapa em metros, no plano XZ do jogo.</summary>
    internal readonly record struct MapBounds(float MinX, float MinZ, float MaxX, float MaxZ)
    {
        internal float Width => MaxX - MinX;
        internal float Depth => MaxZ - MinZ;

        internal MapBounds Union(MapBounds other) =>
            new(MathF.Min(MinX, other.MinX), MathF.Min(MinZ, other.MinZ), MathF.Max(MaxX, other.MaxX), MathF.Max(MaxZ, other.MaxZ));

        internal MapBounds Expand(float metres) => new(MinX - metres, MinZ - metres, MaxX + metres, MaxZ + metres);
    }

    /// <summary>Mapa visto de cima em RGB de 8 bits, com a primeira linha no sul (a ordem do Texture2D).</summary>
    internal sealed record MapImage(int Width, int Height, MapBounds Bounds, byte[] Rgb)
    {
        internal const int BytesPerPixel = 3;

        /// <summary>Posição na imagem de 0 a 1 a partir do canto sudoeste; fora dessa faixa, o ponto está fora do mapa.</summary>
        internal (float X, float Y) ToNormalized(float worldX, float worldZ) =>
            ((worldX - Bounds.MinX) / Bounds.Width, (worldZ - Bounds.MinZ) / Bounds.Depth);
    }
}
