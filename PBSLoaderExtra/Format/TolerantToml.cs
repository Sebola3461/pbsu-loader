using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Syntax;

namespace Extra.Format
{
    internal sealed class TomlEntry
    {
        internal string Key;
        internal object Value;   // string, long, double, bool, double[] (Vector3), string[], double[][] (pares)
        internal int Line;
    }

    internal sealed class TomlSection
    {
        internal string Name;    // "" = raiz
        // Partes da chave: ["Material.001"] tem uma parte (com ponto); [portas.dianteira] tem duas.
        internal string[] Parts = System.Array.Empty<string>();
        internal int Line;
        internal bool Disabled;  // erro dentro dela: nenhuma chave vale
        internal readonly Dictionary<string, TomlEntry> Entries = new(StringComparer.Ordinal);
    }

    /// <summary>Resultado da carga: seções válidas, diagnósticos e acesso tipado com os padrões do esquema.</summary>
    internal sealed class TomlDocument
    {
        internal string File;
        internal FileSchema Schema;
        internal readonly Dictionary<string, TomlSection> Sections = new(StringComparer.Ordinal);
        internal readonly DiagnosticList Diagnostics = new();

        internal bool SectionUsable(string name) => !Sections.TryGetValue(name, out var s) || !s.Disabled;
        internal bool Has(string section, string key) => Sections.TryGetValue(section, out var s) && !s.Disabled && s.Entries.ContainsKey(key);
        internal IEnumerable<string> Children(string prefix) =>
            Sections.Keys.Where(k => k.StartsWith(prefix + ".", StringComparison.Ordinal) && !Sections[k].Disabled).OrderBy(k => k, StringComparer.Ordinal);

        object Raw(string section, string key)
        {
            if (Sections.TryGetValue(section, out var s) && !s.Disabled && s.Entries.TryGetValue(key, out var e)) return e.Value;
            return Schema.Find(s?.Parts ?? TolerantToml.SplitName(section))?.Key(key)?.Default;
        }

        internal string Text(string section, string key) => Raw(section, key) as string;
        internal double? Number(string section, string key) => Raw(section, key) switch { double d => d, long l => l, _ => null };
        internal long? Integer(string section, string key) => Raw(section, key) switch { long l => l, _ => null };
        internal bool Bool(string section, string key) => Raw(section, key) is bool b && b;
        internal double[] Vector(string section, string key) => Raw(section, key) as double[];
        internal string[] TextList(string section, string key) => Raw(section, key) as string[] ?? System.Array.Empty<string>();
        internal double[][] Points(string section, string key) => Raw(section, key) as double[][];
        internal int LineOf(string section, string key) =>
            Sections.TryGetValue(section, out var s) ? (s.Entries.TryGetValue(key, out var e) ? e.Line : s.Line) : 0;
    }

    /// <summary>
    /// Carregador tolerante (DESENHO 4.4): erro com arquivo, linha e sugestão em português; chave desconhecida vira
    /// aviso com a sugestão mais próxima; uma seção com erro fica desligada e o resto do arquivo vale.
    /// </summary>
    internal static class TolerantToml
    {
        internal static TomlDocument Load(string text, string fileName, FileSchema schema)
        {
            var doc = new TomlDocument { File = fileName, Schema = schema };
            var lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
            DocumentSyntax syntax;
            try { syntax = Toml.Parse(text ?? "", fileName); }
            catch (Exception e)
            {
                doc.Diagnostics.Error(fileName, 0, "não foi possível ler o arquivo: " + e.Message);
                return doc;
            }

            // Cabeçalhos de seção vêm do texto: com erro de sintaxe, a árvore do Tomlyn pode perder a seção inteira.
            var headers = ScanHeaders(lines);
            doc.Sections[""] = new TomlSection { Name = "", Line = 1 };
            foreach (var (name, parts, line) in headers)
                if (!doc.Sections.ContainsKey(name)) doc.Sections[name] = new TomlSection { Name = name, Parts = parts, Line = line };
                else doc.Diagnostics.Error(fileName, line, $"a seção [{name}] aparece duas vezes", "Junte as chaves numa seção só.");

            var errorLines = new HashSet<int>();
            foreach (var d in syntax.Diagnostics)
            {
                if (d.Kind != DiagnosticMessageKind.Error) continue;
                int line = d.Span.Start.Line + 1;
                // O Tomlyn costuma dar mais de um erro para o mesmo defeito; um por linha basta.
                if (!errorLines.Add(line)) continue;
                var section = SectionAt(headers, line);
                if (doc.Sections.TryGetValue(section, out var s)) s.Disabled = true;
                var (msg, hint) = Translate(lines, line, d.Message, schema.Find(s?.Parts ?? SplitName(section)));
                doc.Diagnostics.Error(fileName, line, msg, hint + SectionOffNote(section));
            }

            if (syntax.Tables.Any(t => t is TableArraySyntax))
                foreach (var t in syntax.Tables.OfType<TableArraySyntax>())
                    doc.Diagnostics.Error(fileName, t.Span.Start.Line + 1, "[[tabela em array]] não é aceito no Extra",
                        "Use uma seção com nome, como [portas.dianteira].");

            Collect(doc, "", syntax.KeyValues, errorLines);
            foreach (var t in syntax.Tables.OfType<TableSyntax>())
            {
                var parts = KeyParts(t.Name);
                if (parts == null) continue;
                var name = string.Join(".", parts);
                if (!doc.Sections.ContainsKey(name)) doc.Sections[name] = new TomlSection { Name = name, Parts = parts, Line = t.Span.Start.Line + 1 };
                Collect(doc, name, t.Items, errorLines);
            }

            Validate(doc, schema);
            return doc;
        }

