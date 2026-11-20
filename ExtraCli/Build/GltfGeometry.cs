using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using Extra.Format;

namespace Extra.Cli.Build
{
    /// <summary>Caixa alinhada aos eixos, em coordenadas do jogo (Unity).</summary>
    internal struct Box
    {
        internal Vector3 Min, Max;
        internal bool Valid;
        internal Vector3 Center => (Min + Max) * 0.5f;
        internal Vector3 Size => Max - Min;

        internal void Add(Vector3 p)
        {
            if (!Valid) { Min = Max = p; Valid = true; return; }
            Min = Vector3.Min(Min, p); Max = Vector3.Max(Max, p);
        }

        internal void Add(Box b) { if (b.Valid) { Add(b.Min); Add(b.Max); } }
    }

    internal sealed class GltfNode
    {
        internal int Index;
        internal string Name;
        internal int Parent = -1;
        internal int Mesh = -1;
        internal int[] Children = Array.Empty<int>();
        internal Matrix4x4 Local = Matrix4x4.Identity;
        internal Matrix4x4 World = Matrix4x4.Identity;
        internal Box OwnBounds;   // só a malha deste nó
        internal Box TreeBounds;  // este nó e os filhos
    }

    /// <summary>
    /// Hierarquia e medidas de um GLB já na convenção do jogo: o Piglet leva (x, y, z) do glTF para (x, y, −z) na
    /// Unity (medido na E0c), então todas as posições daqui já saem como o jogo vai ver.
    /// </summary>
    internal sealed class GltfGeometry
    {
        internal readonly List<GltfNode> Nodes = new();
        internal Box Bounds;

        internal static Vector3 ToGame(Vector3 gltf) => new(gltf.X, gltf.Y, -gltf.Z);

        internal static GltfGeometry From(GlbFile glb)
        {
            var g = new GltfGeometry();
            var nodes = glb.Items("nodes");
            for (int i = 0; i < nodes.Count; i++)
            {
                var n = (JsonObject)nodes[i];
                g.Nodes.Add(new GltfNode
                {
                    Index = i,
                    Name = n["name"]?.GetValue<string>() ?? "",
                    Mesh = n["mesh"]?.GetValue<int>() ?? -1,
                    Children = (n["children"] as JsonArray)?.Select(c => c.GetValue<int>()).ToArray() ?? Array.Empty<int>(),
                    Local = LocalMatrix(n),
                });
            }
            foreach (var n in g.Nodes) foreach (var c in n.Children) if (c >= 0 && c < g.Nodes.Count) g.Nodes[c].Parent = n.Index;

            var meshBoxes = MeshBoxes(glb);
            foreach (var n in g.Nodes.Where(n => n.Parent < 0)) g.Walk(n, Matrix4x4.Identity, meshBoxes);
            foreach (var n in g.Nodes) g.Bounds.Add(n.OwnBounds);
            return g;
        }

