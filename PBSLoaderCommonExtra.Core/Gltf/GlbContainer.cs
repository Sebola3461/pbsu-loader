using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PBSLoaderCommonExtra.Core.Diagnostics;

namespace PBSLoaderCommonExtra.Core.Gltf;

/// <summary>O JSON e o binário de um arquivo GLB (glTF 2.0 binário).</summary>
public sealed class GlbContainer
{
    /// <summary>Tamanho máximo do arquivo GLB.</summary>
    public const long MaxFileBytes = 1L << 30;

    /// <summary>Tamanho máximo do chunk JSON.</summary>
    public const int MaxJsonBytes = 64 << 20;

    const uint Magic = 0x46546C67;
    const uint JsonChunk = 0x4E4F534A;
    const uint BinChunk = 0x004E4942;
    const int HeaderBytes = 12;
    const int ChunkHeaderBytes = 8;

    readonly byte[] _original;
    readonly MemoryStream _appended = new();

    GlbContainer(JsonObject json, byte[] original)
    {
        Json = json;
        _original = original;
    }

    /// <summary>O documento glTF.</summary>
    public JsonObject Json { get; }

    /// <summary>Tamanho do buffer 0: o chunk BIN lido mais o que foi acrescentado.</summary>
    public int BinaryLength => _appended.Length == 0 ? _original.Length : AppendStart + (int)_appended.Length;

    int AppendStart => Align4(_original.Length);

    /// <summary>
    /// Lê um GLB. Cabeçalho, blocos e JSON são conferidos antes de qualquer uso; problema vira diagnóstico em
    /// <paramref name="diagnostics"/> e o retorno é null.
    /// </summary>
    public static GlbContainer? Read(byte[] data, string fileLabel, ICollection<PackageDiagnostic> diagnostics)
    {
        string? error = ReadChunks(data, out byte[] jsonBytes, out byte[] binary);
        if (error is null)
        {
            JsonObject? json = ParseJson(jsonBytes, out error);
            if (json is not null) return new GlbContainer(json, binary);
        }

        diagnostics.Add(new PackageDiagnostic(DiagnosticCodes.InvalidModel, DiagnosticSeverity.Error, fileLabel, 0, 0,
            "GLB inválido: " + error));
        return null;
    }

    static string? ReadChunks(byte[] data, out byte[] json, out byte[] binary)
    {
        json = binary = Array.Empty<byte>();
        if (data.Length < HeaderBytes + ChunkHeaderBytes) return "arquivo curto demais.";
        if (data.LongLength > MaxFileBytes) return "arquivo maior que 1 GB.";

        ReadOnlySpan<byte> span = data;
        if (BinaryPrimitives.ReadUInt32LittleEndian(span) != Magic) return "não começa com \"glTF\" (exporte como glTF binário .glb).";
        if (BinaryPrimitives.ReadUInt32LittleEndian(span[4..]) != 2) return "só glTF 2.0 é aceito.";
        if (BinaryPrimitives.ReadUInt32LittleEndian(span[8..]) != data.Length) return "o tamanho no cabeçalho não bate com o arquivo.";

        if (!TryChunk(span, HeaderBytes, out uint type, out ReadOnlySpan<byte> chunk, out int next) || type != JsonChunk)
            return "o primeiro bloco precisa ser o JSON.";
        if (chunk.Length > MaxJsonBytes) return "JSON maior que 64 MB.";
        json = chunk.ToArray();

        // glTF 2.0, seção 4.4: blocos de tipo desconhecido são ignorados; o BIN, se houver, é o primeiro do tipo BIN.
        while (next < data.Length)
        {
            if (!TryChunk(span, next, out type, out chunk, out next)) return "bloco depois do JSON com tamanho inválido.";
            if (type != BinChunk) continue;
            binary = chunk.ToArray();
            return null;
        }

        return null;
    }

