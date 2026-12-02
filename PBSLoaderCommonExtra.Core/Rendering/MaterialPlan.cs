using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using PBSLoaderCommonExtra.Core.Gltf;
using PBSLoaderCommonExtra.Core.Shell;

namespace PBSLoaderCommonExtra.Core.Rendering;

/// <summary>Shader do Extra e ajustes para um material do modelo, aplicados no jogo pelo nome do material.</summary>
/// <param name="Material">Nome do material no glTF (o Piglet dá o mesmo nome ao material na Unity).</param>
/// <param name="Shader">Shader do Extra.</param>
/// <param name="Floats">Propriedades numéricas do shader.</param>
public sealed record MaterialPlan(string Material, string Shader, IReadOnlyDictionary<string, float> Floats);

/// <summary>
/// Decide o shader de cada material pelo que o Blender já exporta no glTF: modo de alfa, verniz
/// (<c>KHR_materials_clearcoat</c>), intensidade da emissão (<c>KHR_materials_emissive_strength</c>) e dupla face.
/// O criador só monta o material no Principled BSDF.
/// </summary>
public static class MaterialPlanner
{
    /// <summary>Valor de <c>_Cull</c> para não descartar a face de trás (UnityEngine.Rendering.CullMode.Off).</summary>
    public const float CullOff = 0;

    /// <summary>Valor de <c>_Cull</c> padrão (CullMode.Back).</summary>
    public const float CullBack = 2;

    /// <summary>
    /// Lê o plano gravado em <c>_gerado/materiais.json</c>, por nome de material; vazio se o arquivo não existe ou não
    /// pôde ser lido (aí os materiais seguem a troca padrão do Piglet para o Extra).
    /// </summary>
    public static IReadOnlyDictionary<string, MaterialPlan> Load(string generatedFolder)
    {
        List<MaterialPlan> plans = GeneratedJson.TryRead<List<MaterialPlan>>(generatedFolder, ExtraShaders.PlanFile) ?? new List<MaterialPlan>();
        return plans.Where(p => p?.Material is not null && p.Shader is not null && p.Floats is not null)
            .GroupBy(p => p.Material).ToDictionary(g => g.Key, g => g.First());
    }

    /// <summary>Plano para cada material com nome; materiais em modo <c>MASK</c> ficam com o Piglet.</summary>
    public static IReadOnlyList<MaterialPlan> Plan(JsonObject gltf)
    {
        if (gltf["materials"] is not JsonArray materials) return new List<MaterialPlan>();
        // Dois materiais com o mesmo nome e shaders diferentes não podem ser separados no jogo (a busca é pelo nome):
        // nenhum dos dois entra no plano, e cada um fica com a troca padrão pelo shader do Piglet.
        return materials.OfType<JsonObject>()
            .Select(PlanOne)
            .Where(plan => plan is not null)
            .GroupBy(plan => plan!.Material)
            .Where(group => group.Select(plan => plan!.Shader).Distinct().Count() == 1)
            .Select(group => group.First()!)
            .ToList();
    }

    static MaterialPlan? PlanOne(JsonObject material)
    {
        string? name = JsonRead.String(material["name"]);
        string alphaMode = JsonRead.String(material["alphaMode"]) ?? "OPAQUE";
        if (string.IsNullOrEmpty(name) || alphaMode == "MASK") return null;

        var floats = new Dictionary<string, float>
        {
            ["_Cull"] = material["doubleSided"] is JsonValue sided && sided.TryGetValue(out bool doubleSided) && doubleSided ? CullOff : CullBack,
        };

        JsonNode? extensions = material["extensions"];
        if (JsonRead.Float(JsonRead.Get(JsonRead.Get(extensions, "KHR_materials_emissive_strength"), "emissiveStrength")) is float strength)
            floats["_emissiveStrength"] = strength;

        if (alphaMode == "BLEND") return new MaterialPlan(name, ExtraShaders.Glass, floats);

        JsonNode? clearcoat = JsonRead.Get(extensions, "KHR_materials_clearcoat");
        float coat = JsonRead.Float(JsonRead.Get(clearcoat, "clearcoatFactor")) ?? 0f;
        if (coat <= 0f) return new MaterialPlan(name, ExtraShaders.Standard, floats);

        floats["_clearcoat"] = coat;
        floats["_clearcoatRoughness"] = JsonRead.Float(JsonRead.Get(clearcoat, "clearcoatRoughnessFactor")) ?? 0f;
        return new MaterialPlan(name, ExtraShaders.Paint, floats);
    }
}