        static string SectionOffNote(string section) => section.Length == 0 ? "" : $" A seção [{section}] ficou desligada.";

        static readonly Regex HeaderRx = new(@"^\s*\[\s*([^\[\]]+?)\s*\]\s*(#.*)?$", RegexOptions.Compiled);

        static List<(string, string[], int)> ScanHeaders(string[] lines)
        {
            var r = new List<(string, string[], int)>();
            for (int i = 0; i < lines.Length; i++)
            {
                var m = HeaderRx.Match(lines[i]);
                if (!m.Success) continue;
                var parts = HeaderParts(m.Groups[1].Value);
                r.Add((string.Join(".", parts), parts, i + 1));
            }
            return r;
        }

        // Chave de cabeçalho como no TOML: ponto separa partes só fora de aspas, e o texto entre aspas fica como está
        // (nomes de material do Blender têm espaço e ponto: ["Material.001"]).
        static string[] HeaderParts(string raw)
        {
            var parts = new List<string>();
            var cur = new System.Text.StringBuilder();
            char quote = '\0';
            bool quoted = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (quote != '\0')
                {
                    if (c == quote) { quote = '\0'; continue; }
                    if (quote == '"' && c == '\\' && i + 1 < raw.Length) { cur.Append(raw[++i]); continue; }
                    cur.Append(c);
                    continue;
                }
                if (c == '"' || c == '\'') { quote = c; quoted = true; continue; }
                if (c == '.') { parts.Add(quoted ? cur.ToString() : cur.ToString().Trim()); cur.Clear(); quoted = false; continue; }
                if (!char.IsWhiteSpace(c)) cur.Append(c);
            }
            parts.Add(quoted ? cur.ToString() : cur.ToString().Trim());
            return parts.ToArray();
        }

        /// <summary>Nome de seção escrito no código (sem aspas): as partes são separadas por ponto.</summary>
        internal static string[] SplitName(string name) => string.IsNullOrEmpty(name) ? System.Array.Empty<string>() : name.Split('.');

        static string SectionAt(List<(string, string[], int)> headers, int line)
        {
            string s = "";
            foreach (var (name, _, l) in headers) { if (l <= line) s = name; else break; }
            return s;
        }

        static readonly Regex BareValueRx = new(@"^\s*([A-Za-z0-9_\-""\.]+)\s*=\s*([^""'\[\{#\s][^#]*?)\s*(#.*)?$", RegexOptions.Compiled);

