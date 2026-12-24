using System;
using System.Collections.Generic;

namespace PBSLoaderCommonInterface.MapView
{
    /// <summary>
    /// Enquadra a parte modelada do mapa. Os mapas têm planos de horizonte com dezenas de quilômetros e poucos vértices;
    /// só contam as células com detalhe.
    /// </summary>
    internal sealed class DetailExtent
    {
        const float CellMetres = 100f;
        const int MinimumVertices = 24;
        const float LimitMetres = 1_000_000f;

        readonly Dictionary<(int X, int Z), int> _vertices = new();

        internal void Add(float[] positions)
        {
            for (int i = 0; i + 2 < positions.Length; i += 3)
            {
                float x = positions[i], z = positions[i + 2];
                if (!(MathF.Abs(x) < LimitMetres && MathF.Abs(z) < LimitMetres)) continue;
                var cell = ((int)MathF.Floor(x / CellMetres), (int)MathF.Floor(z / CellMetres));
                _vertices.TryGetValue(cell, out int count);
                _vertices[cell] = count + 1;
            }
        }

        internal MapBounds? Find()
        {
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            foreach (((int x, int z), int count) in _vertices)
            {
                if (count < MinimumVertices) continue;
                minX = Math.Min(minX, x);
                minZ = Math.Min(minZ, z);
                maxX = Math.Max(maxX, x);
                maxZ = Math.Max(maxZ, z);
            }
            if (minX > maxX) return null;
            return new MapBounds(minX * CellMetres, minZ * CellMetres, (maxX + 1) * CellMetres, (maxZ + 1) * CellMetres);
        }
    }
}
