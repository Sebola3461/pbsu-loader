using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PBSLoaderCommonMultiplayer.Server.Moderation
{
    internal enum ModerationOperation { Op, Deop, Kick, Ban, Unban }

    /// <summary>
    /// Uma linha do histórico: quem fez, com quem, quando e por quê. <paramref name="Actor"/> é <see cref="Console"/> ou a chave
    /// do moderador; os nomes são os que os dois usavam na hora. <paramref name="Until"/> nulo num banimento é permanente.
    /// </summary>
    internal sealed record ModerationEntry(
        [property: JsonPropertyName("utc")] DateTime Utc,
        [property: JsonPropertyName("operation")] ModerationOperation Operation,
        [property: JsonPropertyName("actor")] string Actor,
        [property: JsonPropertyName("actor_name")] string ActorName,
        [property: JsonPropertyName("target")] string Target,
        [property: JsonPropertyName("target_name")] string TargetName,
        [property: JsonPropertyName("device")] string? Device = null,
        [property: JsonPropertyName("until")] DateTime? Until = null,
        [property: JsonPropertyName("reason")] string Reason = "")
    {
        public const string Console = "console";
        const int KeyLength = 64;

        [JsonIgnore]
        public bool IsComplete => Utc != default && Enum.IsDefined(Operation) && !string.IsNullOrEmpty(ActorName) && TargetName != null && Reason != null
            && (Actor == Console || IsKey(Actor)) && IsKey(Target) && (Device == null || IsKey(Device));

        static bool IsKey(string? value) => value is { Length: KeyLength } && value.All(char.IsAsciiHexDigit);
    }

    /// <summary>
    /// O arquivo de moderação, só de acréscimo. Ao contrário do log da sessão, é ele que diz quem é moderador e quem está
    /// banido, então falha de leitura ou de gravação aparece para quem chama.
    /// </summary>
    internal sealed class ModerationHistory
    {
        static readonly JsonSerializerOptions Options = new()
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        };

        readonly string _path;

        ModerationHistory(string path, IReadOnlyList<ModerationEntry> entries) => (_path, Entries) = (path, entries);

        /// <summary>O que havia no arquivo quando ele foi aberto.</summary>
        public IReadOnlyList<ModerationEntry> Entries { get; }

        /// <summary>A última linha que <see cref="Open"/> tirou por estar pela metade, ou null.</summary>
        public string? DroppedLine { get; private init; }

        /// <summary>
        /// Lê o arquivo, que pode não existir ainda. Linha inválida lança <see cref="InvalidDataException"/>, menos a última sem
        /// quebra de linha: é uma gravação interrompida, que sai do arquivo e fica em <see cref="DroppedLine"/>.
        /// </summary>
        public static ModerationHistory Open(string path)
        {
            var entries = new List<ModerationEntry>();
            if (!File.Exists(path)) return new ModerationHistory(path, entries);
            string? dropped = null;
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length > 0 && bytes[^1] != (byte)'\n')
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) dropped = FinishLastLine(file);
                bytes = File.ReadAllBytes(path);
            }
            int start = 0;
            for (int line = 1; start < bytes.Length; line++)
            {
                int end = Array.IndexOf(bytes, (byte)'\n', start);
                string text = Text(bytes.AsSpan(start, end - start));
                if (text.Length > 0) entries.Add(Parse(text) ?? throw new InvalidDataException($"linha {line} inválida"));
                start = end + 1;
            }
            return new ModerationHistory(path, entries) { DroppedLine = dropped };
        }

        static string Text(ReadOnlySpan<byte> line) => Encoding.UTF8.GetString(line).Trim('\uFEFF', '\r', ' ');

        /// <summary>Deixa o arquivo terminado em quebra de linha: completa a última linha se ela for válida, senão a tira e devolve o texto.</summary>
        static string? FinishLastLine(FileStream file)
        {
            var bytes = new byte[file.Length];
            file.Position = 0;
            file.ReadExactly(bytes);
            int start = Array.LastIndexOf(bytes, (byte)'\n') + 1;
            string text = Text(bytes.AsSpan(start));
            if (Parse(text) != null)
            {
                file.WriteByte((byte)'\n');
                return null;
            }
            file.SetLength(start);
            return text;
        }

        static ModerationEntry? Parse(string line)
        {
            try
            {
                return JsonSerializer.Deserialize<ModerationEntry>(line, Options) is { IsComplete: true } entry ? entry : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>Grava antes de voltar; falha de disco lança <see cref="IOException"/> ou <see cref="UnauthorizedAccessException"/>.</summary>
        public void Append(ModerationEntry entry)
        {
            byte[] line = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entry, Options) + "\n");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            using var file = new FileStream(_path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, bufferSize: 0);
            if (!EndsLine(file)) FinishLastLine(file);
            long before = file.Length;
            file.Position = before;
            try
            {
                file.Write(line);
                file.Flush(flushToDisk: true);
            }
            catch (IOException)
            {
                file.SetLength(before);
                throw;
            }
        }

        static bool EndsLine(FileStream file)
        {
            if (file.Length == 0) return true;
            file.Position = file.Length - 1;
            return file.ReadByte() == '\n';
        }
    }
}
