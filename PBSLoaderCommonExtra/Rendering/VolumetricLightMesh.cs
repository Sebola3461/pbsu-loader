using System;
using UnityEngine;

namespace PBSLoaderCommonExtra.Rendering;

/// <summary>Malhas leves compartilhadas (cone unitário +Z e esfera unitária) para o volume atmosférico das luzes.</summary>
internal static class VolumetricLightMesh
{
    static Mesh? _cone;
    static Mesh? _sphere;

    /// <summary>Cone unitário ao longo de +Z: começa em z=0 (raio 0,03 = lente) e abre até z=1 (raio 1).</summary>
    public static Mesh Cone()
    {
        if (_cone != null) return _cone;

        const int segs = 28;
        const int rings = 6;
        const float startRadius = 0.03f;
        int vertCount = (rings + 1) * (segs + 1);
        var verts = new Vector3[vertCount];
        var norms = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        var tris = new int[rings * segs * 6];

        // Normal perpendicular à geratriz do cone unitário (dr = 1 - startRadius, dz = 1).
        float slope = 1f - startRadius;
        float invLen = 1f / Mathf.Sqrt(1f + slope * slope);
        float nr = invLen;
        float nz = -slope * invLen;

        int v = 0;
        for (int r = 0; r <= rings; r++)
        {
            float z = (float)r / rings;
            float radius = Mathf.Lerp(startRadius, 1f, z);
            for (int s = 0; s <= segs; s++)
            {
                float u = (float)s / segs;
                float a = u * Mathf.PI * 2f;
                float c = Mathf.Cos(a);
                float si = Mathf.Sin(a);
                verts[v] = new Vector3(c * radius, si * radius, z);
                norms[v] = new Vector3(c * nr, si * nr, nz);
                uvs[v] = new Vector2(u, z);
                v++;
            }
        }

        int t = 0;
        int stride = segs + 1;
        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < segs; s++)
            {
                int i0 = r * stride + s;
                int i1 = i0 + 1;
                int i2 = i0 + stride;
                int i3 = i2 + 1;
                tris[t++] = i0; tris[t++] = i2; tris[t++] = i1;
                tris[t++] = i1; tris[t++] = i2; tris[t++] = i3;
            }
        }

        var mesh = new Mesh { name = "ExtraVolumetricCone" };
        mesh.vertices = verts;
        mesh.normals = norms;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        _cone = mesh;
        return mesh;
    }

    /// <summary>Esfera unitária (raio 1) para halo/névoa atmosférica de luzes pontuais e lente de spots.</summary>
    public static Mesh Sphere()
    {
        if (_sphere != null) return _sphere;

        const int lon = 20;
        const int lat = 14;
        int vertCount = (lat + 1) * (lon + 1);
        var verts = new Vector3[vertCount];
        var norms = new Vector3[vertCount];
        var uvs = new Vector2[vertCount];
        var tris = new int[lat * lon * 6];

        int v = 0;
        for (int y = 0; y <= lat; y++)
        {
            float fv = (float)y / lat;
            float phi = fv * Mathf.PI;
            float sinPhi = Mathf.Sin(phi);
            float cosPhi = Mathf.Cos(phi);
            for (int x = 0; x <= lon; x++)
            {
                float fu = (float)x / lon;
                float theta = fu * Mathf.PI * 2f;
                var dir = new Vector3(sinPhi * Mathf.Cos(theta), cosPhi, sinPhi * Mathf.Sin(theta));
                verts[v] = dir;
                norms[v] = dir;
                uvs[v] = new Vector2(fu, fv);
                v++;
            }
        }

        int t = 0;
        int stride = lon + 1;
        for (int y = 0; y < lat; y++)
        {
            for (int x = 0; x < lon; x++)
            {
                int i0 = y * stride + x;
                int i1 = i0 + 1;
                int i2 = i0 + stride;
                int i3 = i2 + 1;
                tris[t++] = i0; tris[t++] = i1; tris[t++] = i2;
                tris[t++] = i1; tris[t++] = i3; tris[t++] = i2;
            }
        }

        var mesh = new Mesh { name = "ExtraVolumetricSphere" };
        mesh.vertices = verts;
        mesh.normals = norms;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        _sphere = mesh;
        return mesh;
    }
}
