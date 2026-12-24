using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PBSLoaderCommonInterface.Localization;
using Xunit;

namespace PBSLoaderCommonInterface.Tests.Localization
{
    // A tabela que vai dentro da DLL e o código das telas que a usam.
    public class ShippedTableTests
    {
        static readonly string[] ScreenProjects = { "PBSLoaderCommonInterface", "PBSLoaderCommonMultiplayer", "PBSLoaderCommonFailuresSimulation" };
        static readonly Regex KeyUse = new(@"UiText\.(?:Get|Format)\(\s*""([^""]+)""\s*[,)]", RegexOptions.Compiled);
        static readonly Regex FormatUse = new(@"UiText\.Format\(\s*""([^""]+)""", RegexOptions.Compiled);
        static readonly Regex GetUse = new(@"UiText\.Get\(\s*""([^""]+)""\s*\)", RegexOptions.Compiled);
        static readonly Regex Placeholder = new(@"\{(\d+)(?:[:,][^}]*)?\}", RegexOptions.Compiled);
        static readonly UiLanguage[] Languages = { UiLanguage.Portuguese, UiLanguage.Spanish, UiLanguage.English };

        static TranslationTable Shipped() =>
            TranslationTable.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "strings.tsv")));

        static string RepositoryRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PbsuLoader.sln"))) dir = dir.Parent;
            Assert.NotNull(dir);
            return dir.FullName;
        }

        [Fact]
        public void ShippedTable_HasNoProblems()
        {
            var problems = Shipped().Validate();

            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }

        static (string name, string text)[] ScreenSources()
        {
            var root = RepositoryRoot();
            return ScreenProjects
                .SelectMany(p => Directory.EnumerateFiles(Path.Combine(root, p), "*.cs", SearchOption.AllDirectories))
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                         && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                .Select(f => (Path.GetFileName(f), File.ReadAllText(f)))
                .ToArray();
        }

        // Quantos {n} o texto pede: o maior índice mais um.
        static int PlaceholdersNeeded(string text) =>
            Placeholder.Matches(text ?? "").Select(m => int.Parse(m.Groups[1].Value) + 1).DefaultIfEmpty(0).Max();

        // Argumentos depois da chave, contando só vírgulas do nível de fora e pulando as de dentro de strings.
        static int ArgumentsAfterKey(string text, int start)
        {
            int depth = 1, args = 0;
            bool inString = false;
            for (int i = start; depth > 0 && i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (c == '\\') i++;
                    else if (c == '"') inString = false;
                }
                else if (c == '"') inString = true;
                else if (c is '(' or '[' or '{') depth++;
                else if (c is ')' or ']' or '}') depth--;
                else if (c == ',' && depth == 1) args++;
            }
            return args;
        }

        [Fact]
        public void EveryFormatCall_PassesOneArgumentPerPlaceholder()
        {
            var table = Shipped();
            var wrong = ScreenSources()
                .SelectMany(src => FormatUse.Matches(src.text).Select(m => (src.name, key: m.Groups[1].Value, args: ArgumentsAfterKey(src.text, m.Index + m.Length))))
                .Where(u => table.Contains(u.key))
                .SelectMany(u => Languages
                    .Where(l => PlaceholdersNeeded(table.Get(u.key, l)) != u.args)
                    .Select(l => $"{u.name}: {u.key} recebe {u.args}, {l} pede {PlaceholdersNeeded(table.Get(u.key, l))}"))
                .Distinct()
                .ToList();

            Assert.True(wrong.Count == 0, "Format com argumentos errados:\n" + string.Join("\n", wrong));
        }

        [Fact]
        public void KeysReadWithGet_HaveNoPlaceholders()
        {
            var table = Shipped();
            var wrong = ScreenSources()
                .SelectMany(src => GetUse.Matches(src.text).Select(m => (src.name, key: m.Groups[1].Value)))
                .Where(u => table.Contains(u.key) && Languages.Any(l => PlaceholdersNeeded(table.Get(u.key, l)) > 0))
                .Select(u => $"{u.name}: {u.key}")
                .Distinct()
                .ToList();

            Assert.True(wrong.Count == 0, "Get em texto com {n}:\n" + string.Join("\n", wrong));
        }

        [Theory]
        [InlineData("sem marcador", 0)]
        [InlineData("{0} e {1}", 2)]
        [InlineData("{1} antes de {0}", 2)]
        [InlineData("{0:0}%", 1)]
        public void PlaceholdersNeeded_CountsHighestIndex(string text, int expected) =>
            Assert.Equal(expected, PlaceholdersNeeded(text));

        [Theory]
        [InlineData("\"k\")", 0)]
        [InlineData("\"k\", a, b)", 2)]
        [InlineData("\"k\", F(a, b), \"x, y\")", 2)]
        [InlineData("\"k\", c ? $\" ({F(s)})\" : \"\", n[1, 2])", 2)]
        public void ArgumentsAfterKey_IgnoresNestedCommas(string call, int expected) =>
            Assert.Equal(expected, ArgumentsAfterKey(call, "\"k\"".Length));

        [Fact]
        public void EveryKeyUsedInScreens_ExistsInTable()
        {
            var table = Shipped();
            var missing = ScreenSources()
                .SelectMany(src => KeyUse.Matches(src.text).Select(m => (file: src.name, key: m.Groups[1].Value)))
                .Where(u => !table.Contains(u.key))
                .Select(u => $"{u.file}: {u.key}")
                .Distinct()
                .ToList();

            Assert.True(missing.Count == 0, "Chaves sem tradução:\n" + string.Join("\n", missing));
        }
    }
}
