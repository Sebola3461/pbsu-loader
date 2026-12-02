using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace PBSLoaderCommonExtra.Tests.Gltf;

internal sealed class TestGlb
{
    readonly List<byte> _binary = new();

    public TestGlb()
    {
        Json = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0" },
            ["scene"] = 0,
            ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = new JsonArray() }),
            ["nodes"] = new JsonArray(),
            ["meshes"] = new JsonArray(),
            ["accessors"] = new JsonArray(),
            ["bufferViews"] = new JsonArray(),
            ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = 0 }),
        };
    }

    public JsonObject Json { get; }

    JsonArray Nodes => (JsonArray)Json["nodes"]!;

    /// <summary>Cria um nó e devolve o índice; <paramref name="parent"/> null põe o nó no topo da cena.</summary>
    public int Node(string name, float[]? translation = null, int? parent = null, bool withMesh = false, float[]? rotation = null)
    {
        var node = new JsonObject { ["name"] = name };
        if (translation is not null) node["translation"] = Floats(translation);
        if (rotation is not null) node["rotation"] = Floats(rotation);
        if (withMesh) node["mesh"] = Mesh(new[] { -0.5f, -0.5f, -0.5f }, new[] { 0.5f, 0.5f, 0.5f });
        Nodes.Add(node);
        int index = Nodes.Count - 1;

        if (parent is null) ((JsonArray)Json["scenes"]![0]!["nodes"]!).Add(index);
        else
        {
            JsonObject parentNode = (JsonObject)Nodes[parent.Value]!;
            if (parentNode["children"] is not JsonArray children) parentNode["children"] = children = new JsonArray();
            children.Add(index);
        }

        return index;
    }

    public int Mesh(float[] min, float[] max)
    {
        int accessor = Accessor(new float[] { 0, 0, 0 }, "VEC3", 1);
        Accessors[accessor]!["min"] = Floats(min);
        Accessors[accessor]!["max"] = Floats(max);
        JsonArray meshes = (JsonArray)Json["meshes"]!;
        meshes.Add(new JsonObject
        {
            ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = new JsonObject { ["POSITION"] = accessor } }),
        });
        return meshes.Count - 1;
    }

    JsonArray Accessors => (JsonArray)Json["accessors"]!;

    public int Accessor(float[] values, string type, int count)
    {
        while (_binary.Count % 4 != 0) _binary.Add(0);
        int offset = _binary.Count;
        foreach (float value in values)
        {
            byte[] bytes = new byte[4];
            BinaryPrimitives.WriteSingleLittleEndian(bytes, value);
            _binary.AddRange(bytes);
        }

        JsonArray views = (JsonArray)Json["bufferViews"]!;
        views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = values.Length * 4 });
        Accessors.Add(new JsonObject { ["bufferView"] = views.Count - 1, ["componentType"] = 5126, ["count"] = count, ["type"] = type });
        return Accessors.Count - 1;
    }

    /// <summary>Uma animação com um canal por alvo; alvos com o mesmo <c>sampler</c> compartilham o amostrador.</summary>
    public void Animation(params (int Node, string Path, int Sampler)[] channels) =>
        Animation(channels, null);

    public void Animation((int Node, string Path, int Sampler)[] channels, JsonArray? samplers)
    {
        if (Json["animations"] is not JsonArray animations) Json["animations"] = animations = new JsonArray();
        animations.Add(new JsonObject
        {
            ["channels"] = new JsonArray(channels.Select(c => (JsonNode)new JsonObject
            {
                ["sampler"] = c.Sampler, ["target"] = new JsonObject { ["node"] = c.Node, ["path"] = c.Path },
            }).ToArray()),
            ["samplers"] = samplers ?? new JsonArray(),
        });
    }

    public byte[] Build()
    {
        while (_binary.Count % 4 != 0) _binary.Add(0);
        Json["buffers"]![0]!["byteLength"] = _binary.Count;
        return Pack(Encoding.UTF8.GetBytes(Json.ToJsonString()), _binary.ToArray());
    }

    public static byte[] Pack(byte[] json, byte[]? binary, uint version = 2, uint? declaredLength = null, uint jsonType = 0x4E4F534A, uint binType = 0x004E4942)
    {
        byte[] paddedJson = json.Concat(Enumerable.Repeat((byte)' ', (4 - json.Length % 4) % 4)).ToArray();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int total = 12 + 8 + paddedJson.Length + (binary is null ? 0 : 8 + binary.Length);
        writer.Write(0x46546C67u);
        writer.Write(version);
        writer.Write(declaredLength ?? (uint)total);
        writer.Write((uint)paddedJson.Length);
        writer.Write(jsonType);
        writer.Write(paddedJson);
        if (binary is not null)
        {
            writer.Write((uint)binary.Length);
            writer.Write(binType);
            writer.Write(binary);
        }

        return stream.ToArray();
    }

    static JsonArray Floats(float[] values) => new(values.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray());
}
