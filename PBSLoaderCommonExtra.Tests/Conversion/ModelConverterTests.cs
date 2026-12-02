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

public class ModelConverterTests
{
    const float Tolerance = 1e-4f;

    static PackageManifest Manifest(ModelFront front = ModelFront.PositiveZ, bool steering = true, bool seats = true,
        params DoorSection[] doors) =>
        new(1, "teste", "Teste", "Autor", "1.0.0",
            new ModelSection("modelo.glb", front),
            new ChassisSection(ChassisType.Rigid, 11000),
            new WheelsSection(0.52, "Roda.DE", "Roda.DD", "Roda.TE", "Roda.TD"),
            steering ? new SteeringWheelSection("Volante", 2.5) : null,
            doors,
            seats ? new SeatsSection("Banco") : null,
            System.Array.Empty<PBSLoaderCommonExtra.Core.State.ValueDefinition>());

    static TestGlb BlenderBus() => SampleBus.Glb();

    static readonly DoorSection[] TwoRightDoors =
    {
        new(VehicleSide.Right, new[] { "Porta1.A", "Porta1.B" }, DoorUse.Entrance),
        new(VehicleSide.Right, new[] { "Porta2" }, DoorUse.Exit),
    };

    static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < Tolerance, $"esperado {expected}, veio {actual}");

    static GltfDocument Reopen(byte[] glb) =>
        GltfDocument.Open(GlbContainer.Read(glb, "modelo.glb", new List<PackageDiagnostic>())!, out _)!;

    static PackageDiagnostic SingleError(ConversionResult result, string code)
    {
        Assert.False(result.Succeeded);
        return Assert.Single(result.Diagnostics, d => d.Code == code);
    }

    [Fact]
    public void BlenderModelEndsWithFrontAtPlusZAndDriverLeftAtMinusX()
    {
        ConversionResult result = ModelConverter.Convert(Manifest(doors: TwoRightDoors), BlenderBus().Build());

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        ModelLayout layout = result.Layout!;
        Near(new Vector3(-0.95f, 0.52f, 3.7f), layout.WheelFrontLeft);
        Near(new Vector3(0.95f, 0.52f, 3.7f), layout.WheelFrontRight);
        Near(new Vector3(-0.95f, 0.52f, -2.3f), layout.WheelRearLeft);
        Near(new Vector3(0.95f, 0.52f, -2.3f), layout.WheelRearRight);
        Near(new Vector3(-0.7f, 1.5f, 5.6f), layout.SteeringWheel!.Value);
        Assert.Equal(2, layout.SeatCount);
    }

    [Fact]
    public void DoorsAreNumberedPerSideAndPlacedOnTheRight()
    {
        ConversionResult result = ModelConverter.Convert(Manifest(doors: TwoRightDoors), BlenderBus().Build());

        Assert.Collection(result.Layout!.Doors,
            first =>
            {
                Assert.Equal((VehicleSide.Right, 1, DoorUse.Entrance), (first.Side, first.Number, first.Use));
                Near(new Vector3(1.27f, 1.6f, 5.35f), first.Leaves[0]);
                Near(new Vector3(1.27f, 1.6f, 4.85f), first.Leaves[1]);
            },
            second =>
            {
                Assert.Equal((2, DoorUse.Exit), (second.Number, second.Use));
                Near(new Vector3(1.27f, 1.6f, -0.5f), Assert.Single(second.Leaves));
            });
    }

    [Fact]
    public void NodesAreRenamedToGameMarkers()
    {
        ConversionResult result = ModelConverter.Convert(Manifest(doors: TwoRightDoors), BlenderBus().Build());
        GltfDocument document = Reopen(result.Glb!);
        var names = Enumerable.Range(0, document.NodeCount).Select(document.NodeName).ToList();

        Assert.Equal(new[]
        {
            "Carroceria", "_wheel_fl_", "_wheel_fr_", "_wheel_rl_", "_wheel_rr_", "_steering_wheel_",
            "_rdoor_1x1_", "_rdoor_1x2_", "_rdoor_2x1_", "_sit_.001", "_sit_.002",
        }, names);
    }

    [Fact]
    public void ConvertedPositionsAreWhatTheGameSeesAfterPiglet()
    {
        ConversionResult result = ModelConverter.Convert(Manifest(), BlenderBus().Build());
        GltfDocument document = Reopen(result.Glb!);
        int wheel = document.FindNodes("_wheel_fl_").Single();

        Near(result.Layout!.WheelFrontLeft, ModelConverter.ToGame(document.WorldMatrices()[wheel].Translation));
    }

    [Fact]
    public void ModelAlreadyFacingMinusZIsNotTurned()
    {
        var glb = new TestGlb();
        glb.Node("Carroceria", withMesh: true);
        glb.Node("Roda.DE", new[] { -0.95f, 0.52f, -3.7f });
        glb.Node("Roda.DD", new[] { 0.95f, 0.52f, -3.7f });
        glb.Node("Roda.TE", new[] { -0.95f, 0.52f, 2.3f });
        glb.Node("Roda.TD", new[] { 0.95f, 0.52f, 2.3f });

        ConversionResult result = ModelConverter.Convert(Manifest(ModelFront.NegativeZ, steering: false, seats: false), glb.Build());

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Near(new Vector3(-0.95f, 0.52f, 3.7f), result.Layout!.WheelFrontLeft);
        Assert.Null(result.Layout.SteeringWheel);
    }

    [Fact]
    public void WheelsUnderARootAreTurnedWithIt()
    {
        var glb = new TestGlb();
        int root = glb.Node("Onibus", new[] { 0f, 0f, 1f }, withMesh: true);
        glb.Node("Roda.DE", new[] { 0.95f, 0.52f, 3.7f }, parent: root);
        glb.Node("Roda.DD", new[] { -0.95f, 0.52f, 3.7f }, parent: root);
        glb.Node("Roda.TE", new[] { 0.95f, 0.52f, -2.3f }, parent: root);
        glb.Node("Roda.TD", new[] { -0.95f, 0.52f, -2.3f }, parent: root);

        ConversionResult result = ModelConverter.Convert(Manifest(steering: false, seats: false), glb.Build());

        Near(new Vector3(-0.95f, 0.52f, 4.7f), result.Layout!.WheelFrontLeft);
    }

    [Fact]
    public void RootWithMatrixIsTurnedInPlace()
    {
        TestGlb glb = BlenderBus();
        JsonObject body = (JsonObject)glb.Json["nodes"]![0]!;
        body.Remove("translation");
        body["matrix"] = new JsonArray(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 1.5f, 0.7f, 1);

        ConversionResult result = ModelConverter.Convert(Manifest(), glb.Build());
        GltfDocument document = Reopen(result.Glb!);

        Assert.NotNull(document.Json["nodes"]![0]!["matrix"]);
        Near(new Vector3(0, 1.5f, 0.7f), ModelConverter.ToGame(document.WorldMatrices()[0].Translation));
    }

    [Fact]
    public void BoundsCoverEveryMeshInGameCoordinates()
    {
        ConversionResult result = ModelConverter.Convert(Manifest(), BlenderBus().Build());

        Near(new Vector3(-0.5f, 1.0f, 0.2f), result.Layout!.BoundsMin);
        Near(new Vector3(0.5f, 2.0f, 1.2f), result.Layout.BoundsMax);
    }

    [Fact]
    public void RootTranslationAndRotationAnimationsAreTurnedButChildAnimationsAreNot()
    {
        TestGlb glb = BlenderBus();
        int time = glb.Accessor(new float[] { 0, 1 }, "SCALAR", 2);
        int moves = glb.Accessor(new float[] { 0, 0, 1, 0, 0, 2 }, "VEC3", 2);
        int turns = glb.Accessor(new float[] { 0, 0, 0, 1, 0, 0, 0, 1 }, "VEC4", 2);
        var samplers = new JsonArray(
            new JsonObject { ["input"] = time, ["output"] = moves },
            new JsonObject { ["input"] = time, ["output"] = turns });
        glb.Animation(new[] { (1, "translation", 0), (9, "translation", 0), (1, "rotation", 1), (1, "scale", 0) }, samplers);

        ConversionResult result = ModelConverter.Convert(Manifest(), glb.Build());
        GltfDocument document = Reopen(result.Glb!);
        JsonNode animation = document.Json["animations"]![0]!;
        float[] Output(int channel) => document.ReadFloatAccessor(
            animation["samplers"]![animation["channels"]![channel]!["sampler"]!.GetValue<int>()]!["output"]!.GetValue<int>(),
            channel == 2 ? 4 : 3)!;

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.Equal(new float[] { 0, 0, -1, 0, 0, -2 }, Output(0).Select(v => v + 0f));
        Assert.Equal(new float[] { 0, 0, 1, 0, 0, 2 }, Output(1));
        Quaternion turned = new(Output(2)[0], Output(2)[1], Output(2)[2], Output(2)[3]);
        Assert.True(Quaternion.Dot(new Quaternion(0, 1, 0, 0), turned) is > 0.9999f or < -0.9999f);
        Assert.Equal(0, animation["channels"]![3]!["sampler"]!.GetValue<int>());
    }

    [Fact]
    public void AnimationWithoutFloatOutputIsRejected()
    {
        TestGlb glb = BlenderBus();
        int time = glb.Accessor(new float[] { 0 }, "SCALAR", 1);
        int moves = glb.Accessor(new float[] { 0, 0, 1 }, "VEC3", 1);
        glb.Json["accessors"]![moves]!["componentType"] = 5122;
        glb.Animation(new[] { (1, "translation", 0) }, new JsonArray(new JsonObject { ["input"] = time, ["output"] = moves }));

        Assert.Contains("float", SingleError(ModelConverter.Convert(Manifest(), glb.Build()), DiagnosticCodes.InvalidModel).Message);
    }

    [Fact]
    public void AnimationWithMissingSamplerIsRejected()
    {
        TestGlb glb = BlenderBus();
        glb.Animation((1, "translation", 3));

        Assert.Contains("amostrador", SingleError(ModelConverter.Convert(Manifest(), glb.Build()), DiagnosticCodes.InvalidModel).Message);
    }

    [Fact]
    public void AnimationWithoutChannelsIsIgnored()
    {
        TestGlb glb = BlenderBus();
        glb.Json["animations"] = new JsonArray(new JsonObject(), null);

        Assert.True(ModelConverter.Convert(Manifest(), glb.Build()).Succeeded);
    }

    [Fact]
    public void MissingNodeSuggestsTheClosestName()
    {
        TestGlb glb = BlenderBus();
        glb.Json["nodes"]![1]!["name"] = "Roda.DEE";

        PackageDiagnostic diagnostic = SingleError(ModelConverter.Convert(Manifest(), glb.Build()), DiagnosticCodes.NodeNotFound);
        Assert.Equal("Você quis dizer \"Roda.DEE\"?", diagnostic.Suggestion);
    }

    [Fact]
    public void MissingNodeFarFromEverythingHasNoSuggestion()
    {
        TestGlb glb = BlenderBus();
        glb.Json["nodes"]![5]!["name"] = "QualquerCoisaLonge";

        Assert.Null(SingleError(ModelConverter.Convert(Manifest(), glb.Build()), DiagnosticCodes.NodeNotFound).Suggestion);
    }

    [Fact]
    public void RepeatedNodeNameIsRejected()
    {
        TestGlb glb = BlenderBus();
        glb.Node("Roda.DE");

        SingleError(ModelConverter.Convert(Manifest(), glb.Build()), DiagnosticCodes.AmbiguousNode);
    }

    [Fact]
    public void ExistingGameMarkerOutsideTheManifestIsRejected()
    {
        TestGlb glb = BlenderBus();
        glb.Node("_wheel_fl_");

        Assert.Contains("_wheel_fl_", SingleError(ModelConverter.Convert(Manifest(), glb.Build()), DiagnosticCodes.AmbiguousNode).Message);
    }

    [Fact]
    public void NoSeatNodesIsOnlyAWarning()
    {
        TestGlb glb = BlenderBus();
        glb.Json["nodes"]![9]!["name"] = "Assento1";
        glb.Json["nodes"]![10]!["name"] = "Assento2";

        ConversionResult result = ModelConverter.Convert(Manifest(), glb.Build());

        Assert.True(result.Succeeded);
        Assert.Equal(DiagnosticSeverity.Warning, Assert.Single(result.Diagnostics).Severity);
        Assert.Equal(0, result.Layout!.SeatCount);
    }

    [Theory]
    [InlineData("KHR_draco_mesh_compression")]
    [InlineData("EXT_meshopt_compression")]
    public void CompressedModelIsRejected(string extension)
    {
        TestGlb glb = BlenderBus();
        glb.Json["extensionsRequired"] = new JsonArray(extension);

        Assert.Contains(extension, SingleError(ModelConverter.Convert(Manifest(), glb.Build()), DiagnosticCodes.InvalidModel).Message);
    }

    [Fact]
    public void OtherRequiredExtensionsAreAllowed()
    {
        TestGlb glb = BlenderBus();
        glb.Json["extensionsRequired"] = new JsonArray("KHR_materials_emissive_strength");

        Assert.True(ModelConverter.Convert(Manifest(), glb.Build()).Succeeded);
    }

    [Theory]
    [InlineData("[{\"byteLength\":4,\"uri\":\"dados.bin\"}]")]
    [InlineData("[{\"byteLength\":4},{\"byteLength\":4}]")]
    public void ExternalBuffersAreRejected(string buffers)
    {
        TestGlb glb = BlenderBus();
        byte[] built = glb.Build();
        GlbContainer container = GlbContainer.Read(built, "modelo.glb", new List<PackageDiagnostic>())!;
        container.Json["buffers"] = JsonNode.Parse(buffers);
        var binary = new byte[container.BinaryLength];
        container.ReadBinary(0, binary);
        byte[] rewritten = TestGlb.Pack(System.Text.Encoding.UTF8.GetBytes(container.Json.ToJsonString()), binary);

        Assert.Contains("buffer externo", SingleError(ModelConverter.Convert(Manifest(), rewritten), DiagnosticCodes.InvalidModel).Message);
    }

    [Fact]
    public void ModelWithoutBuffersArrayIsAccepted()
    {
        GlbContainer container = GlbContainer.Read(BlenderBus().Build(), "modelo.glb", new List<PackageDiagnostic>())!;
        container.Json.Remove("buffers");

        Assert.True(ModelConverter.Convert(Manifest(), container.Write()).Succeeded);
    }

    [Fact]
    public void NodeOutsideTheSceneIsReported()
    {
        TestGlb glb = BlenderBus();
        ((JsonArray)glb.Json["scenes"]![0]!["nodes"]!).Remove(((JsonArray)glb.Json["scenes"]![0]!["nodes"]!).First(n => n!.GetValue<int>() == 1));

        Assert.Equal("O nó \"Roda.DE\" existe, mas não está na cena exportada.",
            SingleError(ModelConverter.Convert(Manifest(), glb.Build()), DiagnosticCodes.NodeNotFound).Message);
    }

    [Theory]
    [InlineData("_steering_wheel_")]
    [InlineData("_sit_.009")]
    [InlineData("_ldoor_1x1_")]
    public void StrayGameMarkerOutsideTheManifestIsRejected(string marker)
    {
        TestGlb glb = BlenderBus();
        glb.Node(marker);

        Assert.Contains(marker, SingleError(ModelConverter.Convert(Manifest(steering: false), glb.Build()), DiagnosticCodes.AmbiguousNode).Message);
    }

    [Fact]
    public void SeatsAreNumberedInNaturalNameOrder()
    {
        var glb = new TestGlb();
        glb.Node("Carroceria", withMesh: true);
        foreach (string wheel in new[] { "Roda.DE", "Roda.DD", "Roda.TE", "Roda.TD" }) glb.Node(wheel);
        int ten = glb.Node("Banco.10", new[] { 0f, 0f, 10f });
        int two = glb.Node("Banco.2", new[] { 0f, 0f, 2f });

        GltfDocument document = Reopen(ModelConverter.Convert(Manifest(steering: false), glb.Build()).Glb!);

        Assert.Equal("_sit_.001", document.NodeName(two));
        Assert.Equal("_sit_.002", document.NodeName(ten));
    }

    [Fact]
    public void SteeringWheelTiltIsMeasuredInGameConvention()
    {
        TestGlb glb = BlenderBus();
        float half = -MathF.PI / 8;
        glb.Json["nodes"]![5]!["rotation"] = new JsonArray(MathF.Sin(half), 0f, 0f, MathF.Cos(half));

        Quaternion rotation = ModelConverter.Convert(Manifest(), glb.Build()).Layout!.SteeringWheelRotation!.Value;
        Vector3 up = Vector3.Transform(Vector3.UnitY, rotation);

        Assert.True(up.Z < -0.6f && up.Y > 0.6f, $"o topo do volante devia inclinar para o motorista (−Z), veio {up}");
    }

    [Fact]
    public void SteeringWheelWithZeroScaleIsOnlyAWarning()
    {
        TestGlb glb = BlenderBus();
        glb.Json["nodes"]![5]!["scale"] = new JsonArray(0f, 1f, 1f);

        ConversionResult result = ModelConverter.Convert(Manifest(), glb.Build());

        Assert.True(result.Succeeded);
        Assert.Null(result.Layout!.SteeringWheelRotation);
        Assert.Contains(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Warning && d.Message.Contains("inclinação do volante"));
    }

    [Fact]
    public void SteeringWheelUnderScaledParentGetsWorldScaleBakedAndDetached()
    {
        TestGlb glb = BlenderBus();
        int mesh = glb.Mesh(new[] { -0.2f, 0f, -0.2f }, new[] { 0.2f, 0.1f, 0.2f });
        int posAccessor = glb.Accessor(new float[] { -0.2f, 0f, -0.2f, 0.2f, 0.1f, 0.2f }, "VEC3", 2);
        var attrs = (JsonObject)glb.Json["meshes"]![mesh]!["primitives"]![0]!["attributes"]!;
        attrs["POSITION"] = posAccessor;

        JsonObject wheel = (JsonObject)glb.Json["nodes"]![5]!;
        wheel["mesh"] = mesh;
        wheel["translation"] = new JsonArray(0f, 1f, 0f);
        wheel["scale"] = new JsonArray(5.5f, 5.5f, 5.5f);
        int parent = glb.Node("Empty.009", new[] { 0.7f, 1.3f, 5.6f });
        glb.Json["nodes"]![parent]!["scale"] = new JsonArray(0.2f, 0.2f, 0.2f);
        glb.Json["nodes"]![parent]!["children"] = new JsonArray(5);
        JsonArray roots = (JsonArray)glb.Json["scenes"]![0]!["nodes"]!;
        for (int i = roots.Count - 1; i >= 0; i--)
            if (roots[i]!.GetValue<int>() == 5) roots.RemoveAt(i);

        ConversionResult result = ModelConverter.Convert(Manifest(), glb.Build());

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        GltfDocument document = Reopen(result.Glb!);
        int steering = document.FindNodes("_steering_wheel_").Single();
        Assert.Contains(steering, document.SceneRoots());
        Assert.Null(document.Json["nodes"]![steering]!["scale"]);
        Near(new Vector3(-0.7f, 1.5f, 5.6f), result.Layout!.SteeringWheel!.Value);
        (Vector3 min, Vector3 max) = document.MeshPositionBounds(document.MeshOf(steering)!.Value).Single();
        Near(new Vector3(-0.22f, 0f, -0.22f), min);
        Near(new Vector3(0.22f, 0.11f, 0.22f), max);
    }

    [Fact]
    public void InfiniteTransformIsRejected()
    {
        TestGlb glb = BlenderBus();
        glb.Json["nodes"]![0]!["translation"] = JsonNode.Parse("[1e39, 0, 0]");

        Assert.Contains("transformação", SingleError(ModelConverter.Convert(Manifest(), glb.Build()), DiagnosticCodes.InvalidModel).Message);
    }

    [Theory]
    [InlineData("buffers", "[1]")]
    [InlineData("animations", "[1, {\"channels\":[1], \"samplers\":[]}]")]
    [InlineData("meshes", "[1]")]
    [InlineData("accessors", "[0]")]
    [InlineData("bufferViews", "[0]")]
    public void NonObjectEntriesDoNotThrow(string property, string value)
    {
        TestGlb glb = BlenderBus();
        int time = glb.Accessor(new float[] { 0 }, "SCALAR", 1);
        int moves = glb.Accessor(new float[] { 0, 0, 1 }, "VEC3", 1);
        glb.Animation(new[] { (1, "translation", 0) }, new JsonArray(new JsonObject { ["input"] = time, ["output"] = moves }));
        byte[] built = glb.Build();
        GlbContainer container = GlbContainer.Read(built, "modelo.glb", new List<PackageDiagnostic>())!;
        container.Json[property] = JsonNode.Parse(value);
        var binary = new byte[container.BinaryLength];
        container.ReadBinary(0, binary);

        ConversionResult result = ModelConverter.Convert(Manifest(), TestGlb.Pack(System.Text.Encoding.UTF8.GetBytes(container.Json.ToJsonString()), binary));

        Assert.All(result.Diagnostics, d => Assert.Equal(DiagnosticCodes.InvalidModel, d.Code));
    }

    [Fact]
    public void SceneWithoutMeshIsRejected()
    {
        TestGlb glb = BlenderBus();
        ((JsonObject)glb.Json["nodes"]![0]!).Remove("mesh");

        Assert.Contains("malha", SingleError(ModelConverter.Convert(Manifest(), glb.Build()), DiagnosticCodes.InvalidModel).Message);
    }

    [Fact]
    public void InvalidGlbBytesAreRejected()
    {
        SingleError(ModelConverter.Convert(Manifest(), new byte[] { 1, 2, 3 }), DiagnosticCodes.InvalidModel);
    }

    [Fact]
    public void BrokenStructureIsRejected()
    {
        TestGlb glb = BlenderBus();
        glb.Json["nodes"]![0]!["children"] = new JsonArray(500);

        Assert.Contains("filhos", SingleError(ModelConverter.Convert(Manifest(), glb.Build()), DiagnosticCodes.InvalidModel).Message);
    }

    [Fact]
    public void DoorsOnBothSidesAreNumberedSeparately()
    {
        var doors = new[]
        {
            new DoorSection(VehicleSide.Left, new[] { "a" }, DoorUse.Both),
            new DoorSection(VehicleSide.Right, new[] { "b" }, DoorUse.Both),
            new DoorSection(VehicleSide.Left, new[] { "c" }, DoorUse.Both),
        };

        Assert.Equal(new[] { 1, 1, 2 }, ModelConverter.NumberDoors(doors).Select(d => d.Number));
        Assert.Equal("_ldoor_2x1_", GameNodeNames.DoorLeaf(VehicleSide.Left, 2, 1));
    }
}
