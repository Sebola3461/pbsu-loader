using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PBSLoaderCommonExtra.Core.Audio;

/// <summary>
/// Nomes dos eventos e barramentos pelo ID, lidos dos arquivos de GUIDs que o FMOD Studio grava no build
/// (<c>GUIDs.txt</c>, ou <c>&lt;banco&gt;.bank.guids</c> nos mods da SCS). Substituem o <c>Master.strings.bank</c>
/// quando ele não vem no pacote.
/// </summary>
public sealed class SoundNames
{
    /// <summary>Maior arquivo de GUIDs aceito, em bytes.</summary>
    public const long MaxFileBytes = 1024 * 1024;

    /// <summary>Mais arquivos de GUIDs lidos de um pacote.</summary>
    public const int MaxFiles = 32;

    readonly Dictionary<Guid, string> _byId = new();
    readonly Dictionary<string, Guid> _byPath = new(StringComparer.Ordinal);

    /// <summary>Sem nenhum nome.</summary>
    public static SoundNames Empty { get; } = new();

    /// <summary>Quantos nomes há.</summary>
    public int Count => _byId.Count;

    /// <summary>Caminho (<c>event:/...</c>, <c>bus:/...</c>) do ID, ou null.</summary>
    public string? PathOf(Guid id) => _byId.TryGetValue(id, out string? path) ? path : null;

    /// <summary>ID do caminho, ou null.</summary>
    public Guid? IdOf(string path) => _byPath.TryGetValue(path, out Guid id) ? id : null;

    /// <summary>Lê linhas <c>{guid} caminho</c>; as que não têm essa forma são ignoradas.</summary>
    public static SoundNames Parse(string text)
    {
        var names = new SoundNames();
        names.Add(text);
        return names;
    }

    /// <summary>Junta os arquivos <c>*.guids</c> e <c>GUIDs.txt</c> da pasta (os grandes demais são pulados).</summary>
    public static SoundNames FromFolder(string folder)
    {
        if (!Directory.Exists(folder)) return Empty;
        var names = new SoundNames();
        IEnumerable<string> files = Directory.GetFiles(folder)
            .Where(f => f.EndsWith(".guids", StringComparison.OrdinalIgnoreCase)
                        || Path.GetFileName(f).Equals("GUIDs.txt", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Take(MaxFiles);
        foreach (string file in files)
            if (new FileInfo(file).Length <= MaxFileBytes) names.Add(File.ReadAllText(file));
        return names.Count == 0 ? Empty : names;
    }

    void Add(string text)
    {
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            int close = line.IndexOf('}');
            if (!line.StartsWith('{') || close < 0) continue;
            if (!Guid.TryParse(line[..(close + 1)], out Guid id)) continue;
            string path = line[(close + 1)..].Trim();
            if (path.Length == 0 || !path.Contains(":/", StringComparison.Ordinal)) continue;
            _byId[id] = path;
            _byPath[path] = id;
        }
    }
}
