using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PBSLoaderCommonInterface.MapView
{
    /// <summary>Imagem pronta de cada mapa em disco: um arquivo por mapa, trocado quando os modelos ou as texturas mudam.</summary>
    internal sealed class MapImageCache
    {
        const uint Magic = 0x50414D55; // "UMAP"
        const int FormatVersion = 1;
        const int MaximumSide = 8192;

        readonly string _folder;

        internal MapImageCache(string folder) => _folder = folder;

        internal MapImage Read(MapSource source)
        {
            string path = PathOf(source);
            if (!File.Exists(path)) return null;
            try
            {
                using var reader = new BinaryReader(File.OpenRead(path));
                if (reader.ReadUInt32() != Magic || reader.ReadInt32() != FormatVersion || reader.ReadString() != Fingerprint(source)) return null;
                int width = reader.ReadInt32(), height = reader.ReadInt32();
                if (width is < 1 or > MaximumSide || height is < 1 or > MaximumSide) return null;
                var bounds = new MapBounds(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var rgb = new byte[width * height * MapImage.BytesPerPixel];
                using var pixels = new DeflateStream(reader.BaseStream, CompressionMode.Decompress);
                return ReadFully(pixels, rgb) ? new MapImage(width, height, bounds, rgb) : null;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or FormatException or UnauthorizedAccessException) { return null; }
        }

        /// <summary>Grava a imagem; com o disco cheio ou protegido devolve false, e o mapa só é refeito na próxima vez.</summary>
        internal bool Write(MapSource source, MapImage image)
        {
            string path = PathOf(source), temporary = path + ".tmp";
            try
            {
                Directory.CreateDirectory(_folder);
                using (var writer = new BinaryWriter(File.Create(temporary)))
                {
                    writer.Write(Magic);
                    writer.Write(FormatVersion);
                    writer.Write(Fingerprint(source));
                    writer.Write(image.Width);
                    writer.Write(image.Height);
                    writer.Write(image.Bounds.MinX);
                    writer.Write(image.Bounds.MinZ);
                    writer.Write(image.Bounds.MaxX);
                    writer.Write(image.Bounds.MaxZ);
                    writer.Flush();
                    using var pixels = new DeflateStream(writer.BaseStream, CompressionLevel.Fastest, leaveOpen: true);
                    pixels.Write(image.Rgb, 0, image.Rgb.Length);
                }
                File.Move(temporary, path, overwrite: true);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                TryDelete(temporary);
                return false;
            }
        }

        static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        static bool ReadFully(Stream stream, byte[] buffer)
        {
            int filled = 0;
            while (filled < buffer.Length)
            {
                int read = stream.Read(buffer, filled, buffer.Length - filled);
                if (read <= 0) return false;
                filled += read;
            }
            return true;
        }

        string PathOf(MapSource source) => Path.Combine(_folder, Hash(source.Name.ToLowerInvariant()) + ".map");

        static string Fingerprint(MapSource source)
        {
            var text = new StringBuilder();
            foreach (string model in source.Models) Describe(text, new FileInfo(model));
            if (source.TexturesFolder != null && Directory.Exists(source.TexturesFolder))
                foreach (FileInfo texture in new DirectoryInfo(source.TexturesFolder).GetFiles()) Describe(text, texture);
            foreach (string marker in source.RouteMarkers.OrderBy(name => name, StringComparer.OrdinalIgnoreCase)) text.Append(marker).Append('\n');
            return Hash(text.ToString());
        }

        static void Describe(StringBuilder text, FileInfo file) =>
            text.Append(file.FullName.ToLowerInvariant()).Append('|').Append(file.Length).Append('|').Append(file.LastWriteTimeUtc.Ticks).Append('\n');

        static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];
    }
}
