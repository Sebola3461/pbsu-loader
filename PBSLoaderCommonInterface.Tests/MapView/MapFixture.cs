using System;
using System.IO;
using PBSLoaderCommonInterface.MapView;

namespace PBSLoaderCommonInterface.Tests.MapView
{
    /// <summary>Pasta de mapas temporária com um mapa de mod.</summary>
    internal sealed class MapFixture : IDisposable
    {
        internal string Root { get; } = Path.Combine(Path.GetTempPath(), "mapview-" + Guid.NewGuid().ToString("N"));
        internal string Maps => Path.Combine(Root, "maps");
        internal string Textures => Path.Combine(Maps, "Cidade", "textures");
        internal string Model => Path.Combine(Maps, "Cidade", "tiles", "centro", "centro.3ds");
        internal MapImageCache Cache => new(Path.Combine(Root, "cache"));

        internal MapFixture(string descriptor = "[map]\nbaseDir=Cidade\ntextures=textures\n")
        {
            Directory.CreateDirectory(Textures);
            File.WriteAllText(Path.Combine(Maps, "Cidade.map.txt"), descriptor);
        }

        internal MapSource Source => MapSource.Find(Maps, "Cidade");

        /// <summary>BMP de 24 bits, com a primeira linha embaixo.</summary>
        internal void Texture(string name, int width, int height, Func<int, int, (byte R, byte G, byte B)> pixel)
        {
            int stride = (width * 3 + 3) & ~3;
            using var w = new BinaryWriter(File.Create(Path.Combine(Textures, name)));
            w.Write((byte)'B'); w.Write((byte)'M'); w.Write(54 + stride * height); w.Write(0); w.Write(54);
            w.Write(40); w.Write(width); w.Write(height); w.Write((short)1); w.Write((short)24); w.Write(0); w.Write(stride * height);
            w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++) { (byte r, byte g, byte b) = pixel(x, y); w.Write(b); w.Write(g); w.Write(r); }
                for (int pad = width * 3; pad < stride; pad++) w.Write((byte)0);
            }
        }

        /// <summary>Malha densa e plana, para o enquadramento reconhecer a área como parte modelada.</summary>
        internal static ThreeDsWriter Ground(ThreeDsWriter writer, string material, float size = 100f, float height = 0f)
        {
            const int Cells = 5;
            float step = size / Cells;
            for (int x = 0; x < Cells; x++)
                for (int y = 0; y < Cells; y++)
                    writer.Floor("chao", material, x * step, y * step, (x + 1) * step, (y + 1) * step, height);
            return writer;
        }

        internal static (byte R, byte G, byte B) PixelAt(MapImage image, float worldX, float worldZ)
        {
            (float x, float y) = image.ToNormalized(worldX, worldZ);
            int o = ((int)(y * image.Height) * image.Width + (int)(x * image.Width)) * MapImage.BytesPerPixel;
            return (image.Rgb[o], image.Rgb[o + 1], image.Rgb[o + 2]);
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
