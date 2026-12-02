using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using PBSLoaderCommonExtra.Core.Conversion;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Gltf;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Shell;
using PBSLoaderCommonExtra.Tests.Gltf;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Conversion;

public class ArticulatedConversionTests
{
    static readonly PartSection Trailer = new(7000, "Reboque", "Reboque.E", "Reboque.D", "Junta");

    static PackageManifest Manifest(params PartSection[] parts) =>
        new(1, "teste", "Teste", "Autor", "1.0.0",
            new ModelSection("modelo.glb", ModelFront.PositiveZ),
            new ChassisSection(parts.Length == 2 ? ChassisType.BiArticulated : ChassisType.Articulated, 11000),
            new WheelsSection(0.52, "Roda.DE", "Roda.DD", "Roda.TE", "Roda.TD"),
            null, Array.Empty<DoorSection>(), null,
            Array.Empty<PBSLoaderCommonExtra.Core.State.ValueDefinition>(), parts);

    // Frente do SampleBus, junta no meio e reboque com as rodas como filhas do nó com o prefixo.
    static TestGlb ArticulatedBus(bool wheelsUnderTrailer = true, bool trailerMesh = true)
    {
        TestGlb glb = SampleBus.Glb();
        glb.Node("Junta", new[] { 0f, 0.6f, -5.8f });
        int trailer = glb.Node("Reboque", new[] { 0f, 0f, 0f });
        glb.Node("Reboque.Carroceria", new[] { 0f, 1.75f, -9.6f }, trailer, withMesh: trailerMesh);
        int? parent = wheelsUnderTrailer ? trailer : null;
        glb.Node("Reboque.E", new[] { 0.95f, 0.52f, -11f }, parent, withMesh: true);
        glb.Node("Reboque.D", new[] { -0.95f, 0.52f, -11f }, parent, withMesh: true);
        return glb;
    }

