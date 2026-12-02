using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Text;
using PBSLoaderCommonExtra.Core.Toml;

namespace PBSLoaderCommonExtra.Core.Manifest;

/// <summary>
/// Cada leitura registra a chave como conhecida, então <see cref="ReportUnknownKeys"/> só vale depois de todas as
/// leituras da seção.
/// </summary>
internal sealed class SectionReader
{
    readonly TomlSection _section;
    readonly string _fileLabel;
    readonly ICollection<PackageDiagnostic> _diagnostics;
    readonly List<string> _knownKeys = new();

    public SectionReader(TomlSection section, string fileLabel, ICollection<PackageDiagnostic> diagnostics)
    {
        _section = section;
        _fileLabel = fileLabel;
        _diagnostics = diagnostics;
    }

    string Where => _section.Name.Length == 0 ? "na raiz do arquivo" : $"em [{_section.Name}]";

    public string? String(string key, bool required)
    {
        TomlEntry? entry = Find(key, required);
        if (entry is null) return null;
        if (entry.Kind != TomlValueKind.String) return WrongType<string>(entry, "um texto entre aspas");

        string text = ((string)entry.Value!).Trim();
        if (text.Length > 0) return text;
        Report(DiagnosticCodes.InvalidValue, entry, $"\"{key}\" {Where} não pode ficar vazio.");
        return null;
    }

    public int? Integer(string key, bool required)
    {
        TomlEntry? entry = Find(key, required);
        if (entry is null) return null;
        if (entry.Kind != TomlValueKind.Integer) return WrongType<int?>(entry, "um número inteiro");

        long value = (long)entry.Value!;
        if (value is >= int.MinValue and <= int.MaxValue) return (int)value;
        Report(DiagnosticCodes.InvalidValue, entry, $"\"{key}\" {Where} está fora da faixa de um inteiro.");
        return null;
    }

    public int? Integer(string key, bool required, int min, int max, int? fallback = null)
    {
        TomlEntry? entry = Find(key, required);
        if (entry is null) return fallback;
        if (entry.Kind != TomlValueKind.Integer) return WrongType<int?>(entry, "um número inteiro");

        long value = (long)entry.Value!;
        if (value >= min && value <= max) return (int)value;
        Report(DiagnosticCodes.InvalidValue, entry, $"\"{key}\" {Where} vale {value}, fora da faixa de {min} a {max}.");
        return null;
    }

    public double? Number(string key, bool required, double min, double max, double? fallback = null)
    {
        TomlEntry? entry = Find(key, required);
        if (entry is null) return fallback;

        double value;
        if (entry.Kind == TomlValueKind.Integer) value = (long)entry.Value!;
        else if (entry.Kind == TomlValueKind.Float) value = (double)entry.Value!;
        else return WrongType<double?>(entry, "um número");

        if (value >= min && value <= max) return value;
        Report(DiagnosticCodes.InvalidValue, entry,
            $"\"{key}\" {Where} vale {Format(value)}, fora da faixa de {Format(min)} a {Format(max)}.");
        return null;
    }

