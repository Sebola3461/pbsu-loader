using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using Extra.Format;

namespace Extra.Cli.Build
{
    /// <summary>Papel de uma imagem no glTF: decide o formato comprimido e o espaço de cor (DESENHO 7.2).</summary>
    internal enum ImageRole { Color, Data, Normal }

    internal sealed class ImageUse
    {
        internal int Image;
        internal ImageRole Role;
        internal readonly List<(string Material, string Property)> Uses = new();
    }

    internal static class GlbTools
    {
        /// <summary>Mantém só as bufferViews usadas e reescreve o BIN sem buracos.</summary>
        internal static void Compact(GlbFile glb)
        {
            var views = glb.Items("bufferViews");
            var used = new SortedSet<int>();
            foreach (var holder in ViewHolders(glb)) used.Add((int)GlbFile.Long(holder["bufferView"], -1));

            var map = new Dictionary<int, int>();
            var newViews = new JsonArray();
            using var ms = new MemoryStream();
            foreach (var old in used)
            {
                var seg = glb.View(old);
                while (ms.Length % 4 != 0) ms.WriteByte(0);
                var v = (JsonObject)views[old].DeepClone();
                v["byteOffset"] = (int)ms.Length;
                v["byteLength"] = seg.Count;
                ms.Write(seg.Array, seg.Offset, seg.Count);
                map[old] = newViews.Count;
                newViews.Add(v);
            }
            foreach (var holder in ViewHolders(glb)) holder["bufferView"] = map[(int)GlbFile.Long(holder["bufferView"], -1)];
            glb.Json["bufferViews"] = newViews;
            glb.Bin = ms.ToArray();
            if (glb.Json["buffers"] is not JsonArray b || b.Count == 0) glb.Json["buffers"] = new JsonArray(new JsonObject());
        }

        // Todo objeto que aponta para uma bufferView: accessor, os dois blocos do accessor esparso e imagem.
        static IEnumerable<JsonObject> ViewHolders(GlbFile glb)
        {
            foreach (var a in glb.Items("accessors").OfType<JsonObject>())
            {
                if (a["bufferView"] != null) yield return a;
                if (a["sparse"] is JsonObject sp)
                    foreach (var part in new[] { "indices", "values" })
                        if (sp[part] is JsonObject o && o["bufferView"] != null) yield return o;
            }
            foreach (var i in glb.Items("images").OfType<JsonObject>())
                if (i["bufferView"] != null) yield return i;
        }

        /// <summary>
        /// Nome único em todo material: o Extra acha o material do Piglet pelo nome para pôr as texturas comprimidas.
        /// Volta a lista do que foi renomeado.
        /// </summary>
        internal static List<string> UniqueMaterialNames(GlbFile glb)
        {
            var changed = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var mats = glb.Items("materials");
            for (int i = 0; i < mats.Count; i++)
            {
                var m = (JsonObject)mats[i];
                var name = m["name"]?.GetValue<string>()?.Trim() ?? "";
                if (name.Length > 0 && seen.Add(name)) continue;
                var novo = $"{(name.Length > 0 ? name : "material")}_{i}";
                changed.Add($"material {i} \"{name}\" → \"{novo}\"");
                m["name"] = novo;
                seen.Add(novo);
            }
            return changed;
        }

        static readonly (string Slot, string Property, ImageRole Role)[] Slots =
        {
            ("pbrMetallicRoughness.baseColorTexture", "_baseColorTexture", ImageRole.Color),
            ("pbrMetallicRoughness.metallicRoughnessTexture", "_metallicRoughnessTexture", ImageRole.Data),
            ("normalTexture", "_normalTexture", ImageRole.Normal),
            ("occlusionTexture", "_occlusionTexture", ImageRole.Data),
            ("emissiveTexture", "_emissiveTexture", ImageRole.Color),
            ("extensions.KHR_materials_pbrSpecularGlossiness.diffuseTexture", "_diffuseTexture", ImageRole.Color),
            ("extensions.KHR_materials_pbrSpecularGlossiness.specularGlossinessTexture", "_specularGlossinessTexture", ImageRole.Color),
        };

