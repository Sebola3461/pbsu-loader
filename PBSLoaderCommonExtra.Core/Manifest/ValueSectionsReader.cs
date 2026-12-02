using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonExtra.Core.State.Expressions;
using PBSLoaderCommonExtra.Core.Toml;

namespace PBSLoaderCommonExtra.Core.Manifest;

/// <summary>Lê as seções <c>[[estado]]</c> e <c>[[parametro]]</c> do <c>pacote.toml</c>.</summary>
internal static class ValueSectionsReader
{
    public static List<ValueDefinition> Read(TomlDocument document, string stateName, string parameterName, Regex namePattern,
        ICollection<PackageDiagnostic> diagnostics)
    {
        var values = new List<ValueDefinition>();
        HashSet<string> taken = BuiltInValues.Game.Concat(BuiltInValues.Extra).Select(v => v.Name).ToHashSet(StringComparer.Ordinal);
        foreach (TomlSection section in document.Sections.Where(s => s.IsArrayItem && (s.Name == stateName || s.Name == parameterName)))
        {
            var reader = new SectionReader(section, PackageManifestReader.FileName, diagnostics);
            ValueDefinition? value = section.Name == stateName ? ReadState(reader) : ReadParameter(reader);
            reader.ReportUnknownKeys();
            if (value is null || !CheckName(value.Name, namePattern, taken, reader)) continue;
            taken.Add(value.Name);
            values.Add(value);
        }

        return values;
    }

    static ValueDefinition? ReadState(SectionReader reader)
    {
        string? name = reader.String("nome", required: true);
        bool? initial = reader.Bool("inicial", required: false, fallback: false);
        bool? persist = reader.Bool("salvar", required: false, fallback: false);
        if (name is null || initial is null || persist is null) return null;
        return ValueDefinition.Flag(name, ValueOrigin.Package, initial.Value, persist.Value);
    }

    static ValueDefinition? ReadParameter(SectionReader reader)
    {
        string? name = reader.String("nome", required: true);
        string unit = reader.String("unidade", required: false) ?? "";
        double? minimum = reader.Number("minimo", required: false, double.MinValue, double.MaxValue, double.NegativeInfinity);
        double? maximum = reader.Number("maximo", required: false, double.MinValue, double.MaxValue, double.PositiveInfinity);
        double? initial = reader.Number("inicial", required: false, double.MinValue, double.MaxValue, double.NaN);
        bool? persist = reader.Bool("salvar", required: false, fallback: false);
        if (name is null || minimum is null || maximum is null || initial is null || persist is null) return null;

        if (minimum > maximum)
        {
            reader.ReportAt("minimo", DiagnosticCodes.InvalidValue, $"\"minimo\" de \"{name}\" é maior que \"maximo\".");
            return null;
        }

        if (double.IsNaN(initial.Value)) initial = Math.Clamp(0, minimum.Value, maximum.Value);
        else if (initial < minimum || initial > maximum)
        {
            reader.ReportAt("inicial", DiagnosticCodes.InvalidValue, $"\"inicial\" de \"{name}\" fica fora da faixa de \"minimo\" a \"maximo\".");
            return null;
        }

        return ValueDefinition.Number(name, ValueOrigin.Package, unit, initial.Value, minimum.Value, maximum.Value, persist.Value);
    }

    static bool CheckName(string name, Regex pattern, HashSet<string> taken, SectionReader reader)
    {
        (string Code, string Problem)? error =
            !pattern.IsMatch(name) ? (DiagnosticCodes.InvalidValue, "precisa ser em minúsculas, sem acento, com partes separadas por ponto (ex.: \"luz.salao\")")
            : ExpressionLexer.IsKeyword(name) ? (DiagnosticCodes.InvalidValue, "é palavra das expressões (e, ou, nao, verdadeiro, falso)")
            : name.StartsWith(BuiltInValues.GamePrefix, StringComparison.Ordinal) ? (DiagnosticCodes.InvalidValue, "não pode começar com \"jogo.\", que é dos valores do jogo")
            : taken.Contains(name) ? (DiagnosticCodes.DuplicateKey, "já existe (no pacote ou entre os valores do Extra)")
            : null;
        if (error is null) return true;
        reader.ReportAt("nome", error.Value.Code, $"O nome \"{name}\" {error.Value.Problem}.");
        return false;
    }
}
