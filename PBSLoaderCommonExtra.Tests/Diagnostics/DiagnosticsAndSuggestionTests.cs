using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Text;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Diagnostics;

public class DiagnosticsAndSuggestionTests
{
    [Fact]
    public void DiagnosticWithPositionAndSuggestionFormatsOnOneLine()
    {
        var diagnostic = new PackageDiagnostic("EXTRA004", DiagnosticSeverity.Error, "pacote.toml", 3, 5, "Chave desconhecida.", "Você quis dizer \"id\"?");

        Assert.Equal("pacote.toml(3,5): erro EXTRA004: Chave desconhecida. Você quis dizer \"id\"?", diagnostic.ToString());
    }

    [Fact]
    public void WarningWithoutPositionFormatsWithFileOnly()
    {
        var diagnostic = new PackageDiagnostic("EXTRA001", DiagnosticSeverity.Warning, "pacote.toml", 0, 0, "Sem arquivo.");

        Assert.Equal("pacote.toml: aviso EXTRA001: Sem arquivo.", diagnostic.ToString());
    }

    [Theory]
    [InlineData("", "", 0)]
    [InlineData("abc", "", 3)]
    [InlineData("rigido", "rigida", 1)]
    [InlineData("kitten", "sitting", 3)]
    public void DistanceIsLevenshtein(string a, string b, int expected)
    {
        Assert.Equal(expected, NameSuggester.Distance(a, b));
    }

    [Fact]
    public void SuggestionIgnoresCase()
    {
        Assert.Equal("massa_kg", NameSuggester.FindClosest("MASSA_KG", new[] { "raio_m", "massa_kg" }));
    }

    [Theory]
    [InlineData("x", null)]
    [InlineData("ix", "id")]
    [InlineData("nomr", "nome")]
    public void ShortNamesOnlyGetOneEditOfTolerance(string typed, string? expected)
    {
        Assert.Equal(expected, NameSuggester.FindClosest(typed, new[] { "id", "nome", "no" }));
    }

    [Fact]
    public void NoSuggestionWithoutCandidates()
    {
        Assert.Null(NameSuggester.FindClosest("abc", System.Array.Empty<string>()));
    }

    [Theory]
    [InlineData("modelo.glb", true)]
    [InlineData("a/b/../modelo.glb", true)]
    [InlineData("../modelo.glb", false)]
    [InlineData("C:\\modelo.glb", false)]
    public void PathContainmentIsChecked(string path, bool inside)
    {
        Assert.Equal(inside, PackageManifestReader.IsInsideDirectory(path, System.IO.Path.GetTempPath()));
    }
}