        /// <summary>Que imagens são usadas, por qual material e em que papel. Conflitos de papel viram aviso.</summary>
        internal static List<ImageUse> ImageUses(GlbFile glb, DiagnosticList diags, string file)
        {
            var textures = glb.Items("textures");
            var result = new Dictionary<int, ImageUse>();
            // Imagem usada em outro UV fica com o PNG em todos os usos: o placeholder valeria para o material inteiro.
            var keepPng = new HashSet<int>();
            foreach (var m in glb.Items("materials").OfType<JsonObject>())
            {
                var mat = m["name"]?.GetValue<string>() ?? "";
                foreach (var (slot, prop, role) in Slots)
                {
                    JsonNode node = m;
                    foreach (var part in slot.Split('.')) node = node?[part];
                    if (node?["index"] is not JsonNode ti) continue;
                    var t = (JsonObject)textures[(int)GlbFile.Long(ti, -1)];
                    if (t["source"] is not JsonNode src) continue;
                    int img = (int)GlbFile.Long(src, -1);
                    if (GlbFile.Long(node["texCoord"], 0) != 0)
                    {
                        diags.Warning(file, 0, $"material \"{mat}\": {prop} usa texCoord {node["texCoord"]}", "O Extra ainda só troca texturas do UV 0; esta imagem fica com o PNG do Piglet, sem compressão.");
                        keepPng.Add(img);
                        continue;
                    }
                    if (!result.TryGetValue(img, out var use)) result[img] = use = new ImageUse { Image = img, Role = role };
                    else if (use.Role != role)
                        diags.Warning(file, 0, $"a imagem {img} é usada como {Name(use.Role)} e como {Name(role)}",
                            $"Ela vai comprimida como {Name(use.Role)}. Use imagens separadas.");
                    use.Uses.Add((mat, prop));
                }
            }
            return result.Values.Where(u => !keepPng.Contains(u.Image)).OrderBy(u => u.Image).ToList();
        }

        /// <summary>Imagem de um encaixe de textura do material ({"index": n}), ou -1.</summary>
        internal static int SlotImage(GlbFile glb, JsonNode slot)
        {
            if (slot?["index"] is not JsonNode ti) return -1;
            var textures = glb.Items("textures");
            int t = (int)GlbFile.Long(ti, -1);
            if (t < 0 || t >= textures.Count || textures[t]?["source"] is not JsonNode src) return -1;
            return (int)GlbFile.Long(src, -1);
        }

        internal static string Name(ImageRole r) => r switch { ImageRole.Color => "cor", ImageRole.Normal => "normal", _ => "dado linear" };

        /// <summary>
        /// Troca o conteúdo das imagens comprimidas por um PNG 1×1 neutro. O Piglet monta os materiais com os mesmos
        /// encaixes de textura (e keywords) do original, e o Extra põe as comprimidas depois do spawn; tirar a imagem de
        /// vez mudaria o material que o Piglet cria. Imagem fora de <paramref name="uses"/> fica como está.
        /// </summary>
        internal static void ReplaceImagesWithPlaceholders(GlbFile glb, List<ImageUse> uses)
        {
            var images = glb.Items("images");
            var roles = uses.ToDictionary(u => u.Image, u => u.Role);
            var writes = new List<byte[]>();
            for (int i = 0; i < images.Count; i++)
            {
                if (!roles.TryGetValue(i, out var role)) { writes.Add(null); continue; }
                writes.Add(role == ImageRole.Normal ? Png1x1(128, 128, 255, 255) : Png1x1(255, 255, 255, 255));
            }
            var views = glb.Json["bufferViews"] as JsonArray ?? (JsonArray)(glb.Json["bufferViews"] = new JsonArray());
            using var ms = new MemoryStream();
            ms.Write(glb.Bin);
            for (int i = 0; i < images.Count; i++)
            {
                if (writes[i] == null) continue;
                while (ms.Length % 4 != 0) ms.WriteByte(0);
                var img = (JsonObject)images[i];
                img.Remove("uri");
                img["mimeType"] = "image/png";
                views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = (int)ms.Length, ["byteLength"] = writes[i].Length });
                img["bufferView"] = views.Count - 1;
                ms.Write(writes[i]);
            }
            glb.Bin = ms.ToArray();
            Compact(glb);
        }

        internal static byte[] Png1x1(byte r, byte g, byte b, byte a)
        {
            using var ms = new MemoryStream();
            ms.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
            Chunk(ms, "IHDR", new byte[] { 0, 0, 0, 1, 0, 0, 0, 1, 8, 6, 0, 0, 0 });
            using (var z = new MemoryStream())
            {
                using (var zl = new ZLibStream(z, CompressionLevel.Optimal, true)) zl.Write(new byte[] { 0, r, g, b, a });
                Chunk(ms, "IDAT", z.ToArray());
            }
            Chunk(ms, "IEND", Array.Empty<byte>());
            return ms.ToArray();
        }

        static void Chunk(Stream s, string type, byte[] data)
        {
            var t = System.Text.Encoding.ASCII.GetBytes(type);
            WriteBE(s, (uint)data.Length);
            s.Write(t); s.Write(data);
            WriteBE(s, Crc(t.Concat(data).ToArray()));
        }

        static void WriteBE(Stream s, uint v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }

        static uint Crc(byte[] data)
        {
            uint c = 0xFFFFFFFF;
            foreach (var b in data)
            {
                c ^= b;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }
            return c ^ 0xFFFFFFFF;
        }

        /// <summary>Bytes de uma imagem do GLB (só bufferView; imagem por URI não é aceita).</summary>
        internal static byte[] ImageBytes(GlbFile glb, int image)
        {
            var img = (JsonObject)glb.Items("images")[image];
            if (img["bufferView"] is not JsonNode v)
                throw new InvalidDataException($"a imagem {image} está fora do .glb (uri); exporte com as texturas embutidas");
            var seg = glb.View(v.GetValue<int>());
            return seg.ToArray();
        }
    }
}
