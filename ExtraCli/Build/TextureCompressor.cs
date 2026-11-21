using System;
using System.Collections.Generic;
using System.IO;
using BCnEncoder.Encoder;
using BCnEncoder.Shared;
using StbImageSharp;

namespace Extra.Cli.Build
{
    internal sealed class CompressedTexture
    {
        internal int Width, Height, Mips;
        internal string Format;  // BC7 ou BC5
        internal bool Srgb;
        internal byte[] Dds;
        internal int SourceWidth, SourceHeight;
    }

    /// <summary>
    /// PNG/JPG → DDS (BC7 para cor e dados, BC5 para normal) com a cadeia de mips inteira. O jogo lê o DDS direto para
    /// a GPU (LoadRawTextureData), sem decodificar nada. Os mips são feitos aqui e não no encoder: a cor precisa da
    /// média em espaço linear e o normal precisa ser renormalizado, o que o encoder não faz.
    /// </summary>
    internal static class TextureCompressor
    {
        internal static CompressedTexture Compress(byte[] encodedImage, ImageRole role, int maxSize, bool normalDirectX)
        {
            var img = Decode(encodedImage);
            return CompressRgba(img.Data, img.Width, img.Height, role, maxSize, normalDirectX);
        }

        internal static ImageResult Decode(byte[] encodedImage) => ImageResult.FromMemory(encodedImage, ColorComponents.RedGreenBlueAlpha);

        internal static CompressedTexture CompressRgba(byte[] rgbaPixels, int width, int height, ImageRole role, int maxSize, bool normalDirectX)
        {
            var t = new CompressedTexture { SourceWidth = width, SourceHeight = height };
            var level = ToFloats(rgbaPixels, width, height, role);
            int w = width, h = height;
            if (role == ImageRole.Normal && normalDirectX)
                for (int i = 1; i < level.Length; i += 4) level[i] = -level[i];

            while (Math.Max(w, h) > maxSize) (level, w, h) = Half(level, w, h, role);
            // BC exige lado múltiplo de 4 no mip 0 (DX11).
            int w4 = (w + 3) & ~3, h4 = (h + 3) & ~3;
            if (w4 != w || h4 != h) { level = Resize(level, w, h, w4, h4); w = w4; h = h4; }

            var encoder = new BcEncoder();
            encoder.OutputOptions.GenerateMipMaps = false;
            encoder.OutputOptions.Quality = CompressionQuality.Balanced;
            encoder.OutputOptions.Format = role == ImageRole.Normal ? CompressionFormat.Bc5 : CompressionFormat.Bc7;

            var mips = new List<byte[]>();
            t.Width = w; t.Height = h;
            while (true)
            {
                var rgba = ToBytes(level, w, h, role);
                mips.Add(encoder.EncodeToRawBytes(rgba, w, h, PixelFormat.Rgba32, 0, out _, out _));
                if (w == 1 && h == 1) break;
                (level, w, h) = Half(level, w, h, role);
            }
            t.Mips = mips.Count;
            t.Format = role == ImageRole.Normal ? "BC5" : "BC7";
            t.Srgb = role == ImageRole.Color;
            t.Dds = Dds.Write(t.Width, t.Height, mips, role == ImageRole.Normal ? Dds.Bc5Unorm : t.Srgb ? Dds.Bc7UnormSrgb : Dds.Bc7Unorm);
            return t;
        }

        static readonly float[] SrgbToLinear = BuildLut();

        static float[] BuildLut()
        {
            var lut = new float[256];
            for (int i = 0; i < 256; i++)
            {
                float c = i / 255f;
                lut[i] = c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
            }
            return lut;
        }

        static byte LinearToSrgb(float l)
        {
            l = Math.Clamp(l, 0f, 1f);
            float c = l <= 0.0031308f ? l * 12.92f : 1.055f * MathF.Pow(l, 1f / 2.4f) - 0.055f;
            return (byte)Math.Clamp((int)MathF.Round(c * 255f), 0, 255);
        }

        // Cor: RGB em linear. Normal: vetor em −1..1. Dados: 0..1 como estão.
        static float[] ToFloats(byte[] rgba, int w, int h, ImageRole role)
        {
            var f = new float[w * h * 4];
            for (int i = 0; i < f.Length; i += 4)
            {
                for (int c = 0; c < 3; c++)
                    f[i + c] = role switch
                    {
                        ImageRole.Color => SrgbToLinear[rgba[i + c]],
                        ImageRole.Normal => rgba[i + c] / 127.5f - 1f,
                        _ => rgba[i + c] / 255f,
                    };
                f[i + 3] = rgba[i + 3] / 255f;
            }
            return f;
        }

