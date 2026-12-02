using System;
using System.Buffers.Binary;

namespace PBSLoaderCommonExtra.Core.Rendering;

/// <summary>Formato de pixel de um arquivo <c>.dds</c> aceito pelo Extra.</summary>
public enum DdsFormat
{
    /// <summary>BC1 / DXT1 (opaco ou recorte 1-bit, 4 bits/pixel — 8× menos VRAM que RGBA32).</summary>
    Dxt1,

    /// <summary>BC3 / DXT5 (com canal alfa suave, 8 bits/pixel — 4× menos VRAM que RGBA32).</summary>
    Dxt5,

    /// <summary>RGBA32 sem compressão.</summary>
    Rgba32,

    /// <summary>BGRA32 sem compressão.</summary>
    Bgra32,
}

/// <summary>Textura DDS já decodificada (cabeçalho conferido e invertida verticalmente para a convenção da Unity).</summary>
/// <param name="Width">Largura em pixels.</param>
/// <param name="Height">Altura em pixels.</param>
/// <param name="Format">Formato de pixel compatível com <c>UnityEngine.TextureFormat</c>.</param>
/// <param name="HasMipMaps">True quando <paramref name="Data"/> contém a cadeia completa de mipmaps esperada pela Unity.</param>
/// <param name="Data">Bytes prontos para <c>Texture2D.LoadRawTextureData</c>.</param>
public sealed record DdsImage(int Width, int Height, DdsFormat Format, bool HasMipMaps, byte[] Data);

/// <summary>
/// Lê arquivos <c>.dds</c> (DXT1/BC1, DXT5/BC3 e RGBA32/BGRA32, com cabeçalho clássico ou DX10) e inverte
/// verticalmente os blocos no lugar (sem descomprimir), deixando os bytes prontos para
/// <c>Texture2D.LoadRawTextureData</c> na Unity.
/// </summary>
public static class DdsReader
{
    const uint Magic = 0x20534444; // "DDS "
    const int ClassicHeaderBytes = 128; // 4 (magic) + 124 (DDS_HEADER)
    const int Dx10HeaderBytes = 20;
    const uint FourCcDxt1 = 0x31545844; // "DXT1"
    const uint FourCcDxt5 = 0x35545844; // "DXT5"
    const uint FourCcDx10 = 0x30315844; // "DX10"
    const uint DdpfFourCc = 0x4;
    const uint DdpfRgb = 0x40;
    const int MaxDimension = 8192;

