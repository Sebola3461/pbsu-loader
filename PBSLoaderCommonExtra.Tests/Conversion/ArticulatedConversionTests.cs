using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using PBSLoaderCommonExtra.Core.Conversion;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Gltf;
using PBSLoaderCommonExtra.Core.Manifest;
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
}
