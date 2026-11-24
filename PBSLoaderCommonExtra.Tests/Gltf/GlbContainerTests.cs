using System.Collections.Generic;
using System.Text;
using System.Text.Json.Nodes;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Gltf;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Gltf;

public class GlbContainerTests
{
    static readonly byte[] SmallJson = Encoding.UTF8.GetBytes("{\"asset\":{\"version\":\"2.0\"}}");

    static PackageDiagnostic Rejected(byte[] data)
    {
        var diagnostics = new List<PackageDiagnostic>();
        Assert.Null(GlbContainer.Read(data, "modelo.glb", diagnostics));
        PackageDiagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticCodes.InvalidModel, diagnostic.Code);
        return diagnostic;
    }

    [Fact]
    public void ReadThenWriteKeepsJsonAndBinary()
    {
        var glb = new TestGlb();
        glb.Node("Raiz", withMesh: true);
        var diagnostics = new List<PackageDiagnostic>();

        GlbContainer first = GlbContainer.Read(glb.Build(), "modelo.glb", diagnostics)!;
        GlbContainer second = GlbContainer.Read(first.Write(), "modelo.glb", diagnostics)!;

        Assert.Empty(diagnostics);
        Assert.Equal(first.Json.ToJsonString(), second.Json.ToJsonString());
        Assert.Equal(first.Write(), second.Write());
    }

    [Fact]
    public void GlbWithoutBinaryChunkIsAccepted()
    {
        var diagnostics = new List<PackageDiagnostic>();
        GlbContainer glb = GlbContainer.Read(TestGlb.Pack(SmallJson, null), "modelo.glb", diagnostics)!;

        Assert.Equal(0, glb.BinaryLength);
        byte[] written = glb.Write();
        Assert.Equal(written.Length, System.BitConverter.ToInt32(written, 8));
        Assert.NotNull(GlbContainer.Read(written, "modelo.glb", diagnostics));
    }

    [Fact]
    public void AppendBinaryAlignsToFourBytes()
    {
        var diagnostics = new List<PackageDiagnostic>();
        GlbContainer glb = GlbContainer.Read(TestGlb.Pack(SmallJson, new byte[] { 1, 2, 3, 4, 5, 6 }), "modelo.glb", diagnostics)!;

        int offset = glb.AppendBinary(new byte[] { 9 });

        Assert.Equal(8, offset);
        Assert.Equal(9, glb.BinaryLength);
        var read = new byte[1];
        glb.ReadBinary(8, read);
        Assert.Equal(9, read[0]);
        var padding = new byte[2];
        glb.ReadBinary(6, padding);
        Assert.Equal(new byte[] { 0, 0 }, padding);
        Assert.Equal(0, glb.Write().Length % 4);
    }

    [Fact]
    public void WriteUpdatesBufferLength()
    {
        var diagnostics = new List<PackageDiagnostic>();
        byte[] json = Encoding.UTF8.GetBytes("{\"buffers\":[{\"byteLength\":4}]}");
        GlbContainer glb = GlbContainer.Read(TestGlb.Pack(json, new byte[] { 1, 2, 3, 4 }), "modelo.glb", diagnostics)!;

        glb.AppendBinary(new byte[] { 1, 2, 3, 4 });
        GlbContainer reread = GlbContainer.Read(glb.Write(), "modelo.glb", diagnostics)!;

        Assert.Equal(8, reread.Json["buffers"]![0]!["byteLength"]!.GetValue<int>());
    }

    [Fact]
    public void ShortFileIsRejected() => Assert.Contains("curto", Rejected(new byte[10]).Message);

    [Fact]
    public void WrongMagicIsRejected()
    {
        byte[] data = TestGlb.Pack(SmallJson, null);
        data[0] = (byte)'x';
        Assert.Contains("glTF", Rejected(data).Message);
    }

    [Fact]
    public void GltfVersionOneIsRejected() => Assert.Contains("2.0", Rejected(TestGlb.Pack(SmallJson, null, version: 1)).Message);

    [Fact]
    public void LengthMismatchIsRejected() => Assert.Contains("cabeçalho", Rejected(TestGlb.Pack(SmallJson, null, declaredLength: 9999)).Message);

    [Fact]
    public void FirstChunkMustBeJson() => Assert.Contains("JSON", Rejected(TestGlb.Pack(SmallJson, null, jsonType: 1)).Message);

    [Fact]
    public void ChunkLongerThanFileIsRejected()
    {
        byte[] data = TestGlb.Pack(SmallJson, null);
        System.BitConverter.GetBytes(int.MaxValue).CopyTo(data, 12);
        Assert.Contains("JSON", Rejected(data).Message);
    }

    [Fact]
    public void UnknownChunkTypeIsSkipped()
    {
        var diagnostics = new List<PackageDiagnostic>();
        GlbContainer glb = GlbContainer.Read(TestGlb.Pack(SmallJson, new byte[4], binType: 7), "modelo.glb", diagnostics)!;

        Assert.Empty(diagnostics);
        Assert.Equal(0, glb.BinaryLength);
    }

    [Fact]
    public void BinaryAfterAnUnknownChunkIsFound()
    {
        byte[] withVendorChunk = TestGlb.Pack(SmallJson, new byte[] { 1, 1, 1, 1 }, binType: 7);
        byte[] bin = { 8, 0, 0, 0, 0x42, 0x49, 0x4E, 0, 5, 6, 7, 8, 1, 2, 3, 4 };
        byte[] data = new byte[withVendorChunk.Length + bin.Length];
        withVendorChunk.CopyTo(data, 0);
        bin.CopyTo(data, withVendorChunk.Length);
        System.BitConverter.GetBytes((uint)data.Length).CopyTo(data, 8);

        GlbContainer glb = GlbContainer.Read(data, "modelo.glb", new List<PackageDiagnostic>())!;
        var first = new byte[1];
        glb.ReadBinary(0, first);

        Assert.Equal(8, glb.BinaryLength);
        Assert.Equal(5, first[0]);
    }

    [Fact]
    public void ReadingOutsideTheBufferThrows()
    {
        GlbContainer glb = GlbContainer.Read(TestGlb.Pack(SmallJson, new byte[4]), "modelo.glb", new List<PackageDiagnostic>())!;

        Assert.Throws<System.ArgumentOutOfRangeException>(() => glb.ReadBinary(2, new byte[4]));
        Assert.Throws<System.ArgumentOutOfRangeException>(() => glb.ReadBinary(-1, new byte[1]));
    }

    [Theory]
    [InlineData("{\"nodes\":[],\"nodes\":[]}")]
    [InlineData("{\"nodes\":[{\"name\":\"a\",\"name\":\"b\"}]}")]
    public void DuplicateJsonKeyIsRejectedUpFront(string json)
    {
        Assert.Contains("chave repetida", Rejected(TestGlb.Pack(Encoding.UTF8.GetBytes(json), null)).Message);
    }

    [Fact]
    public void TruncatedSecondChunkHeaderIsRejected()
    {
        byte[] good = TestGlb.Pack(SmallJson, null);
        byte[] data = new byte[good.Length + 4];
        good.CopyTo(data, 0);
        System.BitConverter.GetBytes((uint)data.Length).CopyTo(data, 8);
        Assert.Contains("depois do JSON", Rejected(data).Message);
    }

    [Fact]
    public void JsonThatIsNotAnObjectIsRejected() => Assert.Contains("objeto", Rejected(TestGlb.Pack(Encoding.UTF8.GetBytes("[1,2]"), null)).Message);

    [Fact]
    public void CorruptJsonIsRejected() => Assert.Contains("corrompido", Rejected(TestGlb.Pack(Encoding.UTF8.GetBytes("{\"a\":"), null)).Message);

    [Fact]
    public void JsonDeeperThanTheParserLimitIsRejected()
    {
        string deep = new string('[', 200) + new string(']', 200);
        Assert.Contains("corrompido", Rejected(TestGlb.Pack(Encoding.UTF8.GetBytes("{\"a\":" + deep + "}"), null)).Message);
    }

    [Fact]
    public void WriteWithoutBuffersArrayStillWorks()
    {
        var diagnostics = new List<PackageDiagnostic>();
        GlbContainer glb = GlbContainer.Read(TestGlb.Pack(SmallJson, new byte[] { 1, 2, 3, 4 }), "modelo.glb", diagnostics)!;

        Assert.NotNull(GlbContainer.Read(glb.Write(), "modelo.glb", diagnostics));
        Assert.Null(glb.Json["buffers"] as JsonArray);
    }
}
