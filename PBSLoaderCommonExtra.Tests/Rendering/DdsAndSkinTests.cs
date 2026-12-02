using System;
using System.Buffers.Binary;
using System.IO;
using PBSLoaderCommonExtra.Core.Rendering;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Rendering;

public sealed class DdsAndSkinTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "extra-dds-" + Guid.NewGuid().ToString("N"));

    public DdsAndSkinTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    static byte[] BuildDds(int width, int height, uint pfFlags, uint fourCc, int mipCount, byte[] payload, uint? dxgiFormat = null)
    {
        int headerLen = dxgiFormat is null ? 128 : 148;
        byte[] data = new byte[headerLen + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0, 4), 0x20534444); // "DDS "
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4, 4), 124);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12, 4), (uint)height);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(16, 4), (uint)width);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(28, 4), (uint)mipCount);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(76, 4), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(80, 4), pfFlags);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(84, 4), fourCc);
        if (dxgiFormat is { } dxgi)
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(128, 4), dxgi);
        payload.CopyTo(data, headerLen);
        return data;
    }

    [Fact]
    public void ReadsAndFlipsDxt1WithFullMipChain()
    {
        // 8x8 DXT1: mip0 = 4 blocks (32B), mip1 (4x4) = 1 block (8B), mip2 (2x2) = 1 block (8B), mip3 (1x1) = 1 block (8B)
        byte[] payload = new byte[32 + 8 + 8 + 8];
        // Mip 0: top row blocks (0, 1) and bottom row blocks (2, 3)
        byte[] topLeft = { 1, 2, 3, 4, 0x10, 0x20, 0x30, 0x40 };
        byte[] bottomLeft = { 5, 6, 7, 8, 0xAA, 0xBB, 0xCC, 0xDD };
        topLeft.CopyTo(payload, 0);
        bottomLeft.CopyTo(payload, 16);
        // Mip 2 (2x2) at offset 40: swap rows 0 and 1
        new byte[] { 9, 9, 9, 9, 0x11, 0x22, 0x33, 0x44 }.CopyTo(payload, 40);

        byte[] dds = BuildDds(8, 8, 0x4, 0x31545844, 4, payload);
        DdsImage? img = DdsReader.Read(dds, out string? error);

        Assert.Null(error);
        Assert.NotNull(img);
        Assert.Equal(DdsFormat.Dxt1, img!.Format);
        Assert.True(img.HasMipMaps);
        Assert.Equal(56, img.Data.Length);
        // Bottom-left block moved to row 0, with intra-block rows reversed (DD, CC, BB, AA)
        Assert.Equal(new byte[] { 5, 6, 7, 8, 0xDD, 0xCC, 0xBB, 0xAA }, img.Data[0..8]);
        // Top-left block moved to row 1, with intra-block rows reversed (40, 30, 20, 10)
        Assert.Equal(new byte[] { 1, 2, 3, 4, 0x40, 0x30, 0x20, 0x10 }, img.Data[16..24]);
        // 2x2 mip swapped only first two rows
        Assert.Equal(new byte[] { 9, 9, 9, 9, 0x22, 0x11, 0x33, 0x44 }, img.Data[40..48]);
    }

    [Fact]
    public void ReadsAndFlipsDxt5AlphaAndColorRows()
    {
        // 4x4 DXT5 (1 block = 16 bytes)
        byte[] payload = new byte[16];
        payload[0] = 0xFF; // alpha0
        payload[1] = 0x00; // alpha1
        // 4 alpha rows of 12 bits: r0=0x111, r1=0x222, r2=0x333, r3=0x444
        ulong packed = 0x111UL | (0x222UL << 12) | (0x333UL << 24) | (0x444UL << 36);
        for (int i = 0; i < 6; i++) payload[2 + i] = (byte)(packed >> (8 * i));
        new byte[] { 1, 2, 3, 4, 0x01, 0x02, 0x03, 0x04 }.CopyTo(payload, 8);

        byte[] dds = BuildDds(4, 4, 0x4, 0x35545844, 1, payload);
        DdsImage? img = DdsReader.Read(dds, out string? error);

        Assert.Null(error);
        Assert.NotNull(img);
        Assert.Equal(DdsFormat.Dxt5, img!.Format);
        Assert.False(img.HasMipMaps);
        ulong outBits = 0;
        for (int i = 0; i < 6; i++) outBits |= (ulong)img.Data[2 + i] << (8 * i);
        Assert.Equal(0x444UL, outBits & 0xFFFUL);
        Assert.Equal(0x333UL, (outBits >> 12) & 0xFFFUL);
        Assert.Equal(0x222UL, (outBits >> 24) & 0xFFFUL);
        Assert.Equal(0x111UL, (outBits >> 36) & 0xFFFUL);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 0x04, 0x03, 0x02, 0x01 }, img.Data[8..16]);
    }

    [Fact]
    public void ReadsDx10HeaderAndRejectsUnsupportedFormat()
    {
        byte[] bc1Srgb = BuildDds(4, 4, 0x4, 0x30315844, 1, new byte[8], dxgiFormat: 72);
        DdsImage? img = DdsReader.Read(bc1Srgb, out string? err);
        Assert.Null(err);
        Assert.Equal(DdsFormat.Dxt1, img!.Format);

        byte[] bc7 = BuildDds(4, 4, 0x4, 0x30315844, 1, new byte[16], dxgiFormat: 98);
        Assert.Null(DdsReader.Read(bc7, out string? bc7Err));
        Assert.Contains("DXT1", bc7Err);
    }

    [Fact]
    public void SkinFilePrefersCompanionDdsOverPngAndAcceptsDirectDds()
    {
        File.WriteAllBytes(Path.Combine(_dir, "sptrans.png"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(_dir, "sptrans.dds"), new byte[] { 2 });
        File.WriteAllBytes(Path.Combine(_dir, "bancos.png"), new byte[] { 3 });
        File.WriteAllBytes(Path.Combine(_dir, "vidros.dds"), new byte[] { 4 });

        string txt = Path.Combine(_dir, "SPTrans.txt");
        File.WriteAllText(txt, "[skin]\nskin001=sptrans.png\n[materiais]\nBancos=bancos.png\nVidros=vidros.dds\n");

        SkinFile? skin = SkinFile.Read(txt, _dir);
        Assert.NotNull(skin);
        Assert.Equal(Path.Combine(_dir, "sptrans.dds"), skin!.PaintTexture);
        Assert.Equal(Path.Combine(_dir, "bancos.png"), skin.MaterialTextures["Bancos"]);
        Assert.Equal(Path.Combine(_dir, "vidros.dds"), skin.MaterialTextures["Vidros"]);
    }
}
