using System;
using System.IO;
using ExtraTool;
using PBSLoaderCommonExtra.Tests.Gltf;
using PBSLoaderCommonExtra.Tests.Manifest;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Tool;

public sealed class ExtraCommandsTests : IDisposable
{
    readonly string _buses = Path.Combine(Path.GetTempPath(), "extra-cli-" + Guid.NewGuid().ToString("N"));

    public ExtraCommandsTests() => Directory.CreateDirectory(_buses);

    public void Dispose()
    {
        try { Directory.Delete(_buses, recursive: true); }
        catch (IOException) { }
    }

    string Package(string manifest)
    {
        string path = Path.Combine(_buses, "Pacote");
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "pacote.toml"), manifest);
        File.WriteAllBytes(Path.Combine(path, "modelo.glb"), SampleBus.Glb().Build());
        return path;
    }

    static (int Code, string Output) Run(params string[] args)
    {
        var output = new StringWriter();
        return (ExtraCommands.Run(args, output), output.ToString());
    }

    [Theory]
    [InlineData]
    [InlineData("validar")]
    [InlineData("validar", ".", "--outra")]
    [InlineData("desconhecido", ".")]
    public void WrongUsageShowsHelp(params string[] args)
    {
        (int code, string output) = Run(args);

        Assert.Equal(ExtraCommands.UsageError, code);
        Assert.Contains("uso:", output);
    }

    [Fact]
    public void MissingFolderIsAUsageError()
    {
        (int code, string output) = Run("validar", Path.Combine(_buses, "nao-existe"));

        Assert.Equal(ExtraCommands.UsageError, code);
        Assert.Contains("pasta não encontrada", output);
    }

    [Fact]
    public void ValidPackageIsReportedWithItsMeasures()
    {
        (int code, string output) = Run("validar", Package(PackageFolder.ValidManifest));

        Assert.Equal(ExtraCommands.Ok, code);
        Assert.Contains("ok: onibus-teste, 2 porta(s), 2 banco(s), roda dianteira esquerda em (-0.95; 0.52; 3.7)", output);
        Assert.False(File.Exists(Path.Combine(_buses, "onibus-teste.extra.ini")));
    }

    [Fact]
    public void BrokenManifestFailsValidation()
    {
        (int code, string output) = Run("validar", Package("formato = "));

        Assert.Equal(ExtraCommands.PackageError, code);
        Assert.Contains("EXTRA003", output);
        Assert.Contains("pacote com erro.", output);
    }

    [Fact]
    public void ModelProblemFailsValidation()
    {
        (int code, string output) = Run("validar", Package(PackageFolder.ValidManifest.Replace("\"Volante\"", "\"Nada\"")));

        Assert.Equal(ExtraCommands.PackageError, code);
        Assert.Contains("EXTRA015", output);
    }

    [Fact]
    public void GenerateBuildsThenReportsUpToDateAndForceRebuilds()
    {
        string package = Package(PackageFolder.ValidManifest);

        Assert.Contains("gerado: Pacote (onibus-teste)", Run("gerar", package).Output);
        Assert.Contains("atualizado: Pacote", Run("gerar", package).Output);
        Assert.Contains("gerado: Pacote", Run("gerar", package, "--forcar").Output);
        Assert.True(File.Exists(Path.Combine(_buses, "onibus-teste.extra.ini")));
    }

    [Fact]
    public void GenerateAllReportsErrorsWithExitCode()
    {
        Package("formato = ");

        (int code, string output) = Run("gerar-todos", _buses);

        Assert.Equal(ExtraCommands.PackageError, code);
        Assert.Contains("erro: Pacote (sem id)", output);
    }

    [Fact]
    public void GenerateAllWithoutPackagesSaysSo()
    {
        (int code, string output) = Run("gerar-todos", _buses, "--forcar");

        Assert.Equal(ExtraCommands.Ok, code);
        Assert.Contains("nenhum pacote", output);
    }
}
