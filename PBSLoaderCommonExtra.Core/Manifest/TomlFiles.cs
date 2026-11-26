using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Text;
using PBSLoaderCommonExtra.Core.Toml;

namespace PBSLoaderCommonExtra.Core.Manifest;

/// <summary>Leitura e checagem de estrutura comuns aos arquivos TOML de um pacote (<c>pacote.toml</c>, <c>fisica.toml</c>).</summary>
internal static class TomlFiles
{
    /// <summary>Tamanho máximo de um arquivo TOML do pacote.</summary>
    public const int MaxFileBytes = 64 * 1024;

    /// <summary>
    /// Lê o texto de <paramref name="path"/>. Devolve null com um diagnóstico quando o arquivo passa do limite ou não pode
    /// ser lido; <paramref name="missing"/> diz se ele simplesmente não existe (sem diagnóstico).
    /// </summary>
    public static string? ReadText(string path, string fileName, ICollection<PackageDiagnostic> diagnostics, out bool missing)
    {
        missing = !File.Exists(path) && !Directory.Exists(path);
        if (missing) return null;
        if (Directory.Exists(path))
        {
            diagnostics.Add(new PackageDiagnostic(DiagnosticCodes.FileNotFound, DiagnosticSeverity.Error, fileName, 0, 0,
                $"{fileName} é uma pasta, não um arquivo."));
            return null;
        }
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes)
            {
                diagnostics.Add(new PackageDiagnostic(DiagnosticCodes.FileTooLarge, DiagnosticSeverity.Error, fileName, 0, 0,
                    $"{fileName} passa de {MaxFileBytes / 1024} KB."));
                return null;
            }

            return File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            string reason = e is UnauthorizedAccessException ? "sem permissão de leitura" : "o arquivo está em uso ou sumiu";
            diagnostics.Add(new PackageDiagnostic(DiagnosticCodes.FileNotFound, DiagnosticSeverity.Error, fileName, 0, 0,
                $"Não foi possível ler {fileName}: {reason}."));
            return null;
        }
    }

    /// <summary>
    /// Junta as tabelas simples conhecidas por nome. Seção desconhecida, colchete duplo numa tabela simples ou simples
    /// numa lista de tabelas viram diagnóstico; os itens de <paramref name="arrayNames"/> ficam de fora.
    /// </summary>
    public static Dictionary<string, TomlSection> CollectTables(TomlDocument document, string fileName,
        IReadOnlyCollection<string> tableNames, IReadOnlyCollection<string> arrayNames, ICollection<PackageDiagnostic> diagnostics)
    {
        var tables = new Dictionary<string, TomlSection>();
        foreach (TomlSection section in document.Sections)
        {
            if (arrayNames.Contains(section.Name) && section.IsArrayItem) continue;
            if (CheckSectionName(section, fileName, tableNames, arrayNames, diagnostics)) tables[section.Name] = section;
        }

        return tables;
    }

    /// <summary>A seção obrigatória <paramref name="name"/>, ou null com um diagnóstico.</summary>
    public static TomlSection? Required(Dictionary<string, TomlSection> tables, string name, string fileName,
        ICollection<PackageDiagnostic> diagnostics)
    {
        if (tables.TryGetValue(name, out TomlSection? section)) return section;
        diagnostics.Add(new PackageDiagnostic(DiagnosticCodes.MissingRequired, DiagnosticSeverity.Error, fileName, 0, 0,
            $"Falta a seção [{name}]."));
        return null;
    }

    /// <summary>A seção <paramref name="name"/>, se existir.</summary>
    public static TomlSection? Optional(Dictionary<string, TomlSection> tables, string name) =>
        tables.TryGetValue(name, out TomlSection? section) ? section : null;

    /// <summary>Erro posicionado no cabeçalho de <paramref name="section"/>.</summary>
    public static PackageDiagnostic SectionError(string code, TomlSection section, string fileName, string message) =>
        new(code, DiagnosticSeverity.Error, fileName, section.Line, section.Column, message);

    static bool CheckSectionName(TomlSection section, string fileName, IReadOnlyCollection<string> tableNames,
        IReadOnlyCollection<string> arrayNames, ICollection<PackageDiagnostic> diagnostics)
    {
        if (arrayNames.Contains(section.Name))
        {
            diagnostics.Add(SectionError(DiagnosticCodes.WrongType, section, fileName,
                $"[{section.Name}] usa colchetes duplos: [[{section.Name}]], um por item."));
            return false;
        }

        if (!tableNames.Contains(section.Name))
        {
            string? closest = NameSuggester.FindClosest(section.Name, tableNames.Concat(arrayNames));
            diagnostics.Add(SectionError(DiagnosticCodes.UnknownKey, section, fileName, $"Seção desconhecida [{section.Name}].") with
            {
                Suggestion = closest is null ? null : $"Você quis dizer [{closest}]?",
            });
            return false;
        }

        if (!section.IsArrayItem) return true;
        diagnostics.Add(SectionError(DiagnosticCodes.WrongType, section, fileName, $"[{section.Name}] usa colchetes simples, não duplos."));
        return false;
    }
}
