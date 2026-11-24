using System.Collections.Generic;
using System.Numerics;
using System.Text.Json.Nodes;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Gltf;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Gltf;

public class GltfDocumentTests
{
    static GlbContainer Container(TestGlb glb) => GlbContainer.Read(glb.Build(), "modelo.glb", new List<PackageDiagnostic>())!;

    static string? OpenError(TestGlb glb)
    {
        GltfDocument? document = GltfDocument.Open(Container(glb), out string? error);
        Assert.Equal(error is null, document is not null);
        return error;
    }

    [Fact]
    public void ValidDocumentOpens()
    {
        var glb = new TestGlb();
        int root = glb.Node("Raiz", withMesh: true);
        glb.Node("Filho", new[] { 1f, 2f, 3f }, parent: root);

        Assert.Null(OpenError(glb));
    }

    [Fact]
    public void NodeThatIsNotAnObjectIsRejected()
    {
        var glb = new TestGlb();
        ((JsonArray)glb.Json["nodes"]!).Add(5);
        Assert.Contains("não é um objeto", OpenError(glb));
    }

    [Theory]
    [InlineData("[99]")]
    [InlineData("[\"a\"]")]
    [InlineData("3")]
    public void InvalidChildrenAreRejected(string children)
    {
        var glb = new TestGlb();
        int root = glb.Node("Raiz");
        glb.Json["nodes"]![root]!["children"] = JsonNode.Parse(children);
        Assert.Contains("filhos inválidos", OpenError(glb));
    }

    [Theory]
    [InlineData("7")]
    [InlineData("\"x\"")]
    public void MeshThatDoesNotExistIsRejected(string mesh)
    {
        var glb = new TestGlb();
        int root = glb.Node("Raiz");
        glb.Json["nodes"]![root]!["mesh"] = JsonNode.Parse(mesh);
        Assert.Contains("malha", OpenError(glb));
    }

    [Theory]
    [InlineData("translation", "[1,2]")]
    [InlineData("rotation", "[0,0,0]")]
    [InlineData("scale", "[1,\"a\",1]")]
    [InlineData("matrix", "[1,0,0,0]")]
    public void InvalidTransformIsRejected(string property, string value)
    {
        var glb = new TestGlb();
        int root = glb.Node("Raiz");
        glb.Json["nodes"]![root]![property] = JsonNode.Parse(value);
        Assert.Contains("transformação", OpenError(glb));
    }

    [Theory]
    [InlineData("scene", "5")]
    [InlineData("scene", "\"a\"")]
    [InlineData("scenes", "[]")]
    public void MissingSceneIsRejected(string property, string value)
    {
        var glb = new TestGlb();
        glb.Node("Raiz");
        glb.Json[property] = JsonNode.Parse(value);
        Assert.Contains("cena", OpenError(glb));
    }

    [Fact]
    public void NodesThatAreNotAListAreRejected()
    {
        var glb = new TestGlb();
        glb.Json["nodes"] = new JsonObject();
        Assert.Contains("\"nodes\"", OpenError(glb));
    }

    [Fact]
    public void RepeatedSceneRootIsRejected()
    {
        var glb = new TestGlb();
        glb.Node("Raiz");
        glb.Json["scenes"]![0]!["nodes"] = new JsonArray(0, 0);
        Assert.Contains("duas vezes", OpenError(glb));
    }

    [Fact]
    public void SceneRootOutOfRangeIsRejected()
    {
        var glb = new TestGlb();
        glb.Node("Raiz");
        glb.Json["scenes"]![0]!["nodes"] = new JsonArray(42);
        Assert.Contains("não existem", OpenError(glb));
    }

    [Fact]
    public void DocumentWithoutNodesOpensEmpty()
    {
        var glb = new TestGlb();
        glb.Json.Remove("nodes");
        GltfDocument document = GltfDocument.Open(Container(glb), out _)!;

        Assert.Equal(0, document.NodeCount);
        Assert.Empty(document.SceneRoots());
    }