    static bool TryChunk(ReadOnlySpan<byte> data, int offset, out uint type, out ReadOnlySpan<byte> chunk, out int next)
    {
        type = 0;
        chunk = default;
        next = data.Length;
        if (offset > data.Length - ChunkHeaderBytes) return false;

        uint length = BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
        type = BinaryPrimitives.ReadUInt32LittleEndian(data[(offset + 4)..]);
        long end = (long)offset + ChunkHeaderBytes + length;
        if (end > data.Length) return false;

        chunk = data.Slice(offset + ChunkHeaderBytes, (int)length);
        next = (int)end;
        return true;
    }

    static JsonObject? ParseJson(byte[] bytes, out string? error)
    {
        try
        {
            if (JsonNode.Parse(bytes) is JsonObject json)
            {
                // No .NET 6 o JsonObject monta o dicionário só no primeiro acesso, e chave repetida lança ali; percorrer
                // agora traz o erro para dentro deste try.
                Materialize(json);
                error = null;
                return json;
            }

            error = "o JSON não é um objeto.";
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            error = "JSON corrompido ou com chave repetida.";
        }

        return null;
    }

    static void Materialize(JsonNode root)
    {
        var pending = new Stack<JsonNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            JsonNode node = pending.Pop();
            IEnumerable<JsonNode?> children = node switch
            {
                JsonObject o => (IEnumerable<JsonNode?>)System.Linq.Enumerable.Select(o, p => p.Value),
                JsonArray a => a,
                _ => Array.Empty<JsonNode?>(),
            };
            foreach (JsonNode? child in children)
                if (child is not null) pending.Push(child);
        }
    }

    /// <summary>Copia <paramref name="destination"/>.Length bytes do buffer 0 a partir de <paramref name="offset"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">O trecho sai do buffer.</exception>
    public void ReadBinary(int offset, Span<byte> destination)
    {
        if (offset < 0 || offset > BinaryLength - destination.Length) throw new ArgumentOutOfRangeException(nameof(offset));
        for (int i = 0; i < destination.Length; i++) destination[i] = ByteAt(offset + i);
    }

    byte ByteAt(int offset)
    {
        if (offset < _original.Length) return _original[offset];
        if (offset < AppendStart) return 0;
        return _appended.GetBuffer()[offset - AppendStart];
    }

    /// <summary>Acrescenta bytes ao buffer 0, alinhados a 4, e devolve o offset onde começaram.</summary>
    public int AppendBinary(ReadOnlySpan<byte> bytes)
    {
        while (_appended.Length % 4 != 0) _appended.WriteByte(0);
        int offset = AppendStart + (int)_appended.Length;
        _appended.Write(bytes);
        return offset;
    }

    /// <summary>Grava o GLB, atualizando o tamanho do buffer 0 para o binário atual.</summary>
    public byte[] Write()
    {
        int binaryLength = BinaryLength;
        if (JsonRead.At(Json["buffers"], 0) is JsonObject buffer) buffer["byteLength"] = binaryLength;

        byte[] json = Encoding.UTF8.GetBytes(Json.ToJsonString());
        int jsonPadded = Align4(json.Length);
        int binPadded = Align4(binaryLength);
        bool hasBin = binaryLength > 0;
        int total = HeaderBytes + ChunkHeaderBytes + jsonPadded + (hasBin ? ChunkHeaderBytes + binPadded : 0);

        using var stream = new MemoryStream(total);
        using var writer = new BinaryWriter(stream);
        writer.Write(Magic);
        writer.Write(2u);
        writer.Write((uint)total);
        writer.Write((uint)jsonPadded);
        writer.Write(JsonChunk);
        writer.Write(json);
        for (int i = json.Length; i < jsonPadded; i++) writer.Write((byte)' ');
        if (hasBin) WriteBinaryChunk(writer, binPadded);
        return stream.ToArray();
    }

    void WriteBinaryChunk(BinaryWriter writer, int paddedLength)
    {
        writer.Write((uint)paddedLength);
        writer.Write(BinChunk);
        writer.Write(_original);
        int written = _original.Length;
        if (_appended.Length > 0)
        {
            for (; written < AppendStart; written++) writer.Write((byte)0);
            writer.Write(_appended.GetBuffer(), 0, (int)_appended.Length);
            written += (int)_appended.Length;
        }

        for (; written < paddedLength; written++) writer.Write((byte)0);
    }

    static int Align4(int value) => (value + 3) & ~3;
}