        // O Tomlyn fala em inglês e em termos de token; o criador precisa saber o que mudar na linha.
        static (string, string) Translate(string[] lines, int line, string original, SectionSchema section)
        {
            var text = line >= 1 && line <= lines.Length ? lines[line - 1] : "";
            var trimmed = text.Trim();
            if (trimmed.StartsWith("[", StringComparison.Ordinal) && !trimmed.Contains(']'))
                return ("falta \"]\" no nome da seção", "Feche o colchete: [nome].");
            if (Regex.IsMatch(trimmed, "^[^=]+=\\s*\"[^\"]*$"))
                return ("texto sem aspas de fechamento", "Feche as aspas no fim do valor.");
            var m = BareValueRx.Match(text);
            if (m.Success)
            {
                var v = m.Groups[2].Value.Trim();
                if (Regex.IsMatch(v, @"^-?\d+,\d+$"))
                    return ($"\"{v}\" usa vírgula decimal", $"Use ponto: {v.Replace(',', '.')}.");
                if (v is "verdadeiro" or "sim") return ($"\"{v}\" não é um valor lógico", "Use true.");
                if (v is "falso" or "nao" or "não") return ($"\"{v}\" não é um valor lógico", "Use false.");
                if (!Regex.IsMatch(v, @"^[-+]?[\d.]+([eE][-+]?\d+)?$") && v != "true" && v != "false")
                {
                    // Só sugere aspas quando a chave espera texto; numa chave numérica o valor é que está errado.
                    var key = section?.Key(m.Groups[1].Value.Trim('"'));
                    if (key != null && key.Kind is ValueKind.Integer or ValueKind.Number)
                        return ($"\"{v}\" não é um número", $"Exemplo: {key.Name} = {(key.Default is IFormattable f ? f.ToString(null, CultureInfo.InvariantCulture) : "1")}.");
                    if (key != null && key.Kind == ValueKind.Boolean)
                        return ($"\"{v}\" não é true nem false", $"Escreva {key.Name} = true ou {key.Name} = false.");
                    return ($"\"{v}\" precisa de aspas", $"Escreva {m.Groups[1].Value} = \"{v}\".");
                }
            }
            if (trimmed.Length > 0 && !trimmed.StartsWith("#", StringComparison.Ordinal) && !trimmed.StartsWith("[", StringComparison.Ordinal) && !trimmed.Contains('='))
                return ("falta \"=\" entre a chave e o valor", "Escreva chave = valor.");
            return ("erro de sintaxe TOML (" + original + ")", "Confira aspas, colchetes e o sinal de igual nesta linha.");
        }

        static void Collect(TomlDocument doc, string section, SyntaxList<KeyValueSyntax> items, HashSet<int> errorLines)
        {
            if (!doc.Sections.TryGetValue(section, out var s)) doc.Sections[section] = s = new TomlSection { Name = section, Line = 0 };
            if (items == null) return;
            foreach (var kv in items)
            {
                if (kv?.Key == null) continue;
                int line = kv.Span.Start.Line + 1;
                if (errorLines.Contains(line)) continue;
                if (kv.Key.DotKeys != null && kv.Key.DotKeys.ChildrenCount > 0)
                {
                    doc.Diagnostics.Error(doc.File, line, $"chave com ponto \"{KeyText(kv.Key)}\" não é aceita",
                        "Use uma seção: [secao.nome] e a chave embaixo.");
                    continue;
                }
                var key = KeyText(kv.Key);
                if (key == null) continue;
                if (s.Entries.ContainsKey(key))
                {
                    doc.Diagnostics.Error(doc.File, line, $"a chave \"{key}\" aparece duas vezes em [{section}]", "Vale a primeira; apague a outra.");
                    continue;
                }
                var value = Convert(kv.Value, out var problem);
                if (problem != null) { doc.Diagnostics.Error(doc.File, line, $"\"{key}\": {problem}"); continue; }
                s.Entries[key] = new TomlEntry { Key = key, Value = value, Line = line };
            }
        }

