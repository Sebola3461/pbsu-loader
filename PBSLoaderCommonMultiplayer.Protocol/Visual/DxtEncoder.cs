using System;
using System.IO;
using PBSLoaderCommonMultiplayer.Protocol.Content;
using StbImageSharp;

namespace PBSLoaderCommonMultiplayer.Protocol.Visual
{
    /// <summary>Textura pronta para o pacote visual: dimensões, codec DXT1/DXT5, contagem de mips e cadeia binária.</summary>
    public sealed record EncodedTexture(int Width, int Height, TextureCodec Codec, int Mips, byte[] Chain, bool HasAlpha);

    /// <summary>
    /// Decodifica imagens PNG/JPG/BMP/TGA sem depender do Unity e comprime em cadeia completa de mipmaps DXT1 (BC1) ou
    /// DXT5 (BC3), gerando arquivos <c>.pbstex</c> idênticos aos da exportação pela GPU. O mp-servidor usa para os pacotes
    /// visuais e o mod, para as pinturas que chegam de outros jogadores (envio à placa de vídeo bem menor que em RGBA).
    /// </summary>
    public static class DxtEncoder
    {
        public const long MaxImageFileBytes = 48L << 20;

        /// <summary>Lê um arquivo de imagem, ajusta para múltiplo de 4 até <see cref="TextureMips.MaxSize"/> e codifica em DXT.</summary>
        public static EncodedTexture EncodeFile(string path, bool forceAlpha = false)
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw new FileNotFoundException("textura não encontrada", path);
            if (info.Length > MaxImageFileBytes) throw new ContentRejectedException($"textura grande demais: {path}");
            return EncodeImageBytes(File.ReadAllBytes(path), forceAlpha);
        }

        public static EncodedTexture EncodeImageBytes(byte[] bytes, bool forceAlpha = false, int maxSide = TextureMips.MaxSize)
        {
            ImageResult decoded = ImageResult.FromMemory(bytes, ColorComponents.RedGreenBlueAlpha);
            if (decoded.Width <= 0 || decoded.Height <= 0)
                throw new ContentRejectedException("imagem inválida para textura");
            // O Unity usa linha 0 embaixo (V=0); StbImageSharp entrega linha 0 no topo.
            byte[] flipped = FlipVertical(decoded.Data, decoded.Width, decoded.Height);
            return EncodeRgba(flipped, decoded.Width, decoded.Height, forceAlpha, maxSide);
        }

        /// <summary>Codifica pixels RGBA com a linha 0 embaixo, como o Unity espera, reduzidos até <paramref name="maxSide"/>.</summary>
        public static EncodedTexture EncodeRgba(byte[] rgba, int srcWidth, int srcHeight, bool forceAlpha = false, int maxSide = TextureMips.MaxSize)
        {
            if (maxSide < TextureMips.MinSize) throw new ArgumentOutOfRangeException(nameof(maxSide));
            float scale = MathF.Min(1f, (float)Math.Min(maxSide, TextureMips.MaxSize) / Math.Max(srcWidth, srcHeight));
            int width = Math.Max(TextureMips.MinSize, ((int)(srcWidth * scale) / 4) * 4);
            int height = Math.Max(TextureMips.MinSize, ((int)(srcHeight * scale) / 4) * 4);

            byte[] level = width == srcWidth && height == srcHeight
                ? rgba
                : ResizeBilinear(rgba, srcWidth, srcHeight, width, height);

            bool hasAlpha = forceAlpha || HasTransparentPixels(level);
            TextureCodec codec = hasAlpha ? TextureCodec.Dxt5 : TextureCodec.Dxt1;
            int mips = TextureMips.MaxMips(width, height);
            long totalBytes = TextureMips.ChainBytes(width, height, codec, mips);
            var chain = new byte[totalBytes];

            int offset = 0;
            int w = width, h = height;
            for (int mip = 0; mip < mips; mip++)
            {
                int mipLen = (int)TextureMips.MipBytes(w, h, codec);
                if (codec == TextureCodec.Dxt1)
                    Bc1Encoder.EncodeLevel(level, w, h, chain.AsSpan(offset, mipLen));
                else
                    EncodeLevelDxt5(level, w, h, chain.AsSpan(offset, mipLen));
                offset += mipLen;

                if (mip + 1 < mips)
                {
                    int nw = Math.Max(1, w >> 1);
                    int nh = Math.Max(1, h >> 1);
                    level = Bc1Encoder.DownsampleBox(level, w, h, nw, nh);
                    w = nw;
                    h = nh;
                }
            }

            return new EncodedTexture(width, height, codec, mips, chain, hasAlpha);
        }