        void Walk(GltfNode n, Matrix4x4 parent, List<(Vector3, Vector3)?> meshBoxes)
        {
            n.World = n.Local * parent;
            if (n.Mesh >= 0 && n.Mesh < meshBoxes.Count && meshBoxes[n.Mesh] is var (min, max))
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) != 0 ? max.X : min.X, (i & 2) != 0 ? max.Y : min.Y, (i & 4) != 0 ? max.Z : min.Z);
                    n.OwnBounds.Add(ToGame(Vector3.Transform(corner, n.World)));
                }
            n.TreeBounds = n.OwnBounds;
            foreach (var c in n.Children)
            {
                if (c < 0 || c >= Nodes.Count) continue;
                Walk(Nodes[c], n.World, meshBoxes);
                n.TreeBounds.Add(Nodes[c].TreeBounds);
            }
        }

        /// <summary>O primeiro nó cujo nome contém o trecho, na ordem em que o jogo procura (Contains).</summary>
        internal GltfNode Find(string fragment) => Nodes.FirstOrDefault(n => n.Name.Contains(fragment, StringComparison.Ordinal));

        static List<(Vector3, Vector3)?> MeshBoxes(GlbFile glb)
        {
            var r = new List<(Vector3, Vector3)?>();
            var acc = glb.Items("accessors");
            foreach (var m in glb.Items("meshes").OfType<JsonObject>())
            {
                Vector3? min = null, max = null;
                foreach (var p in (m["primitives"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                {
                    var pos = p["attributes"]?["POSITION"]?.GetValue<int>();
                    if (pos is not int ai || ai >= acc.Count) continue;
                    var a = (JsonObject)acc[ai];
                    if (a["min"] is not JsonArray mn || a["max"] is not JsonArray mx) continue;
                    var vmin = new Vector3(mn[0].GetValue<float>(), mn[1].GetValue<float>(), mn[2].GetValue<float>());
                    var vmax = new Vector3(mx[0].GetValue<float>(), mx[1].GetValue<float>(), mx[2].GetValue<float>());
                    min = min.HasValue ? Vector3.Min(min.Value, vmin) : vmin;
                    max = max.HasValue ? Vector3.Max(max.Value, vmax) : vmax;
                }
                r.Add(min.HasValue ? (min.Value, max.Value) : null);
            }
            return r;
        }

        // glTF: matriz em coluna; System.Numerics usa vetor-linha, então a transposta cai no lugar certo lendo em ordem.
        static Matrix4x4 LocalMatrix(JsonObject n)
        {
            if (n["matrix"] is JsonArray m && m.Count == 16)
            {
                var f = m.Select(x => x.GetValue<float>()).ToArray();
                return new Matrix4x4(f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8], f[9], f[10], f[11], f[12], f[13], f[14], f[15]);
            }
            var t = Vec(n["translation"], 3, 0f);
            var r = Vec(n["rotation"], 4, 0f);
            var s = Vec(n["scale"], 3, 1f);
            var q = n["rotation"] is JsonArray ? new Quaternion(r[0], r[1], r[2], r[3]) : Quaternion.Identity;
            return Matrix4x4.CreateScale(s[0], s[1], s[2]) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(t[0], t[1], t[2]);
        }

        static float[] Vec(JsonNode node, int n, float def)
        {
            var r = Enumerable.Repeat(def, n).ToArray();
            if (node is JsonArray a) for (int i = 0; i < n && i < a.Count; i++) r[i] = a[i].GetValue<float>();
            return r;
        }
    }

    internal static class Accessors
    {
        const int Float = 5126;
        static readonly Dictionary<string, int> Components = new() { ["SCALAR"] = 1, ["VEC2"] = 2, ["VEC3"] = 3, ["VEC4"] = 4, ["MAT4"] = 16 };

        internal static float[] ReadFloats(GlbFile glb, int index, out int components)
        {
            var a = (JsonObject)glb.Items("accessors")[index];
            components = Components[a["type"].GetValue<string>()];
            if (a["sparse"] != null)
                throw new InvalidDataException($"accessor {index} é esparso (o Blender faz isso nas shape keys); na exportação glTF, desligue Data > Shape Keys > Use Sparse Accessor");
            if (a["componentType"].GetValue<int>() != Float)
                throw new InvalidDataException($"accessor {index} não é float (malha quantizada); exporte sem quantização");
            long count = GlbFile.Long(a["count"], -1);
            if (count < 0 || count * components > int.MaxValue / 4) throw new InvalidDataException($"accessor {index}: count inválido");
            var result = new float[count * components];
            if (a["bufferView"] == null) return result;
            int viewIndex = (int)GlbFile.Long(a["bufferView"], -1);
            var view = glb.View(viewIndex);
            var bv = (JsonObject)glb.Items("bufferViews")[viewIndex];
            long stride = GlbFile.Long(bv["byteStride"], components * 4);
            long offset = GlbFile.Long(a["byteOffset"], 0);
            // O último elemento precisa caber na bufferView, senão a leitura passaria para os dados vizinhos.
            if (stride < components * 4 || offset < 0 || (count > 0 && offset + (count - 1) * stride + components * 4 > view.Count))
                throw new InvalidDataException($"accessor {index} sai da bufferView {viewIndex}");
            int baseOff = view.Offset + (int)offset;
            for (int i = 0; i < count; i++)
                for (int c = 0; c < components; c++)
                    result[i * components + c] = BitConverter.ToSingle(glb.Bin, baseOff + (int)(i * stride) + c * 4);
            return result;
        }

        /// <summary>
        /// Grava cada lista de valores numa bufferView nova no fim do BIN e aponta o accessor para ela. Tudo de uma vez:
        /// copiar o BIN por accessor seria quadrático num ônibus com centenas de malhas.
        /// </summary>
        internal static void WriteFloats(GlbFile glb, IReadOnlyList<(int Accessor, float[] Values)> items)
        {
            if (items.Count == 0) return;
            long size = (glb.Bin.Length + 3) & ~3;
            var offsets = new long[items.Count];
            for (int i = 0; i < items.Count; i++) { offsets[i] = size; size += items[i].Values.Length * 4L; }
            if (size > int.MaxValue) throw new InvalidDataException("o .glb passaria de 2 GB");
            var bin = new byte[size];
            Buffer.BlockCopy(glb.Bin, 0, bin, 0, glb.Bin.Length);
            var views = glb.Json["bufferViews"] as JsonArray ?? (JsonArray)(glb.Json["bufferViews"] = new JsonArray());
            var accessors = glb.Items("accessors");
            for (int i = 0; i < items.Count; i++)
            {
                var (index, values) = items[i];
                Buffer.BlockCopy(values, 0, bin, (int)offsets[i], values.Length * 4);
                views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = (int)offsets[i], ["byteLength"] = values.Length * 4 });
                var a = (JsonObject)accessors[index];
                a["bufferView"] = views.Count - 1;
                a.Remove("byteOffset");
            }
            glb.Bin = bin;
        }
    }
}
