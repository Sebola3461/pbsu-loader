using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Shell;
using PBSLoaderCommonExtra.Tests.Gltf;
using PBSLoaderCommonExtra.Tests.Manifest;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Shell;

public sealed class PackageBuilderTests : IDisposable
{
    readonly string _buses = Path.Combine(Path.GetTempPath(), "extra-buses-" + Guid.NewGuid().ToString("N"));

    public PackageBuilderTests() => Directory.CreateDirectory(_buses);

    public void Dispose()
    {
        try { Directory.Delete(_buses, recursive: true); }
        catch (IOException) { }
    }

    string Package(string folder = "Onibus Teste", string? manifest = null)
    {
        string path = Path.Combine(_buses, folder);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "pacote.toml"), manifest ?? PackageFolder.ValidManifest);
        File.WriteAllBytes(Path.Combine(path, "modelo.glb"), SampleBus.Glb().Build());
        return path;
    }

    string Ini(string id = "onibus-teste") => Path.Combine(_buses, id + ShellGenerator.IniSuffix);

    [Fact]
    public void FirstBuildWritesIniAndGeneratedFolder()
    {
        string package = Package();

        PackageBuildResult result = PackageBuilder.Build(package);

        Assert.Equal(BuildStatus.Built, result.Status);
        Assert.Equal("onibus-teste", result.Id);
        Assert.Contains("baseDir=Onibus Teste/_gerado", File.ReadAllText(Ini()));
        string generated = Path.Combine(package, "_gerado");
        foreach (string file in new[] { "modelo.glb", "modelo.txt", "rodas.txt", "motor.txt", "motor_manual.txt", "porta_d1.txt", "porta_d2.txt", "build.json" })
            Assert.True(File.Exists(Path.Combine(generated, file)), file);
        BuildRecord record = JsonSerializer.Deserialize<BuildRecord>(File.ReadAllText(Path.Combine(generated, "build.json")))!;
        Assert.Equal($"{PackageBuilder.ExtraVersion}+g{PackageBuilder.GeneratorRevision}", record.Fingerprint);
        Assert.Equal((byte)'[', File.ReadAllBytes(Ini())[0]);
    }

    [Fact]
    public void SecondBuildWithoutChangesIsUpToDate()
    {
        string package = Package();
        PackageBuilder.Build(package);

        Assert.Equal(BuildStatus.UpToDate, PackageBuilder.Build(package).Status);
    }

    [Fact]
    public void ChangedModelIsRebuilt()
    {
        string package = Package();
        PackageBuilder.Build(package);
        File.SetLastWriteTimeUtc(Path.Combine(package, "modelo.glb"), DateTime.UtcNow.AddMinutes(1));

        Assert.Equal(BuildStatus.Built, PackageBuilder.Build(package).Status);
    }

    [Fact]
    public void DeletedIniIsRebuilt()
    {
        string package = Package();
        PackageBuilder.Build(package);
        File.Delete(Ini());

        Assert.Equal(BuildStatus.Built, PackageBuilder.Build(package).Status);
        Assert.True(File.Exists(Ini()));
    }

    [Fact]
    public void BrokenManifestRemovesThePreviousIni()
    {
        string package = Package();
        PackageBuilder.Build(package);
        File.WriteAllText(Path.Combine(package, "pacote.toml"), "formato = ");

        PackageBuildResult result = PackageBuilder.Build(package);

        Assert.Equal(BuildStatus.Failed, result.Status);
        Assert.Null(result.Id);
        Assert.False(File.Exists(Ini()));
    }

    [Fact]
    public void ConversionErrorRemovesTheIni()
    {
        string package = Package();
        PackageBuilder.Build(package);
        File.WriteAllText(Path.Combine(package, "pacote.toml"), PackageFolder.ValidManifest.Replace("\"Volante\"", "\"Nada\""));

        PackageBuildResult result = PackageBuilder.Build(package);

        Assert.Equal(BuildStatus.Failed, result.Status);
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.NodeNotFound);
        Assert.False(File.Exists(Ini()));
    }

    [Fact]
    public void ChangingTheIdRemovesTheOldIni()
    {
        string package = Package();
        PackageBuilder.Build(package);
        File.WriteAllText(Path.Combine(package, "pacote.toml"), PackageFolder.ValidManifest.Replace("onibus-teste", "outro-id"));

        Assert.Equal(BuildStatus.Built, PackageBuilder.Build(package).Status);
        Assert.False(File.Exists(Ini()));
        Assert.True(File.Exists(Ini("outro-id")));
    }

    [Fact]
    public void LockedModelBecomesADiagnostic()
    {
        string package = Package();
        using var locked = new FileStream(Path.Combine(package, "modelo.glb"), FileMode.Open, FileAccess.Read, FileShare.None);

        PackageBuildResult result = PackageBuilder.Build(package);

        Assert.Equal(BuildStatus.Failed, result.Status);
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.FileNotFound && d.Message.Contains("em uso"));
    }

    [Fact]
    public void WriteFailureIsReportedAndLeavesNoIni()
    {
        string package = Package();
        Directory.CreateDirectory(Ini());

        PackageBuildResult result = PackageBuilder.Build(package);

        Assert.Equal(BuildStatus.Failed, result.Status);
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.WriteFailed);
        Assert.Empty(Directory.EnumerateFiles(_buses, "*.tmp-*"));
    }

    [Fact]
    public void FailedSwapRestoresThePreviousGeneratedFolder()
    {
        string package = Package();
        PackageBuilder.Build(package);
        File.SetLastWriteTimeUtc(Path.Combine(package, "modelo.glb"), DateTime.UtcNow.AddMinutes(1));
        string generatedModel = Path.Combine(package, "_gerado", "modelo.glb");
        using var locked = new FileStream(generatedModel, FileMode.Open, FileAccess.Read, FileShare.None);

        PackageBuildResult result = PackageBuilder.Build(package);

        Assert.Equal(BuildStatus.Failed, result.Status);
        Assert.True(File.Exists(generatedModel));
        Assert.DoesNotContain(Directory.EnumerateDirectories(package), d => Path.GetFileName(d).StartsWith("_gerado.", StringComparison.Ordinal));
    }

    [Fact]
    public void LeftoversFromACrashAreCleaned()
    {
        string package = Package();
        PackageBuilder.Build(package);
        Directory.CreateDirectory(Path.Combine(package, "_gerado.tmp-abc"));
        Directory.CreateDirectory(Path.Combine(package, "_gerado.old-abc"));
        Directory.CreateDirectory(Path.Combine(package, "_gerado.manter"));
        File.WriteAllText(Ini("qualquer") + ".tmp-velho", "x");
        File.SetLastWriteTimeUtc(Ini("qualquer") + ".tmp-velho", DateTime.UtcNow.AddHours(-2));
        File.WriteAllText(Ini("qualquer") + ".tmp-novo", "x");

        PackageBuilder.BuildAll(_buses);

        Assert.Equal(new[] { "_gerado", "_gerado.manter" },
            Directory.EnumerateDirectories(package, "_gerado*").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
        Assert.False(File.Exists(Ini("qualquer") + ".tmp-velho"));
        Assert.True(File.Exists(Ini("qualquer") + ".tmp-novo"));
    }

    [Fact]
    public void GeneratedFolderLostBetweenRenamesIsRestored()
    {
        string package = Package();
        PackageBuilder.Build(package);
        Directory.Move(Path.Combine(package, "_gerado"), Path.Combine(package, "_gerado.old-queda"));

        PackageBuildResult result = PackageBuilder.Build(package);

        Assert.Equal(BuildStatus.UpToDate, result.Status);
        Assert.True(File.Exists(Path.Combine(package, "_gerado", "modelo.glb")));
    }

    [Fact]
    public void RenamedFolderRegeneratesTheBaseDir()
    {
        string package = Package();
        PackageBuilder.Build(package);
        string renamed = Path.Combine(_buses, "Nome Novo");
        Directory.Move(package, renamed);

        Assert.Equal(BuildStatus.Built, PackageBuilder.Build(renamed).Status);
        Assert.Contains("baseDir=Nome Novo/_gerado", File.ReadAllText(Ini()));
    }

    [Fact]
    public void PackageThatTookAnotherIdKeepsItsIni()
    {
        string first = Package("B", PackageFolder.ValidManifest.Replace("onibus-teste", "xis"));
        PackageBuilder.BuildAll(_buses);
        File.WriteAllText(Path.Combine(first, "pacote.toml"), PackageFolder.ValidManifest.Replace("onibus-teste", "ipsilon"));
        Package("A", PackageFolder.ValidManifest.Replace("onibus-teste", "xis"));

        var results = PackageBuilder.BuildAll(_buses);

        Assert.All(results, r => Assert.Equal(BuildStatus.Built, r.Status));
        Assert.Contains("baseDir=A/_gerado", File.ReadAllText(Ini("xis")));
        Assert.True(File.Exists(Ini("ipsilon")));
    }

    [Fact]
    public void IdFromATamperedRecordNeverReachesOutsideBuses()
    {
        string package = Package();
        PackageBuilder.Build(package);
        string victim = Path.Combine(Path.GetDirectoryName(_buses)!, Path.GetFileName(_buses) + "-vitima.extra.ini");
        File.WriteAllText(victim, "baseDir=Onibus Teste/_gerado");
        string record = Path.Combine(package, "_gerado", "build.json");
        File.WriteAllText(record, File.ReadAllText(record).Replace("\"onibus-teste\"", $"\"..\\\\{Path.GetFileName(_buses)}-vitima\""));
        File.WriteAllText(Path.Combine(package, "pacote.toml"), "formato = ");

        PackageBuilder.Build(package);

        Assert.True(File.Exists(victim));
        File.Delete(victim);
    }

    [Fact]
    public void BuildSingleRefusesAnIdUsedByAnotherFolder()
    {
        Package("A");
        string second = Package("B");

        PackageBuildResult result = PackageBuilder.BuildSingle(second);

        Assert.Equal(BuildStatus.Failed, result.Status);
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.DuplicateId);
        Assert.False(File.Exists(Ini()));
    }

    [Fact]
    public void BuildSingleBuildsAUniquePackage()
    {
        Package("A");
        string second = Package("B", PackageFolder.ValidManifest.Replace("onibus-teste", "unico"));

        Assert.Equal(BuildStatus.Built, PackageBuilder.BuildSingle(second).Status);
        Assert.True(File.Exists(Ini("unico")));
    }

    [Fact]
    public void BuildSingleAtTheDriveRootIsRejected()
    {
        PackageBuildResult result = PackageBuilder.BuildSingle(Path.GetPathRoot(_buses)!);

        Assert.Equal(BuildStatus.Failed, result.Status);
        Assert.Contains("dentro da pasta buses", Assert.Single(result.Diagnostics).Message);
    }

    [Fact]
    public void ForceRebuildsEvenWhenUpToDate()
    {
        Package();
        PackageBuilder.BuildAll(_buses);

        Assert.Equal(BuildStatus.Built, Assert.Single(PackageBuilder.BuildAll(_buses, force: true)).Status);
    }

    [Fact]
    public void CorruptBuildRecordIsIgnored()
    {
        string package = Package();
        PackageBuilder.Build(package);
        File.WriteAllText(Path.Combine(package, "_gerado", "build.json"), "{ nada");

        Assert.Equal(BuildStatus.Built, PackageBuilder.Build(package).Status);
    }

    [Fact]
    public void BuildAllBuildsEachPackageAndIgnoresOtherFolders()
    {
        Package("A");
        Package("B", PackageFolder.ValidManifest.Replace("onibus-teste", "segundo"));
        Directory.CreateDirectory(Path.Combine(_buses, "Mod Classico"));
        File.WriteAllText(Path.Combine(_buses, "Mod Classico.ini"), "[mod]");

        var results = PackageBuilder.BuildAll(_buses);

        Assert.Equal(new[] { BuildStatus.Built, BuildStatus.Built }, results.Select(r => r.Status));
        Assert.True(File.Exists(Ini()));
        Assert.True(File.Exists(Ini("segundo")));
        Assert.True(File.Exists(Path.Combine(_buses, "Mod Classico.ini")));
    }

    [Fact]
    public void DuplicateIdsFailBothPackages()
    {
        Package("A");
        Package("B");

        var results = PackageBuilder.BuildAll(_buses);

        Assert.All(results, r => Assert.Equal(BuildStatus.Failed, r.Status));
        Assert.All(results, r => Assert.Contains(r.Diagnostics, d => d.Code == DiagnosticCodes.DuplicateId));
        Assert.False(File.Exists(Ini()));
    }

    [Fact]
    public void OrphanExtraIniIsRemovedButOtherIniStays()
    {
        Package();
        File.WriteAllText(Ini("sumiu"), "[mod]");
        File.WriteAllText(Path.Combine(_buses, "classico.ini"), "[mod]");

        PackageBuilder.BuildAll(_buses);

        Assert.False(File.Exists(Ini("sumiu")));
        Assert.True(File.Exists(Path.Combine(_buses, "classico.ini")));
        Assert.True(File.Exists(Ini()));
    }
}
