using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;

namespace PBSLoaderCommonExtra.Core.Gltf;

/// <summary>
/// Nós, cenas e acessores de um GLB. As matrizes seguem a convenção de <see cref="System.Numerics"/> (vetor linha):
/// o <c>matrix</c> do glTF, coluna-maior, carrega direto na ordem M11..M44.
/// </summary>
public sealed class GltfDocument
{
    const int FloatComponent = 5126;

    readonly GlbContainer _glb;
    readonly JsonArray _nodes;

    GltfDocument(GlbContainer glb, JsonArray nodes)
    {
        _glb = glb;
        _nodes = nodes;
    }

    /// <summary>
    /// Confere a estrutura que o Extra usa (nós, filhos, cena, transformações, malhas) e devolve o documento, ou
    /// null com o motivo em <paramref name="error"/>.
    /// </summary>
    public static GltfDocument? Open(GlbContainer glb, out string? error)
    {
        JsonNode? nodesProperty = glb.Json["nodes"];
        if (nodesProperty is not null and not JsonArray)
        {
            error = "\"nodes\" não é uma lista.";
            return null;
        }

        var nodes = nodesProperty as JsonArray ?? new JsonArray();
        error = CheckNodes(nodes, glb.Json["meshes"] as JsonArray) ?? CheckScene(glb.Json, nodes.Count);
        return error is null ? new GltfDocument(glb, nodes) : null;
    }

