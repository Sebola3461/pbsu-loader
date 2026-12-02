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

    /// <summary>Pintura com verniz.</summary>
    public const string Paint = "Extra/Paint";

    /// <summary>Vidro: transparente, com reflexo pleno.</summary>
    public const string Glass = "Extra/Glass";

    /// <summary>Nome do plano de materiais em <c>_gerado/</c>.</summary>
    public const string PlanFile = "materiais.json";

    static readonly Dictionary<string, string> PigletToExtra = new(StringComparer.Ordinal)
    {
        ["Piglet/MetallicRoughnessOpaque"] = Standard,
        ["Piglet/MetallicRoughnessBlend"] = Glass,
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

        return GeneratedJson.TryRead<BuildRecord>(trimmed, PackageBuilder.RecordFile)?.Id;
    }
}