    public T? Choice<T>(string key, bool required, IReadOnlyDictionary<string, T> options, T? fallback = default)
        where T : struct
    {
        TomlEntry? entry = Find(key, required);
        if (entry is null) return fallback;
        if (entry.Kind != TomlValueKind.String) return WrongType<T?>(entry, "um texto entre aspas");

        string text = ((string)entry.Value!).Trim();
        if (options.TryGetValue(text, out T value)) return value;

        string? closest = NameSuggester.FindClosest(text, options.Keys);
        Report(DiagnosticCodes.InvalidValue, entry,
            $"\"{key}\" {Where} não aceita \"{text}\". Valores aceitos: {string.Join(", ", options.Keys.Select(k => $"\"{k}\""))}.",
            closest is null ? null : $"Você quis dizer \"{closest}\"?");
        return null;
    }

    public bool? Bool(string key, bool required, bool? fallback = null)
    {
        TomlEntry? entry = Find(key, required);
        if (entry is null) return fallback;
        if (entry.Kind == TomlValueKind.Boolean) return (bool)entry.Value!;
        return WrongType<bool?>(entry, "true ou false");
    }

    public IReadOnlyList<string>? StringList(string key, bool required, int minCount, int maxCount)
    {
        TomlEntry? entry = Find(key, required);
        if (entry is null) return null;
        if (entry.Kind != TomlValueKind.Array) return WrongType<IReadOnlyList<string>>(entry, "uma lista de textos, como [\"a\", \"b\"]");

        var items = (IReadOnlyList<TomlEntry>)entry.Value!;
        if (items.Any(item => item.Kind != TomlValueKind.String || string.IsNullOrWhiteSpace((string?)item.Value)))
        {
            Report(DiagnosticCodes.WrongType, entry, $"\"{key}\" {Where} só aceita textos não vazios na lista.");
            return null;
        }

        return CheckCount(entry, items.Count, minCount, maxCount) ? items.Select(item => ((string)item.Value!).Trim()).ToList() : null;
    }

    /// <summary>Lista de números, como <c>[3.36, 1.91, 1.0]</c>, com quantidade e faixa de cada item conferidas.</summary>
    public IReadOnlyList<double>? NumberList(string key, bool required, int minCount, int maxCount, double min, double max)
    {
        TomlEntry? entry = Find(key, required);
        if (entry is null) return null;
        if (entry.Kind != TomlValueKind.Array) return WrongType<IReadOnlyList<double>>(entry, "uma lista de números, como [1.5, 2]");

        var items = (IReadOnlyList<TomlEntry>)entry.Value!;
        if (!CheckCount(entry, items.Count, minCount, maxCount)) return null;
        var numbers = new List<double>(items.Count);
        foreach (TomlEntry item in items)
        {
            if (AsNumber(item) is not { } value)
            {
                Report(DiagnosticCodes.WrongType, entry, $"\"{key}\" {Where} só aceita números na lista.");
                return null;
            }

            if (!InRange(entry, value, min, max)) return null;
            numbers.Add(value);
        }

        return numbers;
    }

    /// <summary>
    /// Lista de pares, como <c>[[600, 700], [1000, 1150]]</c>: o primeiro número de cada par fica em
    /// [<paramref name="minX"/>, <paramref name="maxX"/>] e o segundo em [<paramref name="minY"/>, <paramref name="maxY"/>].
    /// </summary>
    public IReadOnlyList<(double X, double Y)>? PairList(string key, bool required, int minCount, int maxCount,
        double minX, double maxX, double minY, double maxY)
    {
        TomlEntry? entry = Find(key, required);
        if (entry is null) return null;
        const string expected = "uma lista de pares, como [[600, 700], [1000, 1150]]";
        if (entry.Kind != TomlValueKind.Array) return WrongType<IReadOnlyList<(double, double)>>(entry, expected);

        var items = (IReadOnlyList<TomlEntry>)entry.Value!;
        if (!CheckCount(entry, items.Count, minCount, maxCount)) return null;
        var pairs = new List<(double, double)>(items.Count);
        foreach (TomlEntry item in items)
        {
            var pair = item.Kind == TomlValueKind.Array ? (IReadOnlyList<TomlEntry>)item.Value! : null;
            if (pair is not { Count: 2 } || AsNumber(pair[0]) is not { } x || AsNumber(pair[1]) is not { } y)
                return WrongType<IReadOnlyList<(double, double)>>(entry, expected);
            if (!InRange(entry, x, minX, maxX) || !InRange(entry, y, minY, maxY)) return null;
            pairs.Add((x, y));
        }

        return pairs;
    }

    static double? AsNumber(TomlEntry item) => item.Kind switch
    {
        TomlValueKind.Integer => (long)item.Value!,
        TomlValueKind.Float => (double)item.Value!,
        _ => null,
    };

    bool CheckCount(TomlEntry entry, int count, int minCount, int maxCount)
    {
        if (count >= minCount && count <= maxCount) return true;
        Report(DiagnosticCodes.InvalidValue, entry, $"\"{entry.Key}\" {Where} tem {count} item(ns); o aceito é de {minCount} a {maxCount}.");
        return false;
    }

    bool InRange(TomlEntry entry, double value, double min, double max)
    {
        if (value >= min && value <= max) return true;
        Report(DiagnosticCodes.InvalidValue, entry,
            $"\"{entry.Key}\" {Where} tem {Format(value)}, fora da faixa de {Format(min)} a {Format(max)}.");
        return false;
    }

    /// <summary>Marca <paramref name="key"/> como conhecida sem ler o valor (já tratada por outro diagnóstico).</summary>
    public void Ignore(string key) => _knownKeys.Add(key);

    public void ReportAt(string key, string code, string message)
    {
        TomlEntry? entry = _section.Entries.FirstOrDefault(e => e.Key == key);
        if (entry is null) ReportAtSection(code, message);
        else Report(code, entry, message);
    }

    public void ReportAtSection(string code, string message) =>
        _diagnostics.Add(new PackageDiagnostic(code, DiagnosticSeverity.Error, _fileLabel, _section.Line, _section.Column, message));

    public void ReportUnknownKeys()
    {
        foreach (TomlEntry entry in _section.Entries.Where(e => !_knownKeys.Contains(e.Key)))
        {
            string? closest = NameSuggester.FindClosest(entry.Key, _knownKeys);
            Report(DiagnosticCodes.UnknownKey, entry, $"Chave desconhecida \"{entry.Key}\" {Where}.",
                closest is null ? null : $"Você quis dizer \"{closest}\"?");
        }
    }

    TomlEntry? Find(string key, bool required)
    {
        _knownKeys.Add(key);
        TomlEntry? entry = _section.Entries.FirstOrDefault(e => e.Key == key);
        if (entry is null && required)
            ReportAtSection(DiagnosticCodes.MissingRequired, $"Falta \"{key}\" {Where}.");
        return entry;
    }

    T? WrongType<T>(TomlEntry entry, string expected)
    {
        Report(DiagnosticCodes.WrongType, entry, $"\"{entry.Key}\" {Where} precisa ser {expected}.");
        return default;
    }

    void Report(string code, TomlEntry entry, string message, string? suggestion = null) =>
        _diagnostics.Add(new PackageDiagnostic(code, DiagnosticSeverity.Error, _fileLabel, entry.Line, entry.Column, message, suggestion));

    // Com InvariantGlobalization ligado no host, só a cultura invariante existe; pedir pt-BR lançaria exceção.
    static string Format(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
