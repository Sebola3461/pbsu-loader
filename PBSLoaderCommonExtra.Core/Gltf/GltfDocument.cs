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
        if (!TryLocate(a, components, out int start, out int stride, out int count)) return null;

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

    bool TryLocate(JsonObject accessor, int components, out int start, out int stride, out int count)
    {
        start = stride = count = 0;
        if (JsonRead.At(_glb.Json["bufferViews"], JsonRead.Int(accessor["bufferView"])) is not JsonObject view) return false;
        if ((JsonRead.Int(view["buffer"]) ?? 0) != 0) return false;

        long viewStart = JsonRead.Int(view["byteOffset"]) ?? 0;
        long viewEnd = viewStart + (JsonRead.Int(view["byteLength"]) ?? 0);
        long first = viewStart + (JsonRead.Int(accessor["byteOffset"]) ?? 0);
        stride = JsonRead.Int(view["byteStride"]) ?? components * 4;
        count = JsonRead.Int(accessor["count"]) ?? 0;
        long last = first + (long)stride * (count - 1) + components * 4L;
        if (count <= 0 || stride < components * 4 || first < 0 || last > viewEnd || viewEnd > _glb.BinaryLength) return false;

        start = (int)first;
        return true;
    }

    /// <summary>Grava floats no fim do buffer, cria um acessor para eles e devolve o índice.</summary>
    public int AppendFloatAccessor(float[] values, string type, int count)
    {
        byte[] bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), values[i]);
        int offset = _glb.AppendBinary(bytes);

        JsonArray views = ArrayProperty("bufferViews");
        views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = bytes.Length });
        JsonArray accessors = ArrayProperty("accessors");
        accessors.Add(new JsonObject
        {
            ["bufferView"] = views.Count - 1, ["componentType"] = FloatComponent, ["count"] = count, ["type"] = type,
        });
        return accessors.Count - 1;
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
