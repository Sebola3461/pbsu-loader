using System;
using System.Collections.Generic;
using System.IO;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Shell;

namespace PBSLoaderCommonExtra.Core.Rendering;

/// <summary>
/// Uma pintura (skin) lida de <c>skins/&lt;nome&gt;.txt</c>. Compatível com o menu nativo de skins do Proton Bus:
/// <list type="bullet">
/// <item><c>[skin] skin001=Arquivo.png</c> mostra a prévia no menu do jogo e aplica a textura em todos os materiais
/// marcados como <c>Pintura</c> (<see cref="ExtraShaders.Paint"/>).</item>
/// <item><c>[materiais]</c> (opcional, do Extra) troca a textura de qualquer material PBR pelo nome exato do material
/// no Blender (ex.: <c>Bancos=estofado.png</c>, <c>Vidros=adesivo.png</c>).</item>
/// </list>
/// </summary>
public sealed record SkinFile(string? PaintTexture, IReadOnlyDictionary<string, string> MaterialTextures)
{
    /// <summary>Pasta padrão de skins dentro do pacote.</summary>
    public const string DefaultFolder = "skins";

    /// <summary>Lê um arquivo <c>.txt</c> de skin dentro de <paramref name="skinsDirectory"/>; devolve null se ausente ou inválido.</summary>
    public static SkinFile? Read(string skinFilePath, string skinsDirectory)
    {
        if (!File.Exists(skinFilePath)) return null;
        string text;
        try { text = ClassicSoundRewriter.ReadText(skinFilePath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }

        return Parse(text, skinsDirectory);
    }

    /// <summary>Interpreta o conteúdo de um <c>.txt</c> de skin, resolvendo caminhos relativos seguros em <paramref name="skinsDirectory"/>.</summary>
    public static SkinFile Parse(string text, string skinsDirectory)
    {
        string? paint = null;
        var materials = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string section = "";

        using var reader = new StringReader(text);
        string? raw;
        while ((raw = reader.ReadLine()) is not null)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';') continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                section = line[1..^1].Trim().ToLowerInvariant();
                continue;
            }

            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            string value = line[(eq + 1)..].Trim();
            if (key.Length == 0 || value.Length == 0) continue;

            string? resolved = ResolveImage(value, skinsDirectory);
            if (resolved is null) continue;

            if (section == "skin" && key.Equals("skin001", StringComparison.OrdinalIgnoreCase))
                paint = resolved;
            else if (section == "materiais")
                materials[key] = resolved;
        }

        return new SkinFile(paint, materials);
    }

    static string? ResolveImage(string relativePath, string skinsDirectory)
    {
        if (!PackageManifestReader.IsInsideDirectory(relativePath, skinsDirectory)) return null;
        string full = Path.Combine(skinsDirectory, relativePath);

        // Quando o .txt aponta para um .png/.jpg (para o menu nativo do jogo exibir a prévia) e existe um .dds com o
        // mesmo nome ao lado, o Extra carrega o .dds direto na GPU (4x-8x menos VRAM e carga quase instantânea).
        if (!full.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
        {
            string companionDds = Path.ChangeExtension(full, ".dds");
            if (File.Exists(companionDds)) return companionDds;
        }

        return File.Exists(full) ? full : null;
    }
}
