using System;
using System.Collections.Generic;
using System.Numerics;
using PBSLoaderCommonExtra.Core.Manifest;

namespace PBSLoaderCommonExtra.Core.Conversion;

/// <summary>Ponto amostrado dentro de uma área em pé, em coordenadas locais da Unity do nó da área.</summary>
public sealed record StandingSpotPlan(float X, float Y, float Z, float YawDeg);

/// <summary>Área de passageiros em pé já convertida para o runtime criar os <c>lugarNoBusao</c>.</summary>
public sealed record StandingAreaPlan(string Node, bool BeforeTurnstile, int Part, IReadOnlyList<StandingSpotPlan> Spots);

/// <summary>
/// Distribui lugares em pé sobre os triângulos de uma malha 3D do GLB, respeitando degraus, desvios e espaçamento
/// mínimo em metros.
/// </summary>
internal static class StandingAreaSampler
{
    const float MinWalkableNormalY = 0.35f;
    const float MinTriangleArea = 1e-5f;
    const float DeckSeparationM = 1.2f;
    const int MaxSpotsPerArea = 256;

    readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C)
    {
        public Vector3 Centroid => (A + B + C) / 3f;
    }

    public static IReadOnlyList<StandingSpotPlan>? Sample(
        StandingAreaSection section,
        IReadOnlyList<(Vector3 A, Vector3 B, Vector3 C)> meshTriangles,
        Matrix4x4 worldMatrix,
        out string? error)
    {
        error = null;
        if (!Matrix4x4.Invert(worldMatrix, out Matrix4x4 invWorld))
        {
            error = $"o nó \"{section.Node}\" tem escala zero em algum eixo.";
            return null;
        }

        var walkable = new List<Triangle>();
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        foreach ((Vector3 rawA, Vector3 rawB, Vector3 rawC) in meshTriangles)
        {
            Vector3 a = ModelConverter.ToGame(Vector3.Transform(rawA, worldMatrix));
            Vector3 b = ModelConverter.ToGame(Vector3.Transform(rawB, worldMatrix));
            Vector3 c = ModelConverter.ToGame(Vector3.Transform(rawC, worldMatrix));
            Vector3 cross = Vector3.Cross(b - a, c - a);
            float area2 = cross.Length();
            if (area2 < MinTriangleArea * 2f) continue;
            if (MathF.Abs(cross.Y) / area2 < MinWalkableNormalY) continue;

            walkable.Add(new Triangle(a, b, c));
            minX = MathF.Min(minX, MathF.Min(a.X, MathF.Min(b.X, c.X)));
            maxX = MathF.Max(maxX, MathF.Max(a.X, MathF.Max(b.X, c.X)));
            minZ = MathF.Min(minZ, MathF.Min(a.Z, MathF.Min(b.Z, c.Z)));
            maxZ = MathF.Max(maxZ, MathF.Max(a.Z, MathF.Max(b.Z, c.Z)));
        }

        if (walkable.Count == 0)
        {
            error = $"a malha de \"{section.Node}\" não tem superfície de piso para passageiros em pé.";
            return null;
        }

        float spacing = (float)Math.Clamp(section.SpacingM, 0.25, 2.0);
        float rowStep = spacing * 0.8660254f;
        float centerX = (minX + maxX) * 0.5f;
        float centerZ = (minZ + maxZ) * 0.5f;
        int halfCols = (int)MathF.Ceiling((maxX - minX) / spacing) + 1;
        int halfRows = (int)MathF.Ceiling((maxZ - minZ) / rowStep) + 1;

        var accepted = new List<Vector3>();
        var hits = new List<float>();

        for (int r = -halfRows; r <= halfRows && accepted.Count < MaxSpotsPerArea; r++)
        {
            float z = centerZ + r * rowStep;
            if (z < minZ - 1e-4f || z > maxZ + 1e-4f) continue;
            float offset = (Math.Abs(r) & 1) == 1 ? spacing * 0.5f : 0f;
            for (int c = -halfCols; c <= halfCols && accepted.Count < MaxSpotsPerArea; c++)
            {
                float x = centerX + c * spacing + offset;
                if (x < minX - 1e-4f || x > maxX + 1e-4f) continue;
                CollectSurfaceHits(walkable, x, z, hits);
                foreach (float y in hits)
                {
                    if (accepted.Count >= MaxSpotsPerArea) break;
                    TryAdd(accepted, new Vector3(x, y, z), spacing);
                }
            }
        }

        // Cantos estreitos ou polígonos menores que o passo ainda ganham pelo menos o centroide se estiver livre.
        foreach (Triangle tri in walkable)
        {
            if (accepted.Count >= MaxSpotsPerArea) break;
            TryAdd(accepted, tri.Centroid, spacing * 0.65f);
        }

        var spots = new List<StandingSpotPlan>(accepted.Count);
        for (int i = 0; i < accepted.Count; i++)
        {
            Vector3 gltfWorld = ModelConverter.ToGame(accepted[i]);
            Vector3 gltfLocal = Vector3.Transform(gltfWorld, invWorld);
            Vector3 unityLocal = ModelConverter.ToGame(gltfLocal);
            float yawDeg = (i * 137) % 360;
            spots.Add(new StandingSpotPlan(unityLocal.X, unityLocal.Y, unityLocal.Z, yawDeg));
        }

        return spots;
    }

    static void CollectSurfaceHits(List<Triangle> walkable, float x, float z, List<float> hits)
    {
        hits.Clear();
        foreach (Triangle t in walkable)
        {
            if (TrySampleTriangleY(t, x, z, out float y)) hits.Add(y);
        }

        if (hits.Count <= 1) return;
        hits.Sort((a, b) => b.CompareTo(a));
        // Em lajes com topo e fundo próximos, mantém apenas a superfície mais alta de cada piso.
        int write = 1;
        for (int i = 1; i < hits.Count; i++)
        {
            if (hits[write - 1] - hits[i] >= DeckSeparationM) hits[write++] = hits[i];
        }

        hits.RemoveRange(write, hits.Count - write);
    }

    static bool TrySampleTriangleY(Triangle t, float x, float z, out float y)
    {
        float v0x = t.C.X - t.A.X, v0z = t.C.Z - t.A.Z;
        float v1x = t.B.X - t.A.X, v1z = t.B.Z - t.A.Z;
        float v2x = x - t.A.X, v2z = z - t.A.Z;

        float denom = v0x * v1z - v1x * v0z;
        if (MathF.Abs(denom) < 1e-8f) { y = 0; return false; }

        float u = (v2x * v1z - v1x * v2z) / denom;
        float v = (v0x * v2z - v2x * v0z) / denom;
        const float eps = -1e-4f;
        if (u < eps || v < eps || u + v > 1f - eps) { y = 0; return false; }

        y = t.A.Y + u * (t.C.Y - t.A.Y) + v * (t.B.Y - t.A.Y);
        return true;
    }

    static void TryAdd(List<Vector3> accepted, Vector3 candidate, float minDist)
    {
        float minSq = minDist * minDist;
        foreach (Vector3 existing in accepted)
        {
            if (MathF.Abs(existing.Y - candidate.Y) >= DeckSeparationM) continue;
            float dx = existing.X - candidate.X;
            float dz = existing.Z - candidate.Z;
            if (dx * dx + dz * dz < minSq) return;
        }

        accepted.Add(candidate);
    }
}
