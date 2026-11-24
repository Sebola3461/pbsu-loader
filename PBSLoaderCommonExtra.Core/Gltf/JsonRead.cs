using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;

namespace PBSLoaderCommonExtra.Core.Gltf;

/// <summary>
/// Leituras do JSON do glTF que devolvem null em vez de lançar quando o tipo não é o esperado. O indexador de
/// <see cref="JsonNode"/> lança se o nó não for objeto ou lista, e o GLB vem de terceiros.
/// </summary>
internal static class JsonRead
{
    public static JsonNode? Get(JsonNode? node, string property) => node is JsonObject o ? o[property] : null;

    public static JsonNode? At(JsonNode? node, int? index) =>
        node is JsonArray a && index is int i && i >= 0 && i < a.Count ? a[i] : null;

    public static int? Int(JsonNode? node) => node is JsonValue v && v.TryGetValue(out int i) ? i : null;

    public static float? Float(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        float value;
        if (v.TryGetValue(out float f)) value = f;
        else if (v.TryGetValue(out double d)) value = (float)d;
        else return null;
        return float.IsFinite(value) ? value : null;
    }

    public static string? String(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    public static float[]? Floats(JsonNode? node, int count)
    {
        if (node is not JsonArray array || array.Count != count) return null;
        var values = new float[count];
        for (int i = 0; i < count; i++)
        {
            if (Float(array[i]) is not float value) return null;
            values[i] = value;
        }

        return values;
    }

    public static List<int>? Ints(JsonNode? node)
    {
        if (node is null) return new List<int>();
        if (node is not JsonArray array) return null;
        List<int?> values = array.Select(Int).ToList();
        return values.Any(v => v is null) ? null : values.Select(v => v!.Value).ToList();
    }

    public static Vector3? Vector3(JsonNode? node) =>
        Floats(node, 3) is { } v ? new System.Numerics.Vector3(v[0], v[1], v[2]) : null;
}
