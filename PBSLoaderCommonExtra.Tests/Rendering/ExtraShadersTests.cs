using System;
using System.IO;
using PBSLoaderCommonExtra.Core.Rendering;
using PBSLoaderCommonExtra.Core.Shell;
using PBSLoaderCommonExtra.Tests.Gltf;
using PBSLoaderCommonExtra.Tests.Manifest;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Rendering;

public sealed class ExtraShadersTests : IDisposable
{
    readonly string _buses = Path.Combine(Path.GetTempPath(), "extra-render-" + Guid.NewGuid().ToString("N"));

    public ExtraShadersTests() => Directory.CreateDirectory(_buses);

    public void Dispose()
    {
        try { Directory.Delete(_buses, recursive: true); }
        catch (IOException) { }
    }

    [Theory]
    [InlineData("Piglet/MetallicRoughnessOpaque", "Extra/Standard")]
    [InlineData("Piglet/MetallicRoughnessBlend", "Extra/Glass")]
    [InlineData("Standard", null)]
    public void PigletShadersMapToExtraShaders(string piglet, string? extra)
    {
        Assert.Equal(extra, ExtraShaders.ReplacementFor(piglet));
    }

    [Fact]
    public void GeneratedFolderOfABuiltPackageIsAnExtraBus()
    {
        string package = Path.Combine(_buses, "Pacote");
        Directory.CreateDirectory(package);
        File.WriteAllText(Path.Combine(package, "pacote.toml"), PackageFolder.ValidManifest);
        File.WriteAllBytes(Path.Combine(package, "modelo.glb"), SampleBus.Glb().Build());
        PackageBuilder.Build(package);

        Assert.Equal("onibus-teste", ExtraShaders.ExtraBusId(Path.Combine(package, "_gerado")));
        Assert.Equal("onibus-teste", ExtraShaders.ExtraBusId(Path.Combine(package, "_gerado") + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void OtherFoldersAreNotExtraBuses()
    {
        string classic = Path.Combine(_buses, "Classico");
        Directory.CreateDirectory(classic);
        string fakeGenerated = Path.Combine(_buses, "Falso", "_gerado");
        Directory.CreateDirectory(fakeGenerated);
        string corrupt = Path.Combine(_buses, "Corrompido", "_gerado");
        Directory.CreateDirectory(corrupt);
        File.WriteAllText(Path.Combine(corrupt, "build.json"), "{ quebrado");

        Assert.Null(ExtraShaders.ExtraBusId(null));
        Assert.Null(ExtraShaders.ExtraBusId(""));
        Assert.Null(ExtraShaders.ExtraBusId(classic));
        Assert.Null(ExtraShaders.ExtraBusId(fakeGenerated));
        Assert.Null(ExtraShaders.ExtraBusId(corrupt));
    }
}
