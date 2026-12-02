using System.Collections.Generic;
using System.IO;
using System.Linq;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Toml;

namespace PBSLoaderCommonExtra.Core.Screens;

/// <summary>Um item de <c>[[tela]]</c>.</summary>
/// <param name="Node">Nó do GLB (com UV) que mostra a tela.</param>
/// <param name="WidthPx">Largura da imagem.</param>
/// <param name="HeightPx">Altura da imagem.</param>
/// <param name="Script">Caminho do script Lua, relativo à pasta do pacote.</param>
/// <param name="RefreshHz">Quantas vezes por segundo <c>desenhar()</c> roda.</param>
public sealed record ScreenSection(string Node, int WidthPx, int HeightPx, string Script, double RefreshHz);

/// <summary>Lê <c>[[tela]]</c> do <c>pacote.toml</c> e confere o script (caminho, tamanho e sintaxe).</summary>
internal static class ScreenSectionsReader
{
    public const string ArrayName = "tela";

    /// <summary>Maior script aceito, em bytes.</summary>
    public const long MaxScriptBytes = 256 * 1024;

    public static List<ScreenSection> Read(TomlDocument document, string packageDirectory, string fileName, ICollection<PackageDiagnostic> diagnostics)
    {
        var screens = new List<ScreenSection>();
        foreach (TomlSection section in document.Sections.Where(s => s.Name == ArrayName && s.IsArrayItem))
        {
            var reader = new SectionReader(section, fileName, diagnostics);
            string? node = reader.String("no", required: true);
            double? width = reader.Number("largura_px", required: true, 16, ScreenCanvas.MaxSide);
            double? height = reader.Number("altura_px", required: true, 16, ScreenCanvas.MaxSide);
            string? script = reader.String("script", required: true);
            double? hz = reader.Number("atualizar_hz", required: false, 1, 30, 10);
            reader.ReportUnknownKeys();
            if (node is null || width is null || height is null || script is null || hz is null) continue;
            if (!CheckScript(reader, packageDirectory, script, diagnostics)) continue;
            screens.Add(new ScreenSection(node, (int)width.Value, (int)height.Value, script, hz.Value));
        }

        return screens;
    }

    static bool CheckScript(SectionReader reader, string packageDirectory, string script, ICollection<PackageDiagnostic> diagnostics)
    {
        if (!script.EndsWith(".lua", System.StringComparison.OrdinalIgnoreCase))
        {
            reader.ReportAt("script", DiagnosticCodes.InvalidValue, "O script precisa ser um arquivo .lua.");
            return false;
        }

        if (!PackageManifestReader.IsInsideDirectory(script, packageDirectory))
        {
            reader.ReportAt("script", DiagnosticCodes.UnsafePath, "O caminho do script precisa ser relativo e ficar dentro da pasta do pacote.");
            return false;
        }

        string path = Path.Combine(packageDirectory, script);
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            reader.ReportAt("script", DiagnosticCodes.FileNotFound, $"O script \"{script}\" não existe na pasta do pacote.");
            return false;
        }

        if (info.Length > MaxScriptBytes)
        {
            reader.ReportAt("script", DiagnosticCodes.InvalidValue, $"O script passa de {MaxScriptBytes / 1024} KB.");
            return false;
        }

        string? error;
        try
        {
            error = ScreenScript.CheckSyntax(script, File.ReadAllText(path));
        }
        catch (IOException e)
        {
            error = e.Message;
        }

        if (error is null) return true;
        diagnostics.Add(new PackageDiagnostic(DiagnosticCodes.InvalidValue, DiagnosticSeverity.Error, script, 0, 0, "Erro de sintaxe no script: " + error));
        return false;
    }
}
