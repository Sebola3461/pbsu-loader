using System;
using System.IO;
using UnityEngine;

namespace Extra.Runtime
{
    /// <summary>DDS (DX10) já comprimido, lido fora da thread principal; vira Texture2D sem decodificar nada.</summary>
    internal sealed class DdsData
    {
        internal int Width, Height, Mips;
        internal TextureFormat Format;
        internal bool Linear;
        internal byte[] Bytes;
        internal int DataOffset, DataSize;

        const uint Magic = 0x20534444, FourCcDx10 = 0x30315844;
        const int MaxSide = 16384;

        /// <summary>Só formato e tamanhos; roda em qualquer thread.</summary>
        internal static DdsData Parse(byte[] b)
        {
            if (b.Length < 148 || BitConverter.ToUInt32(b, 0) != Magic) throw new InvalidDataException("não é DDS");
            if (BitConverter.ToUInt32(b, 84) != FourCcDx10) throw new InvalidDataException("DDS sem cabeçalho DX10");
            var d = new DdsData
            {
                Height = (int)BitConverter.ToUInt32(b, 12),
                Width = (int)BitConverter.ToUInt32(b, 16),
                Mips = Math.Max(1, (int)BitConverter.ToUInt32(b, 28)),
                Bytes = b,
                DataOffset = 148,
            };
            switch (BitConverter.ToUInt32(b, 128))
            {
                case 98: d.Format = TextureFormat.BC7; d.Linear = true; break;
                case 99: d.Format = TextureFormat.BC7; d.Linear = false; break;
                case 83: d.Format = TextureFormat.BC5; d.Linear = true; break;
                default: throw new InvalidDataException("formato DXGI não suportado: " + BitConverter.ToUInt32(b, 128));
            }
            // Arquivo hostil: lado fora de 1..16384 estouraria a conta de tamanho e mips demais girariam o laço à toa.
            if (d.Width < 1 || d.Width > MaxSide || d.Height < 1 || d.Height > MaxSide) throw new InvalidDataException($"tamanho fora do limite: {d.Width}x{d.Height}");
            int maxMips = 1 + (int)Math.Floor(Math.Log2(Math.Max(d.Width, d.Height)));
            if (d.Mips > maxMips) throw new InvalidDataException($"mips demais: {d.Mips} (máximo {maxMips})");
            long expected = 0;
            int w = d.Width, h = d.Height;
            for (int i = 0; i < d.Mips; i++) { expected += Math.Max(1, (w + 3) / 4) * (long)Math.Max(1, (h + 3) / 4) * 16; w = Math.Max(1, w / 2); h = Math.Max(1, h / 2); }
            if (b.Length - d.DataOffset < expected) throw new InvalidDataException("DDS truncado");
            d.DataSize = (int)expected;
            return d;
        }

        /// <summary>Cria a textura na GPU. Só na thread principal.</summary>
        internal unsafe Texture2D Create(string name, int aniso)
        {
            // mipChain = cadeia inteira até 1x1, a mesma que o extra build grava.
            var t = new Texture2D(Width, Height, Format, Mips > 1, Linear) { name = name };
            fixed (byte* p = Bytes) t.LoadRawTextureData((IntPtr)(p + DataOffset), DataSize);
            t.filterMode = FilterMode.Trilinear;
            t.wrapMode = TextureWrapMode.Repeat;
            t.anisoLevel = aniso;
            // Sem cópia na RAM depois de subir para a GPU.
            t.Apply(false, true);
            t.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            return t;
        }
    }
}