    [Fact]
    public void WorldMatricesComposeParentAndChildAndSurviveCycles()
    {
        var glb = new TestGlb();
        int root = glb.Node("Raiz", new[] { 10f, 0f, 0f });
        int child = glb.Node("Filho", new[] { 0f, 1f, 0f }, parent: root);
        glb.Json["nodes"]![child]!["children"] = new JsonArray(root);
        GltfDocument document = GltfDocument.Open(Container(glb), out _)!;

        IReadOnlyDictionary<int, Matrix4x4> world = document.WorldMatrices();

        Assert.Equal(new Vector3(10, 1, 0), world[child].Translation);
        Assert.Equal(2, world.Count);
    }

    [Fact]
    public void MatrixNodeIsReadColumnMajor()
    {
        var glb = new TestGlb();
        int root = glb.Node("Raiz");
        glb.Json["nodes"]![root]!["matrix"] = new JsonArray(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 4, 5, 6, 1);
        GltfDocument document = GltfDocument.Open(Container(glb), out _)!;

        Assert.Equal(new Vector3(4, 5, 6), document.LocalMatrix(root).Translation);
    }

    [Fact]
    public void ReadFloatAccessorRejectsWhatItCannotRead()
    {
        var glb = new TestGlb();
        glb.Node("Raiz");
        int ok = glb.Accessor(new float[] { 1, 2, 3 }, "VEC3", 1);
        int sparse = glb.Accessor(new float[] { 1, 2, 3 }, "VEC3", 1);
        int ints = glb.Accessor(new float[] { 1, 2, 3 }, "VEC3", 1);
        int overflow = glb.Accessor(new float[] { 1, 2, 3 }, "VEC3", 1);
        int noView = glb.Accessor(new float[] { 1, 2, 3 }, "VEC3", 1);
        int otherBuffer = glb.Accessor(new float[] { 1, 2, 3 }, "VEC3", 1);
        JsonArray accessors = (JsonArray)glb.Json["accessors"]!;
        accessors[sparse]!["sparse"] = new JsonObject();
        accessors[ints]!["componentType"] = 5123;
        accessors[overflow]!["count"] = 50;
        accessors[noView]!["bufferView"] = 99;
        glb.Json["bufferViews"]![accessors[otherBuffer]!["bufferView"]!.GetValue<int>()]!["buffer"] = 1;
        GltfDocument document = GltfDocument.Open(Container(glb), out _)!;

        Assert.Equal(new float[] { 1, 2, 3 }, document.ReadFloatAccessor(ok, 3));
        Assert.Null(document.ReadFloatAccessor(sparse, 3));
        Assert.Null(document.ReadFloatAccessor(ints, 3));
        Assert.Null(document.ReadFloatAccessor(overflow, 3));
        Assert.Null(document.ReadFloatAccessor(noView, 3));
        Assert.Null(document.ReadFloatAccessor(otherBuffer, 3));
        Assert.Null(document.ReadFloatAccessor(999, 3));
        Assert.Null(document.ReadFloatAccessor(null, 3));
    }

    [Fact]
    public void AppendedAccessorCanBeReadBack()
    {
        var glb = new TestGlb();
        glb.Node("Raiz");
        glb.Json.Remove("accessors");
        glb.Json.Remove("bufferViews");
        GltfDocument document = GltfDocument.Open(Container(glb), out _)!;

        int accessor = document.AppendFloatAccessor(new float[] { 7, 8, 9, 1 }, "VEC4", 1);

        Assert.Equal(new float[] { 7, 8, 9, 1 }, document.ReadFloatAccessor(accessor, 4));
    }

    [Fact]
    public void MeshBoundsSkipPrimitivesWithoutMinMax()
    {
        var glb = new TestGlb();
        int root = glb.Node("Raiz", withMesh: true);
        int mesh = glb.Json["nodes"]![root]!["mesh"]!.GetValue<int>();
        ((JsonArray)glb.Json["meshes"]![mesh]!["primitives"]!).Add(new JsonObject { ["attributes"] = new JsonObject() });
        GltfDocument document = GltfDocument.Open(Container(glb), out _)!;

        Assert.Single(document.MeshPositionBounds(mesh));
    }
}
