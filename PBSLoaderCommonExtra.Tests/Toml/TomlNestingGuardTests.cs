using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Toml;
using PBSLoaderCommonExtra.Tests.Manifest;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Toml;

public class TomlNestingGuardTests
{
    static string Brackets(int depth) => new string('[', depth) + new string(']', depth);

    [Fact]
    public void HugeNestingBecomesADiagnosticInsteadOfCrashing()
    {
        ManifestReadResult result = PackageManifestReader.Parse(
            PackageFolder.ValidManifest + "\nx = " + Brackets(30000) + "\n", System.IO.Path.GetTempPath());

        PackageDiagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.NestingTooDeep, diagnostic.Code);
        Assert.Equal(36, diagnostic.Line);
        Assert.Equal("x = ".Length + TomlDocumentParser.MaxNesting + 1, diagnostic.Column);
    }

    [Fact]
    public void NestingAtTheLimitIsAccepted()
    {
        Assert.True(TomlNestingGuard.IsWithinLimit("x = " + Brackets(16), 16, out _, out _));
        Assert.False(TomlNestingGuard.IsWithinLimit("x = " + Brackets(17), 16, out _, out _));
    }

    [Theory]
    [InlineData("nome = \"[[[[[[[[[[[[[[[[[[[[\"")]
    [InlineData("nome = 'a[[[[[[[[[[[[[[[[[[[[\\'")]
    [InlineData("nome = \"a\\\"[[[[[[[[[[[[[[[[[[[[\"")]
    [InlineData("# [[[[[[[[[[[[[[[[[[[[\nx = 1")]
    [InlineData("nome = \"\"\"\n[[[[[[[[[[[[[[[[[[[[\n\"\"\"")]
    [InlineData("nome = '''\n[[[[[[[[[[[[[[[[[[[[ ' '' \n'''")]
    public void BracketsInsideTextAndCommentsAreIgnored(string text)
    {
        Assert.True(TomlNestingGuard.IsWithinLimit(text, 2, out _, out _));
    }

    [Fact]
    public void UnclosedSingleLineStringEndsAtTheLineBreak()
    {
        Assert.False(TomlNestingGuard.IsWithinLimit("nome = \"aberto\n[[[x]]]", 2, out int line, out _));
        Assert.Equal(2, line);
    }

    [Fact]
    public void ClosingBracketsWithoutOpeningDoNotGoNegative()
    {
        Assert.True(TomlNestingGuard.IsWithinLimit("]]]] x = [[1]]", 2, out _, out _));
        Assert.False(TomlNestingGuard.IsWithinLimit("]]]] x = [[[1]]]", 2, out int line, out int column));
        Assert.Equal((1, 12), (line, column));
    }

    [Fact]
    public void InlineTablesCountAsNesting()
    {
        Assert.False(TomlNestingGuard.IsWithinLimit("x = {a = {b = {c = 1}}}", 2, out _, out _));
    }

    [Fact]
    public void UnterminatedStringAtEndOfFileIsHandled()
    {
        Assert.True(TomlNestingGuard.IsWithinLimit("x = \"abc\\", 2, out _, out _));
        Assert.True(TomlNestingGuard.IsWithinLimit("x = \"\"\"abc\"", 2, out _, out _));
    }

    [Fact]
    public void ValidManifestPassesTheGuard()
    {
        Assert.True(TomlNestingGuard.IsWithinLimit(PackageFolder.ValidManifest, TomlDocumentParser.MaxNesting, out _, out _));
        Assert.DoesNotContain(PackageManifestReader.Parse(PackageFolder.ValidManifest, System.IO.Path.GetTempPath()).Diagnostics,
            d => d.Code == DiagnosticCodes.NestingTooDeep);
    }
}