        static object Convert(ValueSyntax v, out string problem)
        {
            problem = null;
            switch (v)
            {
                case StringValueSyntax sv: return sv.Value;
                case IntegerValueSyntax iv: return iv.Value;
                case FloatValueSyntax fv: return fv.Value;
                case BooleanValueSyntax bv: return bv.Value;
                case ArraySyntax av:
                    var items = av.Items?.Select(i => i.Value).ToList() ?? new List<ValueSyntax>();
                    if (items.Count > 0 && items.All(i => i is StringValueSyntax))
                        return items.Select(i => ((StringValueSyntax)i).Value).ToArray();
                    if (items.Count > 0 && items.All(i => i is ArraySyntax))
                    {
                        var rows = new List<double[]>();
                        foreach (var row in items)
                        {
                            if (Convert(row, out problem) is not double[] r) { problem ??= "lista de pares precisa só de números"; return null; }
                            rows.Add(r);
                        }
                        return rows.ToArray();
                    }
                    var nums = new List<double>();
                    foreach (var i in items)
                    {
                        if (i is IntegerValueSyntax ii) nums.Add(ii.Value);
                        else if (i is FloatValueSyntax ff) nums.Add(ff.Value);
                        else { problem = "lista mistura textos e números"; return null; }
                    }
                    return nums.ToArray();
                case null: problem = "sem valor"; return null;
                default: problem = "tipo de valor não aceito (use texto, número, true/false ou [x, y, z])"; return null;
            }
        }

        internal static string KeyText(KeySyntax key) => KeyParts(key) is string[] p ? string.Join(".", p) : null;

        static string[] KeyParts(KeySyntax key)
        {
            if (key?.Key == null) return null;
            var parts = new List<string> { Part(key.Key) };
            if (key.DotKeys != null) foreach (var d in key.DotKeys) parts.Add(Part(d.Key));
            return parts.ToArray();
        }

        static string Part(BareKeyOrStringValueSyntax k) => k switch
        {
            BareKeySyntax b => b.Key?.Text ?? b.ToString().Trim(),
            StringValueSyntax s => s.Value,
            _ => k?.ToString().Trim(),
        };

        static void Validate(TomlDocument doc, FileSchema schema)
        {
            foreach (var s in doc.Sections.Values.ToList())
            {
                var ss = schema.Find(s.Parts);
                if (ss == null)
                {
                    if (s.Name.Length == 0) continue;
                    var known = schema.Sections.Select(x => x.IsPattern ? x.Prefix + "nome" : x.Name).Where(x => x.Length > 0);
                    doc.Diagnostics.Warning(doc.File, s.Line, $"a seção [{s.Name}] não existe e foi ignorada.", Suggest(s.Name, known));
                    s.Disabled = true;
                    continue;
                }
                if (ss.IsPattern && ss.AllowedChildren != null)
                {
                    var child = s.Parts.Length > 1 ? s.Parts[1] : "";
                    if (!ss.AllowedChildren.Contains(child))
                    {
                        doc.Diagnostics.Warning(doc.File, s.Line, $"a seção [{s.Name}] não existe e foi ignorada.", Suggest(child, ss.AllowedChildren.Select(c => ss.Prefix + c)));
                        s.Disabled = true;
                        continue;
                    }
                }
                if (s.Disabled) continue;
                if (ss.AnyKeys)
                {
                    foreach (var e in s.Entries.Values.Where(e => e.Value is not string).ToList())
                    {
                        doc.Diagnostics.Error(doc.File, e.Line, $"\"{e.Key}\" precisa ser texto", $"Escreva \"{e.Key}\" = \"1.0\".");
                        s.Entries.Remove(e.Key);
                    }
                    continue;
                }
                foreach (var e in s.Entries.Values.ToList())
                {
                    var ks = ss.Key(e.Key);
                    if (ks == null)
                    {
                        doc.Diagnostics.Warning(doc.File, e.Line, $"\"{e.Key}\" não existe em [{SectionLabel(s.Name)}] e foi ignorada.", Suggest(e.Key, ss.Keys.Select(k => k.Name)));
                        s.Entries.Remove(e.Key);
                        continue;
                    }
                    var err = CheckValue(ks, e);
                    if (err == null) continue;
                    doc.Diagnostics.Error(doc.File, e.Line, $"\"{e.Key}\": {err.Value.Item1}", err.Value.Item2 + (ks.Default != null ? $" Usando o padrão ({Show(ks.Default)})." : ""));
                    s.Entries.Remove(e.Key);
                }
                foreach (var ks in ss.Keys.Where(k => k.Required && !s.Entries.ContainsKey(k.Name)))
                    doc.Diagnostics.Error(doc.File, s.Line, $"falta \"{ks.Name}\" em [{SectionLabel(s.Name)}]", "Ela é obrigatória: " + ks.Description + ".");
            }
            foreach (var ss in schema.Sections.Where(x => !x.IsPattern && x.Keys.Any(k => k.Required)))
                if (!doc.Sections.ContainsKey(ss.Name))
                    foreach (var ks in ss.Keys.Where(k => k.Required))
                        doc.Diagnostics.Error(doc.File, 0, $"falta \"{ks.Name}\"" + (ss.Name.Length > 0 ? $" em [{ss.Name}]" : ""), "Ela é obrigatória: " + ks.Description + ".");
        }

