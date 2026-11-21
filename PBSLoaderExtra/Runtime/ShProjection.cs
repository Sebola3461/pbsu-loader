using System;

namespace Extra.Runtime
{
    /// <summary>
    /// Harmônicos esféricos L2 de um cubemap, sem Unity (roda numa Task). Saída: os sete vetores que o ShadeSH9 do
    /// built-in lê (unity_SHAr/Ag/Ab, SHBr/Bg/Bb, SHC). O IL2CPP do jogo não tem SphericalHarmonicsL2 nem
    /// MaterialPropertyBlock.CopySHCoefficientArraysFrom, então a conversão é feita aqui.
    /// </summary>
    internal static class ShProjection
    {
        /// <summary>
        /// <paramref name="faces"/>: 6 faces na ordem do CubemapFace (+X, −X, +Y, −Y, +Z, −Z), cada uma size×size texels
        /// RGB lineares (3 floats por texel, linha 0 em cima). Volta 7 vetores (x, y, z, w) achatados em 28 floats.
        /// </summary>
        internal static float[] Project(float[][] faces, int size)
        {
            var sh = new double[3, 9];
            double weightSum = 0;
            Span<double> basis = stackalloc double[9];
            for (int f = 0; f < 6; f++)
            {
                var px = faces[f];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        // Centro do texel em [-1, 1] e o ângulo sólido dele (projeção do texel na esfera).
                        double u = (x + 0.5) / size * 2 - 1, v = (y + 0.5) / size * 2 - 1;
                        var (dx, dy, dz) = Direction(f, u, v);
                        double len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                        dx /= len; dy /= len; dz /= len;
                        double w = 4.0 / (size * size) / (len * len * len);
                        weightSum += w;
                        Basis(dx, dy, dz, basis);
                        int i = (y * size + x) * 3;
                        for (int c = 0; c < 3; c++)
                        {
                            double l = px[i + c];
                            if (double.IsNaN(l) || double.IsInfinity(l)) continue;
                            for (int k = 0; k < 9; k++) sh[c, k] += l * basis[k] * w;
                        }
                    }
            }
            // Normaliza pela soma real dos ângulos (4π na teoria), para o erro de discretização não virar brilho.
            double norm = 4 * Math.PI / weightSum;
            for (int c = 0; c < 3; c++) for (int k = 0; k < 9; k++) sh[c, k] *= norm;
            return ToShaderConstants(sh);
        }

        // Direção do texel (u, v) de cada face, na convenção de cubemap do D3D/Unity.
        static (double, double, double) Direction(int face, double u, double v) => face switch
        {
            0 => (1, -v, -u),
            1 => (-1, -v, u),
            2 => (u, 1, v),
            3 => (u, -1, -v),
            4 => (u, -v, 1),
            _ => (-u, -v, -1),
        };

        // Base real L2 (Y00, Y1-1, Y10, Y11, Y2-2, Y2-1, Y20, Y21, Y22).
        static void Basis(double x, double y, double z, Span<double> b)
        {
            b[0] = 0.282095;
            b[1] = 0.488603 * y; b[2] = 0.488603 * z; b[3] = 0.488603 * x;
            b[4] = 1.092548 * x * y; b[5] = 1.092548 * y * z; b[6] = 0.315392 * (3 * z * z - 1);
            b[7] = 1.092548 * x * z; b[8] = 0.546274 * (x * x - y * y);
        }

        // Convolução com o cosseno (A0 = π, A1 = 2π/3, A2 = π/4) dividida por π, como o ShadeSH9 espera: um ambiente
        // branco uniforme dá 1 em toda direção. Depois, os termos viram o polinômio em (x, y, z) que o shader avalia.
        static float[] ToShaderConstants(double[,] sh)
        {
            double[] band = { 1, 2.0 / 3, 2.0 / 3, 2.0 / 3, 0.25, 0.25, 0.25, 0.25, 0.25 };
            var o = new float[28];
            for (int c = 0; c < 3; c++)
            {
                double C(int k) => sh[c, k] * band[k];
                // SHA = (x, y, z, constante)
                o[c * 4 + 0] = (float)(C(3) * 0.488603);
                o[c * 4 + 1] = (float)(C(1) * 0.488603);
                o[c * 4 + 2] = (float)(C(2) * 0.488603);
                o[c * 4 + 3] = (float)(C(0) * 0.282095 - C(6) * 0.315392);
                // SHB = (xy, yz, zz, xz)
                o[12 + c * 4 + 0] = (float)(C(4) * 1.092548);
                o[12 + c * 4 + 1] = (float)(C(5) * 1.092548);
                o[12 + c * 4 + 2] = (float)(C(6) * 0.315392 * 3);
                o[12 + c * 4 + 3] = (float)(C(7) * 1.092548);
                // SHC = (x² − y²) por canal
                o[24 + c] = (float)(C(8) * 0.546274);
            }
            o[27] = 1;
            return o;
        }
    }
}
