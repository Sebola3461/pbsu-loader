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
        static readonly string[] ScreenProjects = { "PBSLoaderCommonInterface", "PBSLoaderCommonMultiplayer" };
        static readonly Regex KeyUse = new(@"UiText\.(?:Get|Format)\(\s*""([^""]+)""", RegexOptions.Compiled);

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

        [Fact]
        public void EveryKeyUsedInScreens_ExistsInTable()
        {
            var table = Shipped();
            var root = RepositoryRoot();
            var missing = ScreenProjects
                .SelectMany(p => Directory.EnumerateFiles(Path.Combine(root, p), "*.cs", SearchOption.AllDirectories))
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                         && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                .SelectMany(f => KeyUse.Matches(File.ReadAllText(f)).Select(m => (file: Path.GetFileName(f), key: m.Groups[1].Value)))
                .Where(u => !table.Contains(u.key))
                .Select(u => $"{u.file}: {u.key}")
                .Distinct()
                .ToList();

            Assert.True(missing.Count == 0, "Chaves sem tradução:\n" + string.Join("\n", missing));
        }
    }
}