        static byte[] ToBytes(float[] f, int w, int h, ImageRole role)
        {
            var b = new byte[w * h * 4];
            for (int i = 0; i < b.Length; i += 4)
            {
                if (role == ImageRole.Normal)
                {
                    float x = f[i], y = f[i + 1], z = f[i + 2];
                    float len = MathF.Sqrt(x * x + y * y + z * z);
                    if (len > 1e-6f) { x /= len; y /= len; z /= len; } else { x = 0; y = 0; z = 1; }
                    b[i] = Unorm((x + 1f) * 0.5f); b[i + 1] = Unorm((y + 1f) * 0.5f); b[i + 2] = Unorm((z + 1f) * 0.5f);
                }
                else
                    for (int c = 0; c < 3; c++) b[i + c] = role == ImageRole.Color ? LinearToSrgb(f[i + c]) : Unorm(f[i + c]);
                b[i + 3] = Unorm(f[i + 3]);
            }
            return b;
        }

        static byte Unorm(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

        static (float[], int, int) Half(float[] src, int w, int h, ImageRole role)
        {
            int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
            var dst = new float[nw * nh * 4];
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    int x0 = Math.Min(x * 2, w - 1), x1 = Math.Min(x * 2 + 1, w - 1);
                    int y0 = Math.Min(y * 2, h - 1), y1 = Math.Min(y * 2 + 1, h - 1);
                    for (int c = 0; c < 4; c++)
                        dst[(y * nw + x) * 4 + c] = 0.25f * (src[(y0 * w + x0) * 4 + c] + src[(y0 * w + x1) * 4 + c] + src[(y1 * w + x0) * 4 + c] + src[(y1 * w + x1) * 4 + c]);
                }
            return (dst, nw, nh);
        }

        static float[] Resize(float[] src, int w, int h, int nw, int nh)
        {
            var dst = new float[nw * nh * 4];
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    float sx = (x + 0.5f) * w / nw - 0.5f, sy = (y + 0.5f) * h / nh - 0.5f;
                    int x0 = Math.Clamp((int)MathF.Floor(sx), 0, w - 1), y0 = Math.Clamp((int)MathF.Floor(sy), 0, h - 1);
                    int x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, h - 1);
                    float fx = Math.Clamp(sx - x0, 0, 1), fy = Math.Clamp(sy - y0, 0, 1);
                    for (int c = 0; c < 4; c++)
                    {
                        float a = src[(y0 * w + x0) * 4 + c] * (1 - fx) + src[(y0 * w + x1) * 4 + c] * fx;
                        float b = src[(y1 * w + x0) * 4 + c] * (1 - fx) + src[(y1 * w + x1) * 4 + c] * fx;
                        dst[(y * nw + x) * 4 + c] = a * (1 - fy) + b * fy;
                    }
                }
            return dst;
        }
    }

    /// <summary>DDS com cabeçalho DX10: abre em qualquer visualizador e o Extra lê sem biblioteca.</summary>
    internal static class Dds
    {
        internal const uint Bc5Unorm = 83, Bc7Unorm = 98, Bc7UnormSrgb = 99;

        // Valores do formato DDS da Microsoft (DDS_HEADER, DDS_PIXELFORMAT, DDS_HEADER_DXT10).
        const uint Magic = 0x20534444, HeaderSize = 124, PixelFormatSize = 32, FourCcDx10 = 0x30315844;
        const uint FlagCaps = 0x1, FlagHeight = 0x2, FlagWidth = 0x4, FlagPixelFormat = 0x1000, FlagMipMapCount = 0x20000, FlagLinearSize = 0x80000;
        const uint PixelFormatFourCc = 0x4;
        const uint CapsComplex = 0x8, CapsTexture = 0x1000, CapsMipMap = 0x400000;
        const uint ResourceTexture2D = 3, NoMiscFlags = 0, ArraySize = 1, AlphaModeUnknown = 0;

        internal static byte[] Write(int width, int height, List<byte[]> mips, uint dxgi)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(Magic);
            w.Write(HeaderSize);
            w.Write(FlagCaps | FlagHeight | FlagWidth | FlagPixelFormat | FlagMipMapCount | FlagLinearSize);
            w.Write((uint)height); w.Write((uint)width);
            uint topMipSize = (uint)mips[0].Length, depth = 0;
            w.Write(topMipSize); w.Write(depth);
            w.Write((uint)mips.Count);
            for (int i = 0; i < 11; i++) w.Write(0u);
            w.Write(PixelFormatSize); w.Write(PixelFormatFourCc); w.Write(FourCcDx10);
            for (int i = 0; i < 5; i++) w.Write(0u);
            w.Write(CapsTexture | CapsMipMap | CapsComplex);
            for (int i = 0; i < 4; i++) w.Write(0u);
            w.Write(dxgi); w.Write(ResourceTexture2D); w.Write(NoMiscFlags); w.Write(ArraySize); w.Write(AlphaModeUnknown);
            foreach (var m in mips) w.Write(m);
            w.Flush();
            return ms.ToArray();
        }
    }
}
