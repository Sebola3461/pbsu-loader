using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace PBSLoaderCommonInterface.Localization
{
    public sealed class TranslationRow
    {
        public string Key, Pt, EnAuthor, En, Es;
        public int Line;

        public string In(UiLanguage language)
        {
            string s = language switch
            {
                UiLanguage.Spanish => Es,
                UiLanguage.English => string.IsNullOrEmpty(En) ? EnAuthor : En,
                _ => Pt,
            };
            return string.IsNullOrEmpty(s) ? Pt : s;
        }
    }

    // Tabela de traduções em TSV: key, pt, en_author, en, es. "en_author" é a tradução que o próprio jogo
    // escreve quando está em en-US; ela serve para reconhecer o texto espelhado de uma tela nativa nos dois idiomas.
    public sealed class TranslationTable
    {
        public const string Header = "key\tpt\ten_author\ten\tes";
        const int Columns = 5;
        const string NativePrefix = "native.";
        static readonly Regex Placeholder = new(@"\{(\d+)\}", RegexOptions.Compiled);

        readonly Dictionary<string, TranslationRow> _byKey = new(StringComparer.Ordinal);
        readonly Dictionary<string, TranslationRow> _byNativeText = new(StringComparer.Ordinal);
        readonly List<TranslationRow> _rows = new();
        readonly List<string> _problems = new();
        readonly List<NativePattern> _nativePatterns = new();

        // Texto nativo com número que muda ("Map loaded in 1,99s"): casa pelo começo fixo e depois pelo regex.
        sealed class NativePattern
        {
            public string Prefix;
            public Regex Match;
            public TranslationRow Row;
        }

        public IReadOnlyList<TranslationRow> Rows => _rows;
        public IReadOnlyList<string> ParseProblems => _problems;

        public static TranslationTable Parse(string tsv)
        {
            var table = new TranslationTable();
            var lines = (tsv ?? "").Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.Length == 0 || line[0] == '#' || line == Header) continue;
                var cells = line.Split('\t');
                if (cells.Length != Columns)
                {
                    table._problems.Add($"linha {i + 1}: {cells.Length} colunas, esperado {Columns}");
                    continue;
                }
                table.Add(new TranslationRow
                {
                    Key = cells[0].Trim(),
                    Pt = Unescape(cells[1]),
                    EnAuthor = Unescape(cells[2]),
                    En = Unescape(cells[3]),
                    Es = Unescape(cells[4]),
                    Line = i + 1,
                });
            }
            return table;
        }

        void Add(TranslationRow row)
        {
            _rows.Add(row);
            if (!_byKey.ContainsKey(row.Key)) _byKey[row.Key] = row;
            IndexNative(row.Pt, row);
            IndexNative(row.EnAuthor, row);
        }

        void IndexNative(string text, TranslationRow row)
        {
            var k = NormalizeNative(text);
            if (k.Length == 0) return;
            if (row.Key.StartsWith(NativePrefix, StringComparison.Ordinal) && Placeholder.IsMatch(k))
            {
                var prefix = k.Substring(0, Placeholder.Match(k).Index);
                if (prefix.Length > 0) _nativePatterns.Add(new NativePattern { Prefix = prefix, Match = BuildPattern(k), Row = row });
                return;
            }
            if (!_byNativeText.ContainsKey(k)) _byNativeText[k] = row;
        }

        static Regex BuildPattern(string text)
        {
            var pattern = new System.Text.StringBuilder("^");
            int last = 0;
            foreach (Match m in Placeholder.Matches(text))
            {
                pattern.Append(Regex.Escape(text.Substring(last, m.Index - last)));
                pattern.Append("(?<p").Append(m.Groups[1].Value).Append(">.+?)");
                last = m.Index + m.Length;
            }
            pattern.Append(Regex.Escape(text.Substring(last))).Append('$');
            return new Regex(pattern.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant);
        }

        public bool Contains(string key) => key != null && _byKey.ContainsKey(key);

        // Chave ausente devolve a própria chave: fica visível na tela e é fácil de achar.
        public string Get(string key, UiLanguage language) =>
            key != null && _byKey.TryGetValue(key, out var row) ? row.In(language) : key;

        // Texto que veio de um controle nativo. Sem correspondência, sai como chegou.
        public string TranslateNative(string text, UiLanguage language)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var k = NormalizeNative(text);
            if (_byNativeText.TryGetValue(k, out var row)) return row.In(language);
            foreach (var p in _nativePatterns)
            {
                if (!k.StartsWith(p.Prefix, StringComparison.Ordinal)) continue;
                var m = p.Match.Match(k);
                if (m.Success) return Fill(p.Row.In(language), m);
            }
            return text;
        }

        static string Fill(string template, Match values) =>
            Placeholder.Replace(template, ph => values.Groups["p" + ph.Groups[1].Value] is { Success: true } g ? g.Value : ph.Value);

        static string NormalizeNative(string text) => (text ?? "").Trim();

        // Problemas que impedem publicar a tabela: chave repetida, coluna vazia, texto nativo com duas traduções.
        public List<string> Validate()
        {
            var problems = new List<string>(_problems);
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            var nativeOwner = new Dictionary<string, TranslationRow>(StringComparer.Ordinal);
            foreach (var row in _rows)
            {
                string where = $"linha {row.Line} ({row.Key})";
                if (row.Key.Length == 0) problems.Add($"linha {row.Line}: chave vazia");
                else if (!seenKeys.Add(row.Key)) problems.Add($"{where}: chave repetida");
                if (string.IsNullOrWhiteSpace(row.Pt)) problems.Add($"{where}: falta pt");
                if (string.IsNullOrWhiteSpace(row.En) && string.IsNullOrWhiteSpace(row.EnAuthor)) problems.Add($"{where}: falta en");
                if (string.IsNullOrWhiteSpace(row.Es)) problems.Add($"{where}: falta es");
                CheckNative(row.Pt, row, nativeOwner, problems);
                CheckNative(row.EnAuthor, row, nativeOwner, problems);
                if (row.Key.StartsWith(NativePrefix, StringComparison.Ordinal)) CheckNativePattern(row, where, problems);
            }
            return problems;
        }

        // Regra com lacuna precisa de começo fixo (é ele que evita rodar o regex em todo texto) e dos mesmos {n} nos
        // três idiomas, senão um número some ou aparece "{1}" na tela.
        static void CheckNativePattern(TranslationRow row, string where, List<string> problems)
        {
            var source = string.IsNullOrEmpty(row.EnAuthor) ? row.Pt : row.EnAuthor;
            if (!Placeholder.IsMatch(source ?? "")) return;
            if (Placeholder.Match(NormalizeNative(source)).Index == 0) problems.Add($"{where}: regra nativa começa com lacuna");
            var expected = PlaceholderSet(source);
            foreach (var language in new[] { UiLanguage.Portuguese, UiLanguage.English, UiLanguage.Spanish })
                if (PlaceholderSet(row.In(language)) != expected)
                    problems.Add($"{where}: lacunas de {language} diferentes de \"{source}\"");
        }

        static string PlaceholderSet(string text)
        {
            var found = new SortedSet<int>();
            foreach (Match m in Placeholder.Matches(text ?? "")) found.Add(int.Parse(m.Groups[1].Value));
            return string.Join(",", found);
        }

        static void CheckNative(string text, TranslationRow row, Dictionary<string, TranslationRow> owner, List<string> problems)
        {
            var k = NormalizeNative(text);
            if (k.Length == 0) return;
            if (!owner.TryGetValue(k, out var first)) { owner[k] = row; return; }
            if (first == row) return;
            if (first.In(UiLanguage.English) != row.In(UiLanguage.English) || first.In(UiLanguage.Spanish) != row.In(UiLanguage.Spanish))
                problems.Add($"linha {row.Line} ({row.Key}): \"{k}\" já traduzido de outro jeito na linha {first.Line} ({first.Key})");
        }

        public static string Unescape(string cell)
        {
            if (string.IsNullOrEmpty(cell) || cell.IndexOf('\\') < 0) return cell ?? "";
            var sb = new System.Text.StringBuilder(cell.Length);
            for (int i = 0; i < cell.Length; i++)
            {
                char c = cell[i];
                if (c != '\\' || i + 1 == cell.Length) { sb.Append(c); continue; }
                char n = cell[++i];
                sb.Append(n switch { 'n' => '\n', 't' => '\t', '\\' => '\\', _ => n });
            }
            return sb.ToString();
        }
    }
}
