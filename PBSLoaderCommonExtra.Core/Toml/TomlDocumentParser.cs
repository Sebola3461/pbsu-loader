using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using PBSLoaderCommonExtra.Core.Diagnostics;
using Tomlyn.Syntax;

namespace PBSLoaderCommonExtra.Core.Toml;

/// <summary>
/// Lê TOML pela árvore de sintaxe do Tomlyn, guardando linha e coluna de cada valor. O modelo de objetos do Tomlyn
/// perde as posições, e o criador precisa saber onde está o erro.
/// </summary>
public static class TomlDocumentParser
{
    /// <summary>Aninhamento máximo de listas e tabelas aceito antes de chamar o Tomlyn.</summary>
    public const int MaxNesting = 16;

    /// <summary>
    /// Lê <paramref name="text"/>. Erros de sintaxe e chaves que o Extra não aceita (com ponto, repetidas) vão para
    /// <paramref name="diagnostics"/>; com erro de sintaxe o retorno é null.
    /// </summary>
    public static TomlDocument? Parse(string text, string fileLabel, ICollection<PackageDiagnostic> diagnostics)
    {
        if (!TomlNestingGuard.IsWithinLimit(text, MaxNesting, out int line, out int column))
        {
            diagnostics.Add(new PackageDiagnostic(DiagnosticCodes.NestingTooDeep, DiagnosticSeverity.Error, fileLabel, line, column,
                $"Listas ou tabelas aninhadas em mais de {MaxNesting} níveis."));
            return null;
        }

        DocumentSyntax syntax = Tomlyn.Toml.Parse(text, fileLabel);
        if (syntax.HasErrors)
        {
            foreach (DiagnosticMessage message in syntax.Diagnostics.Where(m => m.Kind == DiagnosticMessageKind.Error))
                diagnostics.Add(Translate(message, fileLabel));
            return null;
        }

        var root = new TomlSection("", false, 1, 1, ReadEntries(syntax.KeyValues, fileLabel, diagnostics));
        var sections = new List<TomlSection>();
        foreach (TableSyntaxBase table in syntax.Tables)
        {
            string? name = KeyName(table.Name, fileLabel, diagnostics);
            if (name is null) continue;
            TextPosition start = table.Span.Start;
            sections.Add(new TomlSection(name, table is TableArraySyntax, start.Line + 1, start.Column + 1,
                ReadEntries(table.Items, fileLabel, diagnostics)));
        }

        return new TomlDocument(root, sections);
    }

    // O Tomlyn recusa chave e tabela repetidas como erro de sintaxe, em inglês. O padrão segue o texto do Tomlyn 0.20.0;
    // se ele mudar, a mensagem cai no caso genérico (teste DuplicateKeyIsReportedInPortuguese avisa).
    static readonly Regex AlreadyDefined = new(@"^The key `(?<key>[^`]+)` is already defined at \((?<line>\d+),", RegexOptions.CultureInvariant);

    static PackageDiagnostic Translate(DiagnosticMessage message, string fileLabel)
    {
        Match match = AlreadyDefined.Match(message.Message);
        if (!match.Success)
            return Error(DiagnosticCodes.TomlSyntax, fileLabel, message.Span, "Erro de sintaxe TOML: " + message.Message);

        return Error(DiagnosticCodes.DuplicateKey, fileLabel, message.Span,
            $"\"{match.Groups["key"].Value}\" já foi definido na linha {match.Groups["line"].Value}.");
    }

    static List<TomlEntry> ReadEntries(SyntaxList<KeyValueSyntax> items, string fileLabel,
        ICollection<PackageDiagnostic> diagnostics)
    {
        var entries = new List<TomlEntry>();
        foreach (KeyValueSyntax item in items)
        {
            string? key = KeyName(item.Key, fileLabel, diagnostics);
            if (key is not null) entries.Add(ToEntry(key, item.Value, item.Span.Start));
        }

        return entries;
    }

    static string? KeyName(KeySyntax? key, string fileLabel, ICollection<PackageDiagnostic> diagnostics)
    {
        if (key is null) return null;
        if (key.DotKeys.ChildrenCount > 0)
        {
            diagnostics.Add(Error(DiagnosticCodes.NotSupported, fileLabel, key.Span,
                "Chaves com ponto não são aceitas: use uma tabela [nome]."));
            return null;
        }

        return key.Key switch
        {
            BareKeySyntax bare => bare.Key?.Text,
            StringValueSyntax quoted => quoted.Value,
            _ => null,
        };
    }

    static TomlEntry ToEntry(string key, ValueSyntax? value, TextPosition at)
    {
        int line = at.Line + 1;
        int column = at.Column + 1;
        return value switch
        {
            StringValueSyntax s => new TomlEntry(key, TomlValueKind.String, s.Value, line, column),
            IntegerValueSyntax i => new TomlEntry(key, TomlValueKind.Integer, i.Value, line, column),
            FloatValueSyntax f => new TomlEntry(key, TomlValueKind.Float, f.Value, line, column),
            BooleanValueSyntax b => new TomlEntry(key, TomlValueKind.Boolean, b.Value, line, column),
            ArraySyntax a => new TomlEntry(key, TomlValueKind.Array, ArrayItems(a), line, column),
            _ => new TomlEntry(key, TomlValueKind.Other, null, line, column),
        };
    }

    static IReadOnlyList<TomlEntry> ArrayItems(ArraySyntax array)
    {
        var items = new List<TomlEntry>();
        foreach (ArrayItemSyntax item in array.Items)
            items.Add(ToEntry("", item.Value, item.Span.Start));
        return items;
    }

    static PackageDiagnostic Error(string code, string fileLabel, SourceSpan span, string message) =>
        new(code, DiagnosticSeverity.Error, fileLabel, span.Start.Line + 1, span.Start.Column + 1, message);
}