        static string SectionLabel(string s) => s.Length == 0 ? "raiz" : s;

        static (string, string)? CheckValue(KeySchema ks, TomlEntry e)
        {
            switch (ks.Kind)
            {
                case ValueKind.Text:
                    return e.Value is string ? null : ("precisa ser texto", $"Ponha entre aspas: {ks.Name} = \"{Show(e.Value)}\".");
                case ValueKind.Choice:
                    if (e.Value is not string c) return ("precisa ser texto", $"Opções: {string.Join(", ", ks.Choices)}.");
                    if (ks.Choices.Contains(c)) return null;
                    var near = Nearest(c, ks.Choices);
                    return ($"\"{c}\" não é uma opção", (near != null ? $"Você quis dizer \"{near}\"? " : "") + $"Opções: {string.Join(", ", ks.Choices)}.");
                case ValueKind.Boolean:
                    return e.Value is bool ? null : ("precisa ser true ou false", "Sem aspas: true ou false.");
                case ValueKind.Integer:
                    if (e.Value is not long l) return ("precisa ser um número inteiro", "Exemplo: 2.");
                    return Range(ks, l);
                case ValueKind.Number:
                    if (e.Value is long li) { e.Value = (double)li; }
                    if (e.Value is not double d) return ("precisa ser um número", "Exemplo: 1.5 (com ponto).");
                    return Range(ks, d);
                case ValueKind.Vector3:
                    return e.Value is double[] v && v.Length == 3 ? null : ("precisa ser [x, y, z]", "Exemplo: [0.0, 1.8, 4.2].");
                case ValueKind.TextList:
                    return e.Value is string[] ? null : ("precisa ser uma lista de textos", "Exemplo: [\"logos.png\", \"sujeira.png\"].");
                case ValueKind.PointList:
                    return e.Value is double[][] p && p.Length >= 2 && p.All(x => x.Length == 2) ? null
                        : ("precisa ser uma lista de pares [entrada, saída], com dois pares ou mais", "Exemplo: [[0, -135], [120, 135]].");
            }
            return null;
        }

        static (string, string)? Range(KeySchema ks, double v)
        {
            if (ks.Min.HasValue && v < ks.Min) return ($"{v.ToString(CultureInfo.InvariantCulture)} é menor que o mínimo ({ks.Min.Value.ToString(CultureInfo.InvariantCulture)})", "");
            if (ks.Max.HasValue && v > ks.Max) return ($"{v.ToString(CultureInfo.InvariantCulture)} é maior que o máximo ({ks.Max.Value.ToString(CultureInfo.InvariantCulture)})", "");
            return null;
        }

        static string Show(object o) => o switch
        {
            double d => d.ToString(CultureInfo.InvariantCulture),
            bool b => b ? "true" : "false",
            double[] a => "[" + string.Join(", ", a.Select(x => x.ToString(CultureInfo.InvariantCulture))) + "]",
            _ => o?.ToString() ?? "",
        };

        internal static string Suggest(string wrong, IEnumerable<string> candidates)
        {
            var n = Nearest(wrong, candidates);
            return n == null ? null : $"Você quis dizer \"{n}\"?";
        }

        // Distância maior que um terço do nome já é chute, não erro de digitação.
        const int TypoFraction = 3, MinTypoDistance = 2;

        internal static string Nearest(string wrong, IEnumerable<string> candidates)
        {
            string best = null; int bestD = int.MaxValue;
            foreach (var c in candidates)
            {
                int d = Distance(wrong.ToLowerInvariant(), c.ToLowerInvariant());
                if (d < bestD) { bestD = d; best = c; }
            }
            return best != null && bestD <= Math.Max(MinTypoDistance, best.Length / TypoFraction) ? best : null;
        }

        internal static int Distance(string a, string b)
        {
            var prev = new int[b.Length + 1];
            var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++)
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                (prev, cur) = (cur, prev);
            }
            return prev[b.Length];
        }
    }
}
