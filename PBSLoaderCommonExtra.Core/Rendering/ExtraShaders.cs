using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using PBSLoaderCommonExtra.Core.Shell;

namespace PBSLoaderCommonExtra.Core.Rendering;

/// <summary>Quais materiais do Piglet viram shaders do Extra, e como reconhecer um ônibus Extra no jogo.</summary>
public static class ExtraShaders
{
    /// <summary>Nome do recurso, embutido na DLL do mod, com o AssetBundle de shaders.</summary>
    public const string BundleResource = "extra_shaders";

    /// <summary>Material padrão: metal e rugosidade, opaco.</summary>
    public const string Standard = "Extra/Standard";

    static readonly Dictionary<string, string> PigletToExtra = new(StringComparer.Ordinal)
    {
        ["Piglet/MetallicRoughnessOpaque"] = Standard,
    };

    /// <summary>Shader do Extra que substitui este shader do Piglet, ou null se o material fica como está.</summary>
    public static string? ReplacementFor(string pigletShader) => PigletToExtra.TryGetValue(pigletShader, out string? extra) ? extra : null;

    /// <summary>
    /// Id do pacote se <paramref name="vehicleFolder"/> (a pasta que o jogo usa como <c>baseDir</c> do ônibus) é a
    /// pasta gerada de um pacote Extra; null para ônibus do jogo e mods comuns.
    /// </summary>
    public static string? ExtraBusId(string? vehicleFolder)
    {
        if (string.IsNullOrEmpty(vehicleFolder)) return null;
        string trimmed = vehicleFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!string.Equals(Path.GetFileName(trimmed), ShellGenerator.GeneratedFolder, StringComparison.OrdinalIgnoreCase)) return null;

        try
        {
            string record = Path.Combine(trimmed, PackageBuilder.RecordFile);
            return File.Exists(record) ? JsonSerializer.Deserialize<BuildRecord>(File.ReadAllText(record))?.Id : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
