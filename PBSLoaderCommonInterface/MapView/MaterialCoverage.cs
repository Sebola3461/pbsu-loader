using System;
using System.Collections.Generic;
using PBSLoaderCommonInterface.Garagem;

namespace PBSLoaderCommonInterface.MapView
{
    /// <summary>Quanto chão cada material cobre, para a textura ser lida só no tamanho que aparece no mapa.</summary>
    internal sealed class MaterialCoverage
    {
        const double SmallestTextureArea = 1e-6;

        readonly Dictionary<string, (double Ground, double Texture)> _areas = new(StringComparer.OrdinalIgnoreCase);

        internal void Add(Objeto3DS part)
        {
            foreach ((string material, int[] triangles) in part.partes)
            {
                if (material == null) continue;
                (double ground, double texture) = _areas.GetValueOrDefault(material);
                for (int i = 0; i + 2 < triangles.Length; i += 3)
                {
                    double seen = Area(part.pos, 3, 0, 2, triangles, i);
                    if (!(seen > 0d) || !double.IsFinite(seen)) continue;
                    ground += seen;
                    texture += Math.Abs(Area(part.uv, 2, 1, 0, triangles, i));
                }
                _areas[material] = (ground, texture);
            }
        }

        /// <summary>Metros de mapa que uma repetição da textura cobre, em média.</summary>
        internal float MetresPerTexture(string material)
        {
            (double ground, double texture) = _areas.GetValueOrDefault(material);
            bool mapped = double.IsFinite(texture) && texture > SmallestTextureArea;
            return (float)Math.Sqrt(mapped ? ground / texture : ground);
        }

        static double Area(float[] values, int stride, int first, int second, int[] triangles, int start)
        {
            int a = triangles[start] * stride, b = triangles[start + 1] * stride, c = triangles[start + 2] * stride;
            if (values == null || Math.Max(a, Math.Max(b, c)) + stride > values.Length) return 0d;
            double abFirst = values[b + first] - values[a + first], abSecond = values[b + second] - values[a + second];
            double acFirst = values[c + first] - values[a + first], acSecond = values[c + second] - values[a + second];
            return (abSecond * acFirst - abFirst * acSecond) / 2d;
        }
    }
}