    /// <summary>
    /// Lê um arquivo <c>.dds</c> de <paramref name="bytes"/>. Devolve null e preenche <paramref name="error"/> se o
    /// arquivo for inválido ou usar um formato não suportado.
    /// </summary>
    public static DdsImage? Read(ReadOnlySpan<byte> bytes, out string? error)
    {
        error = null;
        if (bytes.Length < ClassicHeaderBytes || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != Magic)
        {
            error = "cabeçalho DDS inválido.";
            return null;
        }

        uint headerSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4, 4));
        if (headerSize != 124)
        {
            error = "tamanho de cabeçalho DDS inesperado.";
            return null;
        }

        int height = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(12, 4));
        int width = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(16, 4));
        int mipCount = Math.Max(1, (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(28, 4)));
        if (width <= 0 || height <= 0 || width > MaxDimension || height > MaxDimension)
        {
            error = $"dimensões inválidas ({width}x{height}).";
            return null;
        }

        uint pfFlags = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(80, 4));
        uint fourCc = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(84, 4));
        int dataOffset = ClassicHeaderBytes;
        DdsFormat format;

        if ((pfFlags & DdpfFourCc) != 0)
        {
            if (fourCc == FourCcDxt1) format = DdsFormat.Dxt1;
            else if (fourCc == FourCcDxt5) format = DdsFormat.Dxt5;
            else if (fourCc == FourCcDx10)
            {
                if (bytes.Length < ClassicHeaderBytes + Dx10HeaderBytes)
                {
                    error = "cabeçalho DX10 incompleto.";
                    return null;
                }
                uint dxgiFormat = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(ClassicHeaderBytes, 4));
                dataOffset += Dx10HeaderBytes;
                if (!TryMapDxgi(dxgiFormat, out format))
                {
                    error = $"formato DXGI {dxgiFormat} não suportado; exporte o .dds como DXT1 (BC1) ou DXT5 (BC3).";
                    return null;
                }
            }
            else
            {
                error = "formato DDS não suportado; exporte como DXT1 (BC1) para pintura opaca ou DXT5 (BC3) com transparência.";
                return null;
            }
        }
        else if ((pfFlags & DdpfRgb) != 0)
        {
            uint bitCount = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(88, 4));
            uint rMask = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(92, 4));
            uint gMask = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(96, 4));
            uint bMask = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(100, 4));
            if (bitCount != 32)
            {
                error = $"DDS RGB de {bitCount} bits não suportado; use DXT1 (BC1), DXT5 (BC3) ou 32 bits RGBA.";
                return null;
            }
            if (rMask == 0x000000FF && gMask == 0x0000FF00 && bMask == 0x00FF0000) format = DdsFormat.Rgba32;
            else if (bMask == 0x000000FF && gMask == 0x0000FF00 && rMask == 0x00FF0000) format = DdsFormat.Bgra32;
            else
            {
                error = "máscara de canais do DDS RGB não suportada.";
                return null;
            }
        }
        else
        {
            error = "formato de pixel DDS não suportado; exporte como DXT1 (BC1) ou DXT5 (BC3).";
            return null;
        }

        if (format is DdsFormat.Dxt1 or DdsFormat.Dxt5 && ((width & 3) != 0 || (height & 3) != 0))
        {
            error = $"textura DXT precisa ter largura e altura múltiplas de 4 (recebeu {width}x{height}).";
            return null;
        }

        int fullMipChain = FullMipCount(width, height);
        bool useMips = mipCount >= fullMipChain;
        int levelsToRead = useMips ? fullMipChain : 1;

        int totalBytes = ComputeByteSize(width, height, format, levelsToRead);
        if (bytes.Length < dataOffset + totalBytes)
        {
            if (useMips)
            {
                // Se o arquivo declarou mipmaps mas só tem o nível 0 completo, cai com segurança para sem mipmaps.
                levelsToRead = 1;
                useMips = false;
                totalBytes = ComputeByteSize(width, height, format, 1);
            }

            if (bytes.Length < dataOffset + totalBytes)
            {
                error = "arquivo DDS truncado (menos bytes do que o cabeçalho declara).";
                return null;
            }
        }

        byte[] output = new byte[totalBytes];
        int srcPos = dataOffset;
        int dstPos = 0;
        int w = width, h = height;
        for (int level = 0; level < levelsToRead; level++)
        {
            int levelBytes = LevelByteSize(w, h, format);
            FlipLevelVertically(bytes.Slice(srcPos, levelBytes), output.AsSpan(dstPos, levelBytes), w, h, format);
            srcPos += levelBytes;
            dstPos += levelBytes;
            w = Math.Max(1, w >> 1);
            h = Math.Max(1, h >> 1);
        }

        return new DdsImage(width, height, format, useMips, output);
    }

    static bool TryMapDxgi(uint dxgi, out DdsFormat format)
    {
        switch (dxgi)
        {
            case 71: // BC1_UNORM
            case 72: // BC1_UNORM_SRGB
                format = DdsFormat.Dxt1;
                return true;
            case 77: // BC3_UNORM
            case 78: // BC3_UNORM_SRGB
                format = DdsFormat.Dxt5;
                return true;
            case 28: // R8G8B8A8_UNORM
            case 29: // R8G8B8A8_UNORM_SRGB
                format = DdsFormat.Rgba32;
                return true;
            case 87: // B8G8R8A8_UNORM
            case 91: // B8G8R8A8_UNORM_SRGB
                format = DdsFormat.Bgra32;
                return true;
            default:
                format = default;
                return false;
        }
    }

    static int FullMipCount(int width, int height)
    {
        int max = Math.Max(width, height);
        int count = 1;
        while (max > 1) { max >>= 1; count++; }
        return count;
    }

    static int ComputeByteSize(int width, int height, DdsFormat format, int levels)
    {
        int total = 0;
        int w = width, h = height;
        for (int i = 0; i < levels; i++)
        {
            total += LevelByteSize(w, h, format);
            w = Math.Max(1, w >> 1);
            h = Math.Max(1, h >> 1);
        }
        return total;
    }

    static int LevelByteSize(int width, int height, DdsFormat format) => format switch
    {
        DdsFormat.Dxt1 => Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * 8,
        DdsFormat.Dxt5 => Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * 16,
        _ => width * height * 4,
    };

    static void FlipLevelVertically(ReadOnlySpan<byte> src, Span<byte> dst, int width, int height, DdsFormat format)
    {
        if (format is DdsFormat.Rgba32 or DdsFormat.Bgra32)
        {
            int stride = width * 4;
            for (int y = 0; y < height; y++)
                src.Slice(y * stride, stride).CopyTo(dst.Slice((height - 1 - y) * stride, stride));
            return;
        }

        int blockSize = format == DdsFormat.Dxt1 ? 8 : 16;
        int blocksX = Math.Max(1, (width + 3) / 4);
        int blocksY = Math.Max(1, (height + 3) / 4);
        int rowBytes = blocksX * blockSize;

        for (int by = 0; by < blocksY; by++)
        {
            ReadOnlySpan<byte> srcRow = src.Slice(by * rowBytes, rowBytes);
            Span<byte> dstRow = dst.Slice((blocksY - 1 - by) * rowBytes, rowBytes);
            for (int bx = 0; bx < blocksX; bx++)
            {
                ReadOnlySpan<byte> sb = srcRow.Slice(bx * blockSize, blockSize);
                Span<byte> db = dstRow.Slice(bx * blockSize, blockSize);
                if (format == DdsFormat.Dxt1) FlipDxt1Block(sb, db, height);
                else FlipDxt5Block(sb, db, height);
            }
        }
    }

    static void FlipDxt1Block(ReadOnlySpan<byte> src, Span<byte> dst, int mipHeight)
    {
        // Bytes 0..3: duas cores RGB565 (c0, c1). Bytes 4..7: 4 linhas de 4 índices de 2 bits.
        src.Slice(0, 4).CopyTo(dst.Slice(0, 4));
        if (mipHeight == 1)
        {
            src.Slice(4, 4).CopyTo(dst.Slice(4, 4));
        }
        else if (mipHeight == 2)
        {
            dst[4] = src[5];
            dst[5] = src[4];
            dst[6] = src[6];
            dst[7] = src[7];
        }
        else
        {
            dst[4] = src[7];
            dst[5] = src[6];
            dst[6] = src[5];
            dst[7] = src[4];
        }
    }

    static void FlipDxt5Block(ReadOnlySpan<byte> src, Span<byte> dst, int mipHeight)
    {
        // Bytes 0..1: alpha0, alpha1. Bytes 2..7: 48 bits = 4 linhas de 12 bits (4 índices de 3 bits cada).
        dst[0] = src[0];
        dst[1] = src[1];
        if (mipHeight == 1)
        {
            src.Slice(2, 6).CopyTo(dst.Slice(2, 6));
        }
        else
        {
            ulong bits = src[2]
                | ((ulong)src[3] << 8)
                | ((ulong)src[4] << 16)
                | ((ulong)src[5] << 24)
                | ((ulong)src[6] << 32)
                | ((ulong)src[7] << 40);
            ulong r0 = bits & 0xFFFUL;
            ulong r1 = (bits >> 12) & 0xFFFUL;
            ulong r2 = (bits >> 24) & 0xFFFUL;
            ulong r3 = (bits >> 36) & 0xFFFUL;
            ulong flipped = mipHeight == 2
                ? r1 | (r0 << 12) | (r2 << 24) | (r3 << 36)
                : r3 | (r2 << 12) | (r1 << 24) | (r0 << 36);
            dst[2] = (byte)flipped;
            dst[3] = (byte)(flipped >> 8);
            dst[4] = (byte)(flipped >> 16);
            dst[5] = (byte)(flipped >> 24);
            dst[6] = (byte)(flipped >> 32);
            dst[7] = (byte)(flipped >> 40);
        }

        // Bytes 8..15: bloco de cor idêntico ao DXT1.
        FlipDxt1Block(src.Slice(8, 8), dst.Slice(8, 8), mipHeight);
    }
}
