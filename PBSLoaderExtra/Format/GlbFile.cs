using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Extra.Format
{
    internal sealed class GlbFile
    {
        const uint Magic = 0x46546C67, ChunkJson = 0x4E4F534A, ChunkBin = 0x004E4942;

        internal JsonObject Json;
        internal byte[] Bin = Array.Empty<byte>();

        internal static GlbFile Read(byte[] data)
        {
            if (data.Length < 20 || BitConverter.ToUInt32(data, 0) != Magic)
                throw new InvalidDataException("não é um arquivo .glb (cabeçalho glTF binário ausente)");
            if (BitConverter.ToUInt32(data, 4) != 2) throw new InvalidDataException("só glTF 2.0 é aceito");
            var g = new GlbFile();
            int pos = 12;
            while (pos + 8 <= data.Length)
            {
                // Comprimento comparado ainda como uint: convertido antes, um valor >= 2^31 ficaria negativo.
                uint ulen = BitConverter.ToUInt32(data, pos);
                uint type = BitConverter.ToUInt32(data, pos + 4);
                if (ulen > (uint)(data.Length - pos - 8)) throw new InvalidDataException("bloco do .glb truncado");
                int len = (int)ulen;
                if (type == ChunkJson)
                {
                    try { g.Json = JsonNode.Parse(Encoding.UTF8.GetString(data, pos + 8, len).TrimEnd(' ', '\0')) as JsonObject; }
                    catch (System.Text.Json.JsonException e) { throw new InvalidDataException("JSON do .glb inválido: " + e.Message); }
                }
                else if (type == ChunkBin) { g.Bin = new byte[len]; Buffer.BlockCopy(data, pos + 8, g.Bin, 0, len); }
                pos += 8 + len;
            }
            if (g.Json == null) throw new InvalidDataException("o .glb não tem o bloco JSON");
            return g;
        }

        internal byte[] Write()
        {
            var bin = Bin ?? Array.Empty<byte>();
            int binPadded = (bin.Length + 3) & ~3;
            if (Json["buffers"] is JsonArray buffers && buffers.Count > 0 && buffers[0] is JsonObject b0) b0["byteLength"] = bin.Length;
            var json = Encoding.UTF8.GetBytes(Json.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
            int jsonPadded = (json.Length + 3) & ~3;
            int total = 12 + 8 + jsonPadded + (bin.Length > 0 ? 8 + binPadded : 0);
            using var ms = new MemoryStream(total);
            using var w = new BinaryWriter(ms);
            w.Write(Magic); w.Write(2u); w.Write((uint)total);
            w.Write((uint)jsonPadded); w.Write(ChunkJson); w.Write(json);
            for (int i = json.Length; i < jsonPadded; i++) w.Write((byte)' ');
            if (bin.Length > 0)
            {
                w.Write((uint)binPadded); w.Write(ChunkBin); w.Write(bin);
                for (int i = bin.Length; i < binPadded; i++) w.Write((byte)0);
            }
            return ms.ToArray();
        }

        /// <summary>Número inteiro de um campo, venha ele do arquivo ou gravado pelo build (int/long/double).</summary>
        internal static long Long(JsonNode n, long def)
        {
            if (n is not JsonValue v) return def;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<double>(out var d) && d == Math.Floor(d)) return (long)d;
            throw new InvalidDataException($"esperava um número inteiro e veio {v.ToJsonString()}");
        }

        internal JsonArray Items(string name) => Json[name] as JsonArray ?? new JsonArray();

        /// <summary>Bytes de uma bufferView (só do buffer 0, o BIN do .glb).</summary>
        internal ArraySegment<byte> View(int index)
        {
            var views = Items("bufferViews");
            if (index < 0 || index >= views.Count || views[index] is not JsonObject v) throw new InvalidDataException($"bufferView {index} não existe");
            if ((v["buffer"]?.GetValue<int>() ?? 0) != 0) throw new InvalidDataException("buffer externo não é aceito; exporte tudo dentro do .glb");
            long off = Long(v["byteOffset"], 0);
            long len = Long(v["byteLength"], -1);
            if (off < 0 || len < 0 || off + len > Bin.Length) throw new InvalidDataException($"bufferView {index} sai do bloco binário");
            return new ArraySegment<byte>(Bin, (int)off, (int)len);
        }
    }

    internal static class Hash
    {
        internal static string Sha256(byte[] data)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(data)).ToLowerInvariant();
        }

        internal static string Sha256File(string path)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            using var f = File.OpenRead(path);
            return Convert.ToHexString(sha.ComputeHash(f)).ToLowerInvariant();
        }
    }
}
