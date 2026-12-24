using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace PBSLoaderCommonInterface.MapView
{
    /// <summary>
    /// Enquadra a parte modelada do mapa: as células com superfície visível de cima, como ruas e terreno. Ficam de fora os
    /// planos de horizonte, feitos de faces com quilômetros, e os grupos pequenos de peças soltas longe da cidade.
    /// </summary>
    internal sealed class DetailExtent
    {
        const float CellMetres = 100f;
        const float WidestFaceMetres = 300f;
        const float LongestFaceMetres = 2500f;
        const float MinimumSquareMetres = 100f;
        const float MinimumGroupSquareMetres = 2000f;
        const float SampleMetres = 50f;
        const float LimitMetres = 1_000_000f;

        readonly Dictionary<(int X, int Z), float> _surface = new();

        internal void Add(float[] positions, int[] triangles)
        {
            int vertices = positions.Length / 3;
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                if (a < vertices && b < vertices && c < vertices) AddFace(PointAt(positions, a), PointAt(positions, b), PointAt(positions, c));
            }
        }

        static Vector3 PointAt(float[] positions, int vertex) => new(positions[vertex * 3], positions[vertex * 3 + 1], positions[vertex * 3 + 2]);

        void AddFace(Vector3 a, Vector3 b, Vector3 c)
        {
            if (!IsNear(a) || !IsNear(b) || !IsNear(c)) return;
            Vector3 ab = b - a, ac = c - a, normal = Vector3.Cross(ab, ac);
            float area = normal.Y / 2f;
            float longest = MathF.Max(MathF.Max(ab.Length(), ac.Length()), (c - b).Length());
            bool drawn = area > 0f && normal.Y >= TopViewRasterizer.MinimumUpward * normal.Length();
            if (!drawn || longest > LongestFaceMetres || 2f * area / longest > WidestFaceMetres) return;

            int side = Math.Max(1, (int)MathF.Ceiling(longest / SampleMetres));
            float share = area / (side * (side + 1) / 2);
            for (int i = 0; i < side; i++)
                for (int j = 0; i + j < side; j++)
                    AddSurface(a + ab * ((i + 1f / 3f) / side) + ac * ((j + 1f / 3f) / side), share);
        }

        static bool IsNear(Vector3 point) => MathF.Abs(point.X) < LimitMetres && MathF.Abs(point.Z) < LimitMetres && float.IsFinite(point.Y);

        void AddSurface(Vector3 point, float squareMetres)
        {
            var cell = ((int)MathF.Floor(point.X / CellMetres), (int)MathF.Floor(point.Z / CellMetres));
            _surface[cell] = _surface.GetValueOrDefault(cell) + squareMetres;
        }

        internal void Merge(DetailExtent other)
        {
            foreach (((int, int) cell, float squareMetres) in other._surface)
                _surface[cell] = _surface.GetValueOrDefault(cell) + squareMetres;
        }

        internal MapBounds? Find()
        {
            MapBounds? frame = null;
            HashSet<(int X, int Z)> pending = _surface.Where(cell => cell.Value >= MinimumSquareMetres).Select(cell => cell.Key).ToHashSet();
            while (pending.Count > 0)
            {
                (MapBounds bounds, float squareMetres) = TakeGroup(pending);
                if (squareMetres >= MinimumGroupSquareMetres) frame = frame?.Union(bounds) ?? bounds;
            }
            return frame;
        }

        /// <summary>Tira de <paramref name="pending"/> um grupo de células vizinhas.</summary>
        (MapBounds Bounds, float SquareMetres) TakeGroup(HashSet<(int X, int Z)> pending)
        {
            (int X, int Z) first = pending.First();
            pending.Remove(first);
            var open = new Queue<(int X, int Z)>(new[] { first });
            MapBounds bounds = BoundsOf(first);
            float squareMetres = 0f;
            while (open.TryDequeue(out (int X, int Z) cell))
            {
                bounds = bounds.Union(BoundsOf(cell));
                squareMetres += _surface[cell];
                for (int x = cell.X - 1; x <= cell.X + 1; x++)
                    for (int z = cell.Z - 1; z <= cell.Z + 1; z++)
                        if (pending.Remove((x, z))) open.Enqueue((x, z));
            }
            return (bounds, squareMetres);
        }

        static MapBounds BoundsOf((int X, int Z) cell) =>
            new(cell.X * CellMetres, cell.Z * CellMetres, (cell.X + 1) * CellMetres, (cell.Z + 1) * CellMetres);
    }
}