    static string? CheckNodes(JsonArray nodes, JsonArray? meshes)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is not JsonObject node) return $"o nó {i} não é um objeto.";
            if (JsonRead.Ints(node["children"]) is not { } children || children.Any(c => c < 0 || c >= nodes.Count))
                return $"o nó {i} tem filhos inválidos.";
            if (node["mesh"] is { } mesh && JsonRead.At(meshes, JsonRead.Int(mesh)) is not JsonObject)
                return $"o nó {i} aponta para uma malha que não existe.";
            if (!HasValidTransform(node)) return $"o nó {i} tem transformação inválida.";
        }

        return null;
    }

    static bool HasValidTransform(JsonObject node) =>
        (node["matrix"] is null || JsonRead.Floats(node["matrix"], 16) is not null)
        && (node["translation"] is null || JsonRead.Floats(node["translation"], 3) is not null)
        && (node["rotation"] is null || JsonRead.Floats(node["rotation"], 4) is not null)
        && (node["scale"] is null || JsonRead.Floats(node["scale"], 3) is not null);

    static string? CheckScene(JsonObject json, int nodeCount)
    {
        int? scene = json["scene"] is null ? 0 : JsonRead.Int(json["scene"]);
        if (JsonRead.At(json["scenes"], scene) is not JsonObject sceneObject) return "não há cena para exibir.";
        if (JsonRead.Ints(sceneObject["nodes"]) is not { } roots || roots.Any(r => r < 0 || r >= nodeCount))
            return "a cena aponta para nós que não existem.";
        return roots.Distinct().Count() == roots.Count ? null : "a cena lista o mesmo nó duas vezes.";
    }

    /// <summary>O GLB por baixo.</summary>
    public GlbContainer Container => _glb;

    /// <summary>Raiz do JSON, para o que esta classe não cobre (animações, extensões).</summary>
    public JsonObject Json => _glb.Json;

    /// <summary>Quantidade de nós.</summary>
    public int NodeCount => _nodes.Count;

    /// <summary>Nome do nó, ou vazio.</summary>
    public string NodeName(int index) => JsonRead.String(Node(index)["name"]) ?? "";

    /// <summary>Troca o nome do nó.</summary>
    public void RenameNode(int index, string name) => Node(index)["name"] = name;

    /// <summary>Índices dos nós com este nome exato.</summary>
    public IReadOnlyList<int> FindNodes(string name) =>
        Enumerable.Range(0, NodeCount).Where(i => NodeName(i) == name).ToList();

    /// <summary>Todos os nomes de nó não vazios, sem repetição.</summary>
    public IEnumerable<string> NodeNames() => Enumerable.Range(0, NodeCount).Select(NodeName).Where(n => n.Length > 0).Distinct();

    /// <summary>Nós do topo da cena usada (<c>scene</c>, ou a 0), sem repetição.</summary>
    public IReadOnlyList<int> SceneRoots()
    {
        int scene = JsonRead.Int(_glb.Json["scene"]) ?? 0;
        return JsonRead.Ints(JsonRead.Get(JsonRead.At(_glb.Json["scenes"], scene), "nodes")) ?? new List<int>();
    }

    /// <summary>Filhos diretos do nó.</summary>
    public IReadOnlyList<int> Children(int index) => JsonRead.Ints(Node(index)["children"]) ?? new List<int>();

    /// <summary>Matriz local do nó (TRS ou <c>matrix</c>).</summary>
    public Matrix4x4 LocalMatrix(int index)
    {
        JsonObject node = Node(index);
        if (JsonRead.Floats(node["matrix"], 16) is { } v)
            return new Matrix4x4(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14], v[15]);

        Vector3 scale = JsonRead.Vector3(node["scale"]) ?? Vector3.One;
        Quaternion rotation = JsonRead.Floats(node["rotation"], 4) is { } q ? new Quaternion(q[0], q[1], q[2], q[3]) : Quaternion.Identity;
        Vector3 translation = JsonRead.Vector3(node["translation"]) ?? Vector3.Zero;
        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
    }

    /// <summary>Gira um nó de topo em volta da origem da cena, mantendo o formato (TRS ou <c>matrix</c>) que ele usa.</summary>
    public void RotateAboutSceneOrigin(int index, Quaternion rotation)
    {
        JsonObject node = Node(index);
        if (node["matrix"] is not null)
        {
            Matrix4x4 m = LocalMatrix(index) * Matrix4x4.CreateFromQuaternion(rotation);
            node["matrix"] = new JsonArray(m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24,
                m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44);
            return;
        }

        Vector3 translation = Vector3.Transform(JsonRead.Vector3(node["translation"]) ?? Vector3.Zero, rotation);
        float[]? q = JsonRead.Floats(node["rotation"], 4);
        Quaternion local = q is null ? Quaternion.Identity : new Quaternion(q[0], q[1], q[2], q[3]);
        Quaternion turned = Quaternion.Concatenate(local, rotation);
        node["translation"] = new JsonArray(translation.X, translation.Y, translation.Z);
        node["rotation"] = new JsonArray(turned.X, turned.Y, turned.Z, turned.W);
    }

    /// <summary>Matriz de cada nó alcançável pela cena, em relação à cena.</summary>
    public IReadOnlyDictionary<int, Matrix4x4> WorldMatrices()
    {
        var world = new Dictionary<int, Matrix4x4>();
        var pending = new Stack<(int Node, Matrix4x4 Parent)>(SceneRoots().Select(r => (r, Matrix4x4.Identity)));
        while (pending.Count > 0)
        {
            (int node, Matrix4x4 parent) = pending.Pop();
            if (world.ContainsKey(node)) continue;
            Matrix4x4 matrix = LocalMatrix(node) * parent;
            world[node] = matrix;
            foreach (int child in Children(node)) pending.Push((child, matrix));
        }

        return world;
    }

    /// <summary>Malha do nó, ou null.</summary>
    public int? MeshOf(int index) => JsonRead.Int(Node(index)["mesh"]);

    /// <summary>Remove a referência à malha do nó (mantendo o Transform na hierarquia, invisível).</summary>
    public void RemoveMesh(int index) => Node(index).Remove("mesh");

    /// <summary>
    /// Lê todos os triângulos da malha <paramref name="mesh"/> no espaço local dela (suporta índices em byte/ushort/uint
    /// e modos 4/5/6); devolve null se faltar POSITION em float ou houver índice fora da faixa.
    /// </summary>
    public IReadOnlyList<(Vector3 A, Vector3 B, Vector3 C)>? ReadTrianglePositions(int mesh)
    {
        if (JsonRead.Get(JsonRead.At(_glb.Json["meshes"], mesh), "primitives") is not JsonArray list) return null;
        var triangles = new List<(Vector3 A, Vector3 B, Vector3 C)>();
        foreach (JsonNode? item in list)
        {
            if (item is not JsonObject primitive || primitive["attributes"] is not JsonObject attributes) return null;
            int mode = JsonRead.Int(primitive["mode"]) ?? 4;
            if (mode is not (4 or 5 or 6)) continue;

            if (JsonRead.Int(attributes["POSITION"]) is not int posIndex || ReadFloatAccessor(posIndex, 3) is not { } pos)
                return null;
            int vertexCount = pos.Length / 3;
            int[]? indices = primitive["indices"] is not null ? ReadIndexAccessor(JsonRead.Int(primitive["indices"])) : null;
            if (primitive["indices"] is not null && indices is null) return null;

            int count = indices?.Length ?? vertexCount;
            Vector3 Vertex(int idx)
            {
                int v = indices is null ? idx : indices[idx];
                int p = v * 3;
                return new Vector3(pos[p], pos[p + 1], pos[p + 2]);
            }

            bool Valid(int idx)
            {
                int v = indices is null ? idx : indices[idx];
                return v >= 0 && v < vertexCount;
            }

            if (mode == 4)
            {
                for (int i = 0; i + 2 < count; i += 3)
                {
                    if (!Valid(i) || !Valid(i + 1) || !Valid(i + 2)) return null;
                    triangles.Add((Vertex(i), Vertex(i + 1), Vertex(i + 2)));
                }
            }
            else if (mode == 5)
            {
                for (int i = 0; i + 2 < count; i++)
                {
                    if (!Valid(i) || !Valid(i + 1) || !Valid(i + 2)) return null;
                    triangles.Add((i & 1) == 0
                        ? (Vertex(i), Vertex(i + 1), Vertex(i + 2))
                        : (Vertex(i + 1), Vertex(i), Vertex(i + 2)));
                }
            }
            else if (count >= 3)
            {
                if (!Valid(0)) return null;
                Vector3 v0 = Vertex(0);
                for (int i = 1; i + 1 < count; i++)
                {
                    if (!Valid(i) || !Valid(i + 1)) return null;
                    triangles.Add((v0, Vertex(i), Vertex(i + 1)));
                }
            }
        }

        return triangles;
    }

    int[]? ReadIndexAccessor(int? index)
    {
        JsonNode? accessor = Accessor(index);
        if (accessor is not JsonObject a || a["sparse"] is not null) return null;
        int component = JsonRead.Int(a["componentType"]) ?? 0;
        int elemBytes = component switch { 5121 => 1, 5123 => 2, 5125 => 4, _ => 0 };
        if (elemBytes == 0 || !TryLocate(a, elemBytes, out int start, out int stride, out int count)) return null;

        var values = new int[count];
        Span<byte> bytes = stackalloc byte[4];
        for (int i = 0; i < count; i++)
        {
            _glb.ReadBinary(start + i * stride, bytes[..elemBytes]);
            values[i] = component switch
            {
                5121 => bytes[0],
                5123 => BinaryPrimitives.ReadUInt16LittleEndian(bytes),
                _ => (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes),
            };
        }

        return values;
    }

    /// <summary>Caixas (mín, máx) do POSITION de cada primitiva da malha, pelos <c>min</c>/<c>max</c> do acessor.</summary>
    public IEnumerable<(Vector3 Min, Vector3 Max)> MeshPositionBounds(int mesh)
    {
        JsonNode? primitives = JsonRead.Get(JsonRead.At(_glb.Json["meshes"], mesh), "primitives");
        if (primitives is not JsonArray list) yield break;
        foreach (JsonNode? primitive in list)
        {
            JsonNode? accessor = Accessor(JsonRead.Int(JsonRead.Get(JsonRead.Get(primitive, "attributes"), "POSITION")));
            if (JsonRead.Vector3(JsonRead.Get(accessor, "min")) is Vector3 min && JsonRead.Vector3(JsonRead.Get(accessor, "max")) is Vector3 max)
                yield return (min, max);
        }
    }

    /// <summary>Componentes float de um acessor sem esparso; null se ele não for float ou sair do buffer.</summary>
    public float[]? ReadFloatAccessor(int? index, int components)
    {
        JsonNode? accessor = Accessor(index);
        if (accessor is not JsonObject a || a["sparse"] is not null || JsonRead.Int(a["componentType"]) != FloatComponent) return null;
        if (!TryLocate(a, components * 4, out int start, out int stride, out int count)) return null;

        var values = new float[count * components];
        Span<byte> bytes = stackalloc byte[4];
        for (int i = 0; i < count; i++)
            for (int c = 0; c < components; c++)
            {
                _glb.ReadBinary(start + i * stride + c * 4, bytes);
                values[i * components + c] = BinaryPrimitives.ReadSingleLittleEndian(bytes);
            }

        return values;
    }

    bool TryLocate(JsonObject accessor, int elementBytes, out int start, out int stride, out int count)
    {
        start = stride = count = 0;
        if (JsonRead.At(_glb.Json["bufferViews"], JsonRead.Int(accessor["bufferView"])) is not JsonObject view) return false;
        if ((JsonRead.Int(view["buffer"]) ?? 0) != 0) return false;

        long viewStart = JsonRead.Int(view["byteOffset"]) ?? 0;
        long viewEnd = viewStart + (JsonRead.Int(view["byteLength"]) ?? 0);
        long first = viewStart + (JsonRead.Int(accessor["byteOffset"]) ?? 0);
        stride = JsonRead.Int(view["byteStride"]) ?? elementBytes;
        count = JsonRead.Int(accessor["count"]) ?? 0;
        long last = first + (long)stride * (count - 1) + elementBytes;
        if (count <= 0 || stride < elementBytes || first < 0 || last > viewEnd || viewEnd > _glb.BinaryLength) return false;

        start = (int)first;
        return true;
    }

    /// <summary>Grava floats no fim do buffer, cria um acessor para eles e devolve o índice.</summary>
    public int AppendFloatAccessor(float[] values, string type, int count) =>
        AppendFloatAccessor(values, type, count, min: null, max: null);

    /// <summary>Grava floats no fim do buffer, cria um acessor com <c>min</c>/<c>max</c> opcionais e devolve o índice.</summary>
    public int AppendFloatAccessor(float[] values, string type, int count, Vector3? min, Vector3? max)
    {
        byte[] bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), values[i]);
        int offset = _glb.AppendBinary(bytes);

        JsonArray views = ArrayProperty("bufferViews");
        views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = bytes.Length });
        JsonArray accessors = ArrayProperty("accessors");
        var accessor = new JsonObject
        {
            ["bufferView"] = views.Count - 1, ["componentType"] = FloatComponent, ["count"] = count, ["type"] = type,
        };
        if (min is Vector3 a) accessor["min"] = new JsonArray(a.X, a.Y, a.Z);
        if (max is Vector3 b) accessor["max"] = new JsonArray(b.X, b.Y, b.Z);
        accessors.Add(accessor);
        return accessors.Count - 1;
    }

    /// <summary>
    /// Aplica <paramref name="world"/> aos vértices e normais da malha do nó <paramref name="index"/> (em cópia própria
    /// da malha) e zera a transformação local dele. Necessário para nós de sanfona (<c>_articulationN_</c>), cuja
    /// transformação o jogo zera ao montar os ossos em runtime (<c>CarregaModBusV1.CriaSanfonaAgora</c>).
    /// </summary>
    public string? BakeWorldTransformIntoMesh(int index, Matrix4x4 world)
    {
        if (TransformMesh(index, world) is { } error) return error;
        JsonObject node = Node(index);
        node.Remove("matrix");
        node.Remove("translation");
        node.Remove("rotation");
        node.Remove("scale");
        return null;
    }

    /// <summary>
    /// Embute <paramref name="worldScale"/> na malha do nó <paramref name="index"/> e o promove à raiz da cena com
    /// <paramref name="worldPos"/>, <paramref name="worldRot"/> e escala unitária, removendo dependência de pais
    /// escalados (como um Empty de 0,2 sobre um volante de 5,5) antes do jogo reparentá-lo em <c>VolanteQueGira</c>.
    /// </summary>
    public string? BakeScaleAndDetach(int index, Vector3 worldPos, Quaternion worldRot, Vector3 worldScale)
    {
        if (TransformMesh(index, Matrix4x4.CreateScale(worldScale)) is { } error) return error;
        DetachToSceneRoot(index);
        JsonObject node = Node(index);
        node.Remove("matrix");
        node.Remove("scale");
        node["translation"] = new JsonArray(worldPos.X, worldPos.Y, worldPos.Z);
        node["rotation"] = new JsonArray(worldRot.X, worldRot.Y, worldRot.Z, worldRot.W);
        return null;
    }

    void DetachToSceneRoot(int index)
    {
        for (int i = 0; i < _nodes.Count; i++)
        {
            if (Node(i)["children"] is not JsonArray children) continue;
            for (int c = children.Count - 1; c >= 0; c--)
                if (JsonRead.Int(children[c]) == index) children.RemoveAt(c);
        }

        int scene = JsonRead.Int(_glb.Json["scene"]) ?? 0;
        if (JsonRead.At(_glb.Json["scenes"], scene) is not JsonObject sceneObject) return;
        if (sceneObject["nodes"] is not JsonArray roots)
        {
            roots = new JsonArray();
            sceneObject["nodes"] = roots;
        }

        if (!roots.Any(r => JsonRead.Int(r) == index)) roots.Add(index);
    }

    string? TransformMesh(int index, Matrix4x4 transform)
    {
        if (MeshOf(index) is not int meshIndex) return null;
        JsonArray meshes = ArrayProperty("meshes");
        if (JsonRead.At(meshes, meshIndex) is not JsonObject sourceMesh || sourceMesh["primitives"] is not JsonArray sourcePrimitives)
            return null;

        Matrix4x4.Invert(transform, out Matrix4x4 invTransform);
        Matrix4x4 normalMatrix = Matrix4x4.Transpose(invTransform);
        var clonedPrimitives = new JsonArray();
        foreach (JsonNode? item in sourcePrimitives)
        {
            if (item is not JsonObject primitive || primitive["attributes"] is not JsonObject attributes)
            {
                clonedPrimitives.Add(item is null ? null : JsonNode.Parse(item.ToJsonString()));
                continue;
            }

            if (JsonRead.Int(attributes["POSITION"]) is not int posIndex || ReadFloatAccessor(posIndex, 3) is not { } positions)
                return $"a malha de \"{NodeName(index)}\" não tem POSITION em float.";

            Vector3 min = new(float.MaxValue), max = new(float.MinValue);
            for (int i = 0; i < positions.Length; i += 3)
            {
                Vector3 v = Vector3.Transform(new Vector3(positions[i], positions[i + 1], positions[i + 2]), transform);
                (positions[i], positions[i + 1], positions[i + 2]) = (v.X, v.Y, v.Z);
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }

            var clonedPrimitive = (JsonObject)JsonNode.Parse(primitive.ToJsonString())!;
            var clonedAttributes = (JsonObject)clonedPrimitive["attributes"]!;
            clonedAttributes["POSITION"] = AppendFloatAccessor(positions, "VEC3", positions.Length / 3, min, max);

            if (JsonRead.Int(attributes["NORMAL"]) is int normIndex)
            {
                if (ReadFloatAccessor(normIndex, 3) is not { } normals)
                    return $"a malha de \"{NodeName(index)}\" não tem NORMAL em float.";
                for (int i = 0; i < normals.Length; i += 3)
                {
                    Vector3 n = Vector3.TransformNormal(new Vector3(normals[i], normals[i + 1], normals[i + 2]), normalMatrix);
                    float len = n.Length();
                    if (len > 1e-6f) n /= len;
                    (normals[i], normals[i + 1], normals[i + 2]) = (n.X, n.Y, n.Z);
                }

                clonedAttributes["NORMAL"] = AppendFloatAccessor(normals, "VEC3", normals.Length / 3);
            }

            clonedPrimitives.Add(clonedPrimitive);
        }

        var clonedMesh = (JsonObject)JsonNode.Parse(sourceMesh.ToJsonString())!;
        clonedMesh["primitives"] = clonedPrimitives;
        meshes.Add(clonedMesh);
        Node(index)["mesh"] = meshes.Count - 1;
        return null;
    }

    JsonObject Node(int index) => (JsonObject)_nodes[index]!;

    JsonNode? Accessor(int? index) => JsonRead.At(_glb.Json["accessors"], index);

    JsonArray ArrayProperty(string name)
    {
        if (_glb.Json[name] is JsonArray existing) return existing;
        var created = new JsonArray();
        _glb.Json[name] = created;
        return created;
    }
}
