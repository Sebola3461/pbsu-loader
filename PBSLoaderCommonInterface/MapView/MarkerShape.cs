namespace PBSLoaderCommonInterface.MapView
{
    /// <summary>Seta de posição, apontando para o norte. É branca para receber a cor de quem ela marca.</summary>
    internal static class MarkerShape
    {
        const int Samples = 4;
        static readonly (float X, float Y)[] Outline = { (0.5f, 0.98f), (0.88f, 0.06f), (0.5f, 0.27f), (0.12f, 0.06f) };

        /// <summary>RGBA com a primeira linha embaixo; o alfa suaviza a borda.</summary>
        internal static byte[] Arrow(int side)
        {
            var pixels = new byte[side * side * 4];
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    int o = (y * side + x) * 4;
                    pixels[o] = pixels[o + 1] = pixels[o + 2] = 255;
                    pixels[o + 3] = (byte)(CountInside(x, y, side) * 255 / (Samples * Samples));
                }
            return pixels;
        }

        static int CountInside(int x, int y, int side)
        {
            int inside = 0;
            for (int s = 0; s < Samples * Samples; s++)
                if (Contains((x + (s % Samples + 0.5f) / Samples) / side, (y + (s / Samples + 0.5f) / Samples) / side)) inside++;
            return inside;
        }

        static bool Contains(float x, float y)
        {
            bool inside = false;
            for (int i = 0, j = Outline.Length - 1; i < Outline.Length; j = i++)
            {
                (float X, float Y) a = Outline[i], b = Outline[j];
                if (a.Y > y != b.Y > y && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
            }
            return inside;
        }
    }
}