        static bool HasTransparentPixels(byte[] rgba)
        {
            for (int i = 3; i < rgba.Length; i += 28) // amostra 1 a cada 7 pixels, como o BusCapture
            {
                if (rgba[i] < 250) return true;
            }
            return false;
        }

        static byte[] FlipVertical(byte[] src, int width, int height)
        {
            int stride = width * 4;
            var dst = new byte[src.Length];
            for (int y = 0; y < height; y++)
            {
                Buffer.BlockCopy(src, (height - 1 - y) * stride, dst, y * stride, stride);
            }
            return dst;
        }

        static byte[] ResizeBilinear(byte[] src, int sw, int sh, int dw, int dh)
        {
            var dst = new byte[dw * dh * 4];
            float sx = sw / (float)dw;
            float sy = sh / (float)dh;
            for (int y = 0; y < dh; y++)
            {
                float fy = (y + 0.5f) * sy - 0.5f;
                int y0 = Math.Clamp((int)MathF.Floor(fy), 0, sh - 1);
                int y1 = Math.Min(sh - 1, y0 + 1);
                float ty = Math.Clamp(fy - y0, 0f, 1f);
                for (int x = 0; x < dw; x++)
                {
                    float fx = (x + 0.5f) * sx - 0.5f;
                    int x0 = Math.Clamp((int)MathF.Floor(fx), 0, sw - 1);
                    int x1 = Math.Min(sw - 1, x0 + 1);
                    float tx = Math.Clamp(fx - x0, 0f, 1f);

                    int i00 = (y0 * sw + x0) * 4;
                    int i10 = (y0 * sw + x1) * 4;
                    int i01 = (y1 * sw + x0) * 4;
                    int i11 = (y1 * sw + x1) * 4;
                    int o = (y * dw + x) * 4;
                    for (int c = 0; c < 4; c++)
                    {
                        float top = src[i00 + c] + (src[i10 + c] - src[i00 + c]) * tx;
                        float bot = src[i01 + c] + (src[i11 + c] - src[i01 + c]) * tx;
                        dst[o + c] = (byte)Math.Clamp((int)MathF.Round(top + (bot - top) * ty), 0, 255);
                    }
                }
            }
            return dst;
        }

        static void EncodeLevelDxt5(byte[] rgba, int width, int height, Span<byte> dst)
        {
            int bxCount = (width + 3) >> 2;
            int byCount = (height + 3) >> 2;
            Span<byte> block = stackalloc byte[64];
            int outOffset = 0;
            for (int by = 0; by < byCount; by++)
            {
                for (int bx = 0; bx < bxCount; bx++)
                {
                    Bc1Encoder.ExtractBlock(rgba, width, height, bx * 4, by * 4, block);
                    EncodeAlphaBlock(block, dst.Slice(outOffset, 8));
                    Bc1Encoder.EncodeColorBlock(block, dst.Slice(outOffset + 8, 8));
                    outOffset += 16;
                }
            }
        }

        // BC3 alfa: 2 extremos + 6 níveis interpolados (3 bits por pixel = 48 bits).
        static void EncodeAlphaBlock(ReadOnlySpan<byte> block, Span<byte> dst)
        {
            byte minA = 255, maxA = 0;
            for (int i = 3; i < 64; i += 4)
            {
                byte a = block[i];
                if (a < minA) minA = a;
                if (a > maxA) maxA = a;
            }
            dst[0] = maxA;
            dst[1] = minA;
            if (maxA == minA)
            {
                dst[2] = dst[3] = dst[4] = dst[5] = dst[6] = dst[7] = 0;
                return;
            }

            Span<int> pal = stackalloc int[8];
            pal[0] = maxA;
            pal[1] = minA;
            for (int k = 1; k <= 6; k++)
                pal[k + 1] = ((7 - k) * maxA + k * minA + 3) / 7;

            ulong bits = 0;
            for (int p = 0; p < 16; p++)
            {
                int a = block[p * 4 + 3];
                int best = 0;
                int bestErr = int.MaxValue;
                for (int k = 0; k < 8; k++)
                {
                    int err = Math.Abs(a - pal[k]);
                    if (err < bestErr)
                    {
                        bestErr = err;
                        best = k;
                    }
                }
                bits |= (ulong)best << (p * 3);
            }

            for (int i = 0; i < 6; i++)
                dst[2 + i] = (byte)((bits >> (i * 8)) & 0xFF);
        }
    }
}
