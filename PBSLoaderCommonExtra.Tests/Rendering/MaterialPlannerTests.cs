using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using PBSLoaderCommonExtra.Core.Conversion;
using PBSLoaderCommonExtra.Core.Rendering;
using PBSLoaderCommonExtra.Core.Shell;
using PBSLoaderCommonExtra.Tests.Gltf;
using PBSLoaderCommonExtra.Tests.Manifest;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Rendering;

public sealed class MaterialPlannerTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), "extra-plan-" + Guid.NewGuid().ToString("N"));

    public MaterialPlannerTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
    }

    static JsonObject Gltf(params string[] materials) =>
        (JsonObject)JsonNode.Parse("{\"materials\":[" + string.Join(",", materials) + "]}")!;

    [Fact]
    public void OpaqueMaterialBecomesStandardWithBackFaceCulling()
    {
        MaterialPlan plan = Assert.Single(MaterialPlanner.Plan(Gltf("{\"name\":\"cromo\"}")));

        Assert.Equal(("cromo", ExtraShaders.Standard), (plan.Material, plan.Shader));
        Assert.Equal(MaterialPlanner.CullBack, plan.Floats["_Cull"]);
    }

    [Fact]
    public void ClearcoatBecomesPaintWithItsRoughness()
    {
        MaterialPlan plan = Assert.Single(MaterialPlanner.Plan(Gltf(
            "{\"name\":\"pintura\",\"doubleSided\":true,\"extensions\":{\"KHR_materials_clearcoat\":{\"clearcoatFactor\":0.8,\"clearcoatRoughnessFactor\":0.1}}}")));

        Assert.Equal(ExtraShaders.Paint, plan.Shader);
        Assert.Equal(0.8f, plan.Floats["_clearcoat"]);
        Assert.Equal(0.1f, plan.Floats["_clearcoatRoughness"]);
        Assert.Equal(MaterialPlanner.CullOff, plan.Floats["_Cull"]);
    }

    [Fact]
    public void ZeroClearcoatStaysStandard()
    {
        MaterialPlan plan = Assert.Single(MaterialPlanner.Plan(Gltf(
            "{\"name\":\"fosco\",\"extensions\":{\"KHR_materials_clearcoat\":{\"clearcoatFactor\":0}}}")));

        Assert.Equal(ExtraShaders.Standard, plan.Shader);
    }

    [Fact]
    public void ClearcoatWithoutRoughnessUsesZero()
    {
        MaterialPlan plan = Assert.Single(MaterialPlanner.Plan(Gltf(
            "{\"name\":\"p\",\"extensions\":{\"KHR_materials_clearcoat\":{\"clearcoatFactor\":1}}}")));

        Assert.Equal(0f, plan.Floats["_clearcoatRoughness"]);
    }

    [Fact]
    public void BlendBecomesGlassAndKeepsEmissiveStrength()
    {
        MaterialPlan plan = Assert.Single(MaterialPlanner.Plan(Gltf(
            "{\"name\":\"vidro\",\"alphaMode\":\"BLEND\",\"extensions\":{\"KHR_materials_emissive_strength\":{\"emissiveStrength\":3}}}")));

        Assert.Equal(ExtraShaders.Glass, plan.Shader);
        Assert.Equal(3f, plan.Floats["_emissiveStrength"]);
    }

    [Theory]
    [InlineData("{\"name\":\"recorte\",\"alphaMode\":\"MASK\"}")]
    [InlineData("{\"alphaMode\":\"OPAQUE\"}")]
    [InlineData("{\"name\":\"\"}")]
    public void MaskAndNamelessMaterialsAreLeftToPiglet(string material)
    {
        Assert.Empty(MaterialPlanner.Plan(Gltf(material)));
    }

    [Fact]
    public void RepeatedNameWithDifferentShadersIsLeftOut()
    {
        Assert.Empty(MaterialPlanner.Plan(Gltf("{\"name\":\"a\"}", "{\"name\":\"a\",\"alphaMode\":\"BLEND\"}", "5")));
    }

    [Fact]
    public void RepeatedNameWithTheSameShaderKeepsTheFirst()
    {
        var plans = MaterialPlanner.Plan(Gltf("{\"name\":\"a\",\"doubleSided\":true}", "{\"name\":\"a\"}"));

        Assert.Equal(MaterialPlanner.CullOff, Assert.Single(plans).Floats["_Cull"]);
    }

    [Fact]
    public void PlanEntryWithoutFloatsIsIgnored()
    {
        File.WriteAllText(Path.Combine(_folder, ExtraShaders.PlanFile), "[{\"Material\":\"a\",\"Shader\":\"Extra/Paint\"},{\"Material\":\"b\",\"Shader\":\"Extra/Standard\",\"Floats\":{}}]");

        Assert.Equal(new[] { "b" }, MaterialPlanner.Load(_folder).Keys);
    }

    [Fact]
    public void ModelWithoutMaterialsHasNoPlan()
    {
        Assert.Empty(MaterialPlanner.Plan(new JsonObject()));
    }

    [Fact]
    public void PlanWrittenByTheBuildIsReadBack()
    {
        string package = Path.Combine(_folder, "Pacote");
        Directory.CreateDirectory(package);
        File.WriteAllText(Path.Combine(package, "pacote.toml"), PackageFolder.ValidManifest);
        TestGlb glb = SampleBus.Glb();
        glb.Json["materials"] = JsonNode.Parse("[{\"name\":\"pintura\",\"extensions\":{\"KHR_materials_clearcoat\":{\"clearcoatFactor\":1}}}]");
        File.WriteAllBytes(Path.Combine(package, "modelo.glb"), glb.Build());

        Assert.Equal(BuildStatus.Built, PackageBuilder.Build(package).Status);
        var plans = MaterialPlanner.Load(Path.Combine(package, "_gerado"));

        Assert.Equal(ExtraShaders.Paint, plans["pintura"].Shader);
        Assert.Equal(1f, plans["pintura"].Floats["_clearcoat"]);
    }

    [Fact]
    public void MissingOrCorruptPlanIsEmpty()
    {
        Assert.Empty(MaterialPlanner.Load(_folder));
        File.WriteAllText(Path.Combine(_folder, ExtraShaders.PlanFile), "{ quebrado");
        Assert.Empty(MaterialPlanner.Load(_folder));
        File.WriteAllText(Path.Combine(_folder, ExtraShaders.PlanFile), "null");
        Assert.Empty(MaterialPlanner.Load(_folder));
    }

    [Fact]
    public void ConversionCarriesThePlan()
    {
        File.WriteAllText(Path.Combine(_folder, "pacote.toml"), PackageFolder.ValidManifest);
        File.WriteAllBytes(Path.Combine(_folder, "modelo.glb"), new byte[] { 1 });
        var manifest = Core.Manifest.PackageManifestReader.Read(_folder).Manifest!;
        TestGlb glb = SampleBus.Glb();
        glb.Json["materials"] = JsonNode.Parse("[{\"name\":\"vidro\",\"alphaMode\":\"BLEND\"}]");

        ConversionResult result = ModelConverter.Convert(manifest, glb.Build());

        Assert.Equal(ExtraShaders.Glass, Assert.Single(result.Materials!).Shader);
    }

    [Fact]
    public void ConversionCopiesBaseColorTextureToEmissiveWhenEmissiveTextureIsMissing()
    {
        File.WriteAllText(Path.Combine(_folder, "pacote.toml"), PackageFolder.ValidManifest);
        File.WriteAllBytes(Path.Combine(_folder, "modelo.glb"), new byte[] { 1 });
        var manifest = Core.Manifest.PackageManifestReader.Read(_folder).Manifest!;
        TestGlb glb = SampleBus.Glb();
        glb.Json["materials"] = JsonNode.Parse("[{\"name\":\"luz\",\"pbrMetallicRoughness\":{\"baseColorTexture\":{\"index\":3}},\"emissiveFactor\":[1,1,1]}]");

        ConversionResult result = ModelConverter.Convert(manifest, glb.Build());
        var converted = Core.Gltf.GlbContainer.Read(result.Glb!, "modelo.glb", new System.Collections.Generic.List<Core.Diagnostics.PackageDiagnostic>());
        JsonNode? emissiveTex = converted!.Json["materials"]![0]!["emissiveTexture"];

        Assert.NotNull(emissiveTex);
        Assert.Equal(3, emissiveTex!["index"]!.GetValue<int>());
    }
}