    static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"esperado {expected}, veio {actual}");

    static GltfDocument Reopen(byte[] glb) =>
        GltfDocument.Open(GlbContainer.Read(glb, "modelo.glb", new List<PackageDiagnostic>())!, out _)!;

    [Fact]
    public void PartNodesGetThePartSuffixAndTheWheelsTheThirdWheelNames()
    {
        ConversionResult result = ModelConverter.Convert(Manifest(Trailer), ArticulatedBus().Build());

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        string[] names = Reopen(result.Glb!).NodeNames().ToArray();
        Assert.Contains("Reboque_t1_", names);
        Assert.Contains("Reboque.Carroceria_t1_", names);
        Assert.Contains("_wheel_rl2_", names);
        Assert.Contains("_wheel_rr2_", names);
        Assert.Contains("Junta", names);
    }

    [Fact]
    public void LayoutMeasuresThePartAndKeepsItOutOfTheFrontBox()
    {
        ModelLayout layout = ModelConverter.Convert(Manifest(Trailer), ArticulatedBus().Build()).Layout!;

        PartLayout part = Assert.Single(layout.Parts!);
        Near(new Vector3(-0.95f, 0.52f, -11f), part.WheelLeft);
        Near(new Vector3(0.95f, 0.52f, -11f), part.WheelRight);
        Near(new Vector3(0, 0.6f, -5.8f), part.Joint);
        Assert.Equal(-11.5f, part.BoundsMin.Z, 3);
        Assert.Equal(-9.1f, part.BoundsMax.Z, 3);
        Assert.True(layout.BoundsMin.Z > -1f, $"a caixa da frente foi até {layout.BoundsMin.Z}");
    }

    [Fact]
    public void PartWheelsOutsideThePrefixStillBelongToThePart()
    {
        ModelLayout layout = ModelConverter.Convert(Manifest(Trailer), ArticulatedBus(wheelsUnderTrailer: false).Build()).Layout!;

        Assert.True(layout.BoundsMin.Z > -1f, $"a caixa da frente foi até {layout.BoundsMin.Z}");
        Assert.Equal(-11.5f, Assert.Single(layout.Parts!).BoundsMin.Z, 3);
    }

    [Fact]
    public void RigidBusHasNoParts()
    {
        ConversionResult result = ModelConverter.Convert(Manifest() with { Chassis = new ChassisSection(ChassisType.Rigid, 11000) }, SampleBus.Glb().Build());

        Assert.Null(result.Layout!.Parts);
    }

    [Fact]
    public void MissingPrefixIsAnError()
    {
        ConversionResult result = ModelConverter.Convert(Manifest(Trailer with { NodePrefix = "Sanfona" }), ArticulatedBus().Build());

        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.NodeNotFound && d.Message.Contains("\"Sanfona\""));
    }

    [Fact]
    public void OverlappingPrefixesAreAnError()
    {
        PartSection second = new(6000, "Reboque.C", "Roda.X", "Roda.Y", "Junta2");
        TestGlb glb = ArticulatedBus();
        glb.Node("Junta2", new[] { 0f, 0.6f, -13f });
        glb.Node("Roda.X", new[] { 0.95f, 0.52f, -16f });
        glb.Node("Roda.Y", new[] { -0.95f, 0.52f, -16f });

        ConversionResult result = ModelConverter.Convert(Manifest(Trailer, second), glb.Build());

        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.AmbiguousNode && d.Message.Contains("partes 1 e 2"));
    }

    [Fact]
    public void MissingJointIsAnError()
    {
        ConversionResult result = ModelConverter.Convert(Manifest(Trailer with { Joint = "Pivo" }), ArticulatedBus().Build());

        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.NodeNotFound && d.Message.Contains("\"Pivo\""));
    }

    [Fact]
    public void JointOutsideTheSceneIsAnError()
    {
        TestGlb glb = ArticulatedBus();
        ((JsonArray)glb.Json["nodes"]!).Add(new JsonObject { ["name"] = "Solta" });

        ConversionResult result = ModelConverter.Convert(Manifest(Trailer with { Joint = "Solta" }), glb.Build());

        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.NodeNotFound && d.Message.Contains("não está na cena"));
    }

    [Fact]
    public void PartWithoutMeshIsAnError()
    {
        TestGlb glb = SampleBus.Glb();
        glb.Node("Junta", new[] { 0f, 0.6f, -5.8f });
        int trailer = glb.Node("Reboque", new[] { 0f, 0f, 0f });
        glb.Node("Reboque.E", new[] { 0.95f, 0.52f, -11f });
        glb.Node("Reboque.D", new[] { -0.95f, 0.52f, -11f });
        glb.Node("Reboque.Vazio", new[] { 0f, 1f, -9f }, trailer);

        ConversionResult result = ModelConverter.Convert(Manifest(Trailer), glb.Build());

        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.InvalidModel && d.Message.Contains("parte 1 não tem nenhuma malha"));
    }

    [Theory]
    [InlineData("Enfeite_t1_")]
    [InlineData("_wheel_rl2_")]
    public void GameMarkersOutsideTheManifestAreAnError(string name)
    {
        TestGlb glb = ArticulatedBus();
        glb.Node(name, new[] { 0f, 1f, 0f });

        ConversionResult result = ModelConverter.Convert(Manifest(Trailer), glb.Build());

        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.AmbiguousNode && d.Message.Contains(name));
    }

    [Theory]
    [InlineData(VehicleSide.Left, 3, "_wheel_rl2_")]
    [InlineData(VehicleSide.Right, 4, "_wheel_rr3_")]
    public void ExtraWheelNamesFollowTheGame(VehicleSide side, int wheel, string expected) =>
        Assert.Equal(expected, GameNodeNames.ExtraWheel(side, wheel));

    [Fact]
    public void ArticulationBellowsMeshIsBakedToIdentityTransformAndSetsStartEndFromBounds()
    {
        TestGlb glb = ArticulatedBus();
        // Sanfona com rotação de -90° em X e translação para a junta (como um nó importado no Blender).
        float s = MathF.Sqrt(0.5f);
        int bellows = glb.Node("_articulation1_ref007_", new[] { 0f, 0.6f, -5.8f }, rotation: new[] { 0f, s, -s, 0f });
        int mesh = glb.Mesh(new[] { -1.2f, -0.8f, -2.5f }, new[] { 1.2f, 0.9f, 0.3f });
        int posAccessor = glb.Accessor(new float[] { -1.2f, -0.8f, -2.5f, 1.2f, 0.9f, 0.3f }, "VEC3", 2);
        int normAccessor = glb.Accessor(new float[] { 0f, 1f, 0f, 0f, 0f, 1f }, "VEC3", 2);
        var attrs = (JsonObject)glb.Json["meshes"]![mesh]!["primitives"]![0]!["attributes"]!;
        attrs["POSITION"] = posAccessor;
        attrs["NORMAL"] = normAccessor;
        glb.Json["nodes"]![bellows]!["mesh"] = mesh;

        ConversionResult result = ModelConverter.Convert(Manifest(Trailer), glb.Build());

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        GltfDocument document = Reopen(result.Glb!);
        int convertedNode = document.FindNodes("_articulation1_ref007_").Single();
        Assert.Equal(Matrix4x4.Identity, document.LocalMatrix(convertedNode));

        PartLayout part = Assert.Single(result.Layout!.Parts!);
        Assert.NotNull(part.ArticulationStart);
        Assert.NotNull(part.ArticulationEnd);
        Assert.Equal(-5.0f, part.ArticulationStart!.Value.Z, 2);
        Assert.Equal(-6.7f + 1.7f / 11f, part.ArticulationEnd!.Value.Z, 2);
    }

    static ManifestReadResult ParseWithDummyModel(string toml)
    {
        string dir = Path.Combine(Path.GetTempPath(), "extra-chassis-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "modelo.glb"), Array.Empty<byte>());
            return PackageManifestReader.Parse(toml, dir);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData(true, "6x2")]
    [InlineData(false, "6x2_nodirectional")]
    public void Trucado6x2MapsSecondRearAxleAndGeneratesTemplate(bool directional, string expectedTemplate)
    {
        TestGlb glb = SampleBus.Glb();
        glb.Node("Roda.T2E", new[] { 0.95f, 0.52f, -4.4f }, withMesh: true);
        glb.Node("Roda.T2D", new[] { -0.95f, 0.52f, -4.4f }, withMesh: true);

        string toml = $"""
            formato = 1
            id = "teste-trucado"
            nome = "Teste Trucado"
            autor = "Autor"
            versao = "1.0.0"

            [modelo]
            arquivo = "modelo.glb"

            [chassi]
            tipo = "trucado"
            massa_kg = 14000
            direcional = {(directional ? "true" : "false")}

            [rodas]
            raio_m = 0.52
            dianteira_esquerda = "Roda.DE"
            dianteira_direita = "Roda.DD"
            traseira_esquerda = "Roda.TE"
            traseira_direita = "Roda.TD"
            traseira_2_esquerda = "Roda.T2E"
            traseira_2_direita = "Roda.T2D"
            """;

        ManifestReadResult read = ParseWithDummyModel(toml);
        Assert.True(read.Succeeded, string.Join("\n", read.Diagnostics));
        Assert.Equal(ChassisType.Rigid6x2, read.Manifest!.Chassis.Type);
        Assert.Equal(directional, read.Manifest.Chassis.DirectionalRear);

        ConversionResult result = ModelConverter.Convert(read.Manifest, glb.Build());
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        string[] names = Reopen(result.Glb!).NodeNames().ToArray();
        Assert.Contains("_wheel_fl_", names);
        Assert.Contains("_wheel_rl_", names);
        Assert.Contains("_wheel_rl2_", names);
        Assert.Contains("_wheel_rr2_", names);

        ShellFiles shell = ShellGenerator.Generate(read.Manifest, result.Layout!, "teste");
        string wheelsText = shell.GeneratedFiles["rodas.txt"];
        Assert.Contains($"template={expectedTemplate}", shell.IniText);
        Assert.Contains("[leftwheel3]", wheelsText);
        Assert.Contains("[rightwheel3]", wheelsText);
        Assert.DoesNotContain("[leftwheel4]", wheelsText);
    }

    [Fact]
    public void TrucadoFrontalMapsSecondFrontAxleToSlot3AndUsesNoDirectionalTemplate()
    {
        TestGlb glb = SampleBus.Glb();
        glb.Node("Roda.D2E", new[] { 0.95f, 0.52f, 1.5f }, withMesh: true);
        glb.Node("Roda.D2D", new[] { -0.95f, 0.52f, 1.5f }, withMesh: true);

        string toml = """
            formato = 1
            id = "vw-26280"
            nome = "VW 26.280"
            autor = "Autor"
            versao = "1.0.0"

            [modelo]
            arquivo = "modelo.glb"

            [chassi]
            tipo = "trucado_frontal"
            massa_kg = 15000

            [rodas]
            raio_m = 0.52
            dianteira_esquerda = "Roda.DE"
            dianteira_direita = "Roda.DD"
            dianteira_2_esquerda = "Roda.D2E"
            dianteira_2_direita = "Roda.D2D"
            traseira_esquerda = "Roda.TE"
            traseira_direita = "Roda.TD"
            """;

        ManifestReadResult read = ParseWithDummyModel(toml);
        Assert.True(read.Succeeded, string.Join("\n", read.Diagnostics));
        Assert.Equal(ChassisType.TwinSteer6x2, read.Manifest!.Chassis.Type);

        ConversionResult result = ModelConverter.Convert(read.Manifest, glb.Build());
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        string[] names = Reopen(result.Glb!).NodeNames().ToArray();
        Assert.Contains("_wheel_rl2_", names);
        Assert.Contains("_wheel_rr2_", names);

        ShellFiles shell = ShellGenerator.Generate(read.Manifest, result.Layout!, "teste");
        string wheelsText = shell.GeneratedFiles["rodas.txt"];
        Assert.Contains("template=6x2_nodirectional", shell.IniText);
        Assert.Contains("[leftwheel3]", wheelsText);
        Assert.Contains("posZ=1.5", wheelsText);
    }

    [Theory]
    [InlineData(true, "8x2")]
    [InlineData(false, "8x2_nodirectional")]
    public void TrucadoDuplo8x2MapsFourAxlesInOrder(bool directional, string expectedTemplate)
    {
        TestGlb glb = SampleBus.Glb();
        glb.Node("Roda.D2E", new[] { 0.95f, 0.52f, 1.5f }, withMesh: true);
        glb.Node("Roda.D2D", new[] { -0.95f, 0.52f, 1.5f }, withMesh: true);
        glb.Node("Roda.T2E", new[] { 0.95f, 0.52f, -4.4f }, withMesh: true);
        glb.Node("Roda.T2D", new[] { -0.95f, 0.52f, -4.4f }, withMesh: true);

        string toml = $"""
            formato = 1
            id = "dd-8x2"
            nome = "DD 8x2"
            autor = "Autor"
            versao = "1.0.0"

            [modelo]
            arquivo = "modelo.glb"

            [chassi]
            tipo = "trucado_duplo"
            massa_kg = 18000
            direcional = {(directional ? "true" : "false")}

            [rodas]
            raio_m = 0.52
            dianteira_esquerda = "Roda.DE"
            dianteira_direita = "Roda.DD"
            dianteira_2_esquerda = "Roda.D2E"
            dianteira_2_direita = "Roda.D2D"
            traseira_esquerda = "Roda.TE"
            traseira_direita = "Roda.TD"
            traseira_2_esquerda = "Roda.T2E"
            traseira_2_direita = "Roda.T2D"
            """;

        ManifestReadResult read = ParseWithDummyModel(toml);
        Assert.True(read.Succeeded, string.Join("\n", read.Diagnostics));
        Assert.Equal(ChassisType.Rigid8x2, read.Manifest!.Chassis.Type);

        ConversionResult result = ModelConverter.Convert(read.Manifest, glb.Build());
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        string[] names = Reopen(result.Glb!).NodeNames().ToArray();
        Assert.Contains("_wheel_fl_", names);
        Assert.Contains("_wheel_rl_", names);
        Assert.Contains("_wheel_rl2_", names);
        Assert.Contains("_wheel_rl3_", names);
        Assert.Contains("_wheel_rr3_", names);

        ShellFiles shell = ShellGenerator.Generate(read.Manifest, result.Layout!, "teste");
        string wheelsText = shell.GeneratedFiles["rodas.txt"];
        Assert.Contains($"template={expectedTemplate}", shell.IniText);
        Assert.Contains("[leftwheel4]", wheelsText);
        Assert.Contains("[rightwheel4]", wheelsText);
    }

    [Fact]
    public void SuperArticulatedMapsTwoTrailerAxlesAndUsesPusherDoubleTemplate()
    {
        TestGlb glb = ArticulatedBus();
        int trailer = 0;
        for (int i = 0; i < glb.Json["nodes"]!.AsArray().Count; i++)
            if (glb.Json["nodes"]![i]!["name"]?.GetValue<string>() == "Reboque")
                trailer = i;
        glb.Node("Reboque.E2", new[] { 0.95f, 0.52f, -12.6f }, trailer, withMesh: true);
        glb.Node("Reboque.D2", new[] { -0.95f, 0.52f, -12.6f }, trailer, withMesh: true);

        string toml = """
            formato = 1
            id = "o500uda"
            nome = "O-500UDA"
            autor = "Autor"
            versao = "1.0.0"

            [modelo]
            arquivo = "modelo.glb"

            [chassi]
            tipo = "superarticulado"
            massa_kg = 11000

            [rodas]
            raio_m = 0.52
            dianteira_esquerda = "Roda.DE"
            dianteira_direita = "Roda.DD"
            traseira_esquerda = "Roda.TE"
            traseira_direita = "Roda.TD"

            [[parte]]
            massa_kg = 8500
            prefixo = "Reboque"
            roda_esquerda = "Reboque.E"
            roda_direita = "Reboque.D"
            roda_2_esquerda = "Reboque.E2"
            roda_2_direita = "Reboque.D2"
            junta = "Junta"
            """;

        ManifestReadResult read = ParseWithDummyModel(toml);
        Assert.True(read.Succeeded, string.Join("\n", read.Diagnostics));
        Assert.Equal(ChassisType.SuperArticulated, read.Manifest!.Chassis.Type);

        ConversionResult result = ModelConverter.Convert(read.Manifest, glb.Build());
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        string[] names = Reopen(result.Glb!).NodeNames().ToArray();
        Assert.Contains("_wheel_rl2_", names);
        Assert.Contains("_wheel_rr2_", names);
        Assert.Contains("_wheel_rl3_", names);
        Assert.Contains("_wheel_rr3_", names);

        ShellFiles shell = ShellGenerator.Generate(read.Manifest, result.Layout!, "teste");
        string wheelsText = shell.GeneratedFiles["rodas.txt"];
        Assert.Contains("template=articulated_pusher_double", shell.IniText);
        Assert.Contains("[leftwheel4]", wheelsText);
        Assert.Contains("posZ=-12.6", wheelsText);
    }
}
