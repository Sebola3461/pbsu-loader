using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PBSLoaderCommonInterface.Tests.MapView
{
    /// <summary>Monta arquivos .3ds mínimos, com z para cima como os exportadores fazem.</summary>
    internal sealed class ThreeDsWriter
    {
        readonly List<byte[]> _blocks = new();

        internal ThreeDsWriter Material(string name, (byte R, byte G, byte B)? color = null, string texture = null, short transparencyPercent = 0)
        {
            var parts = new List<byte[]> { Block(0xA000, Text(name)) };
            if (color is { } c) parts.Add(Block(0xA020, Block(0x0011, new[] { c.R, c.G, c.B })));
            if (transparencyPercent > 0) parts.Add(Block(0xA050, Block(0x0030, Write(w => w.Write(transparencyPercent)))));
            if (texture != null) parts.Add(Block(0xA200, Block(0xA300, Text(texture))));
            _blocks.Add(Block(0xAFFF, parts.ToArray()));
            return this;
        }

        /// <summary>Retângulo horizontal na altura dada, virado para cima ou para baixo, com a textura esticada uma vez.</summary>
        internal ThreeDsWriter Floor(string name, string material, float minX, float minY, float maxX, float maxY, float height, bool facingUp = true) =>
            Mesh(name, material, new[] { (minX, minY, height), (maxX, minY, height), (maxX, maxY, height), (minX, maxY, height) },
                facingUp ? new ushort[] { 0, 1, 2, 0, 2, 3 } : new ushort[] { 0, 2, 1, 0, 3, 2 });

        internal ThreeDsWriter Mesh(string name, string material, (float X, float Y, float Z)[] vertices, ushort[] faces)
        {
            byte[] positions = Block(0x4110, Write(w =>
            {
                w.Write((ushort)vertices.Length);
                foreach ((float x, float y, float z) in vertices) { w.Write(x); w.Write(y); w.Write(z); }
            }));
            byte[] uvs = Block(0x4140, Write(w =>
            {
                w.Write((ushort)vertices.Length);
                for (int i = 0; i < vertices.Length; i++) { w.Write(i % 4 is 1 or 2 ? 0.999f : 0f); w.Write(i % 4 is 2 or 3 ? 0.999f : 0f); }
            }));
            byte[] list = Write(w =>
            {
                w.Write((ushort)(faces.Length / 3));
                for (int i = 0; i < faces.Length; i += 3) { w.Write(faces[i]); w.Write(faces[i + 1]); w.Write(faces[i + 2]); w.Write((ushort)0); }
            });
            byte[] groups = material == null ? new byte[0] : Block(0x4130, Text(material), Write(w =>
            {
                w.Write((ushort)(faces.Length / 3));
                for (int i = 0; i < faces.Length / 3; i++) w.Write((ushort)i);
            }));
            _blocks.Add(Block(0x4000, Text(name), Block(0x4100, positions, uvs, Block(0x4120, list, groups))));
            return this;
        }

        internal ThreeDsWriter Raw(ushort id, byte[] content)
        {
            _blocks.Add(Block(id, content));
            return this;
        }

        internal string Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, Block(0x4D4D, Block(0x3D3D, _blocks.ToArray())));
            return path;
        }

        static byte[] Text(string text) => Encoding.Latin1.GetBytes(text + "\0");

        static byte[] Write(System.Action<BinaryWriter> content)
        {
            var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream)) content(writer);
            return stream.ToArray();
        }

        static byte[] Block(ushort id, params byte[][] parts) => Write(w =>
        {
            w.Write(id);
            w.Write((uint)(6 + parts.Sum(p => p.Length)));
            foreach (byte[] part in parts) w.Write(part);
        });
    }
}
