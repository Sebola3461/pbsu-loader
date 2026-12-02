using System;
using System.IO;
using System.Linq;
using System.Text;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Shell;
using PBSLoaderCommonExtra.Tests.Gltf;
using PBSLoaderCommonExtra.Tests.Manifest;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Audio;

public sealed class SoundModeTests : IDisposable
{
    readonly string _buses = Path.Combine(Path.GetTempPath(), "extra-som-modo-" + Guid.NewGuid().ToString("N"));

    public SoundModeTests() => Directory.CreateDirectory(_buses);

    public void Dispose()
    {
        try { Directory.Delete(_buses, recursive: true); }
        catch (IOException) { }
    }

    string CreatePackage(string manifestSuffix, string folder = "BusSom")
    {
        string path = Path.Combine(_buses, folder);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "pacote.toml"), PackageFolder.ValidManifest + "\n" + manifestSuffix);
        File.WriteAllBytes(Path.Combine(path, "modelo.glb"), SampleBus.Glb().Build());
        return path;
    }

    [Fact]
    public void ReadsClassicDefaultWithoutFile()
    {
        string package = CreatePackage("[som]\nmodo = \"classico\"\n");

        ManifestReadResult result = PackageManifestReader.Read(package);

        Assert.True(result.Succeeded);
        Assert.Equal(new SoundPackageSection(SoundMode.Classic, null), result.Manifest!.Sound);
    }

    [Fact]
    public void ReadsClassicWithExistingTxtFile()
    {
        string package = CreatePackage("[som]\nmodo = \"classico\"\narquivo = \"sounds1.txt\"\n");
        File.WriteAllText(Path.Combine(package, "sounds1.txt"), "[sound_manager]\nmax_rpm=2500\n");

        ManifestReadResult result = PackageManifestReader.Read(package);

        Assert.True(result.Succeeded);
        Assert.Equal(new SoundPackageSection(SoundMode.Classic, "sounds1.txt"), result.Manifest!.Sound);
    }

    [Fact]
    public void ReadsFmodMode()
    {
        string package = CreatePackage("[som]\nmodo = \"fmod\"\n");

        ManifestReadResult result = PackageManifestReader.Read(package);

        Assert.True(result.Succeeded);
        Assert.Equal(new SoundPackageSection(SoundMode.Fmod, null), result.Manifest!.Sound);
    }

    [Fact]
    public void RejectsMixingFmodWithClassicFile()
    {
        string package = CreatePackage("[som]\nmodo = \"fmod\"\narquivo = \"sounds1.txt\"\n");
        File.WriteAllText(Path.Combine(package, "sounds1.txt"), "");

        ManifestReadResult result = PackageManifestReader.Read(package);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.InvalidValue && d.Message.Contains("misturar"));
    }

    [Fact]
    public void RejectsInvalidClassicFileExtensionUnsafePathAndMissingFile()
    {
        string nonTxt = CreatePackage("[som]\nmodo = \"classico\"\narquivo = \"som.wav\"\n", "NonTxt");
        Assert.Contains(PackageManifestReader.Read(nonTxt).Diagnostics, d => d.Code == DiagnosticCodes.InvalidValue);

        string unsafePath = CreatePackage("[som]\nmodo = \"classico\"\narquivo = \"../fora.txt\"\n", "Unsafe");
        Assert.Contains(PackageManifestReader.Read(unsafePath).Diagnostics, d => d.Code == DiagnosticCodes.UnsafePath);

        string missing = CreatePackage("[som]\nmodo = \"classico\"\narquivo = \"nao_existe.txt\"\n", "Missing");
        Assert.Contains(PackageManifestReader.Read(missing).Diagnostics, d => d.Code == DiagnosticCodes.FileNotFound);
    }

    [Fact]
    public void RewritesClassicSoundPathsForGeneratedFolder()
    {
        string package = CreatePackage("[som]\nmodo = \"classico\"\narquivo = \"sons/sounds1.txt\"\n");
        Directory.CreateDirectory(Path.Combine(package, "O500U"));
        File.WriteAllBytes(Path.Combine(package, "O500U", "lenta.wav"), Array.Empty<byte>());
        Directory.CreateDirectory(Path.Combine(package, "sons"));
        File.WriteAllBytes(Path.Combine(package, "sons", "buzina.ogg"), Array.Empty<byte>());

        string input = string.Join("\n",
            "# comentário",
            "[sound1]",
            "file=O500U/lenta.wav",
            "volume=1",
            "[horn]",
            "file=buzina.ogg",
            "[brake]",
            "random_file_dir=sounds\\freio",
            "[already]",
            "file=../ja_relativo.wav");

        string rewritten = ClassicSoundRewriter.RewriteForGeneratedFolder(input, package, "sons/sounds1.txt");

        Assert.Contains("# comentário", rewritten);
        Assert.Contains("file=../O500U/lenta.wav", rewritten);
        Assert.Contains("file=../sons/buzina.ogg", rewritten);
        Assert.Contains("random_file_dir=../sounds/freio", rewritten);
        Assert.Contains("file=../ja_relativo.wav", rewritten);
        Assert.Contains("volume=1", rewritten);
    }

    [Fact]
    public void ReadsLatin1ClassicSoundFileWithoutCorruptingAccents()
    {
        string path = Path.Combine(_buses, "latin1.txt");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes("# Freio de Mão\nfile=Sons/Freio de Mão.wav\n"));

        string text = ClassicSoundRewriter.ReadText(path);

        Assert.Contains("Freio de Mão.wav", text);
    }

    [Fact]
    public void BuildEmitsSounds1ForClassicFileAndRebuildsWhenEdited()
    {
        string package = CreatePackage("[som]\nmodo = \"classico\"\narquivo = \"sounds1.txt\"\n");
        string soundsPath = Path.Combine(package, "sounds1.txt");
        File.WriteAllText(soundsPath, "[horn]\nfile=audio/horn.ogg\n");

        PackageBuildResult first = PackageBuilder.Build(package);

        Assert.Equal(BuildStatus.Built, first.Status);
        string ini = File.ReadAllText(Path.Combine(_buses, "onibus-teste" + ShellGenerator.IniSuffix));
        Assert.Contains("sounds1=" + ClassicSoundRewriter.GeneratedFileName, ini);
        string generatedSound = File.ReadAllText(Path.Combine(package, "_gerado", ClassicSoundRewriter.GeneratedFileName));
        Assert.Contains("file=../audio/horn.ogg", generatedSound);

        Assert.Equal(BuildStatus.UpToDate, PackageBuilder.Build(package).Status);

        File.WriteAllText(soundsPath, "[horn]\nfile=audio/horn2.ogg\n");
        File.SetLastWriteTimeUtc(soundsPath, DateTime.UtcNow.AddMinutes(1));
        PackageBuildResult rebuilt = PackageBuilder.Build(package);

        Assert.Equal(BuildStatus.Built, rebuilt.Status);
        Assert.Contains("file=../audio/horn2.ogg", File.ReadAllText(Path.Combine(package, "_gerado", ClassicSoundRewriter.GeneratedFileName)));
    }

    [Fact]
    public void BuildOmitsSounds1ForClassicDefaultAndFmod()
    {
        string classicDefault = CreatePackage("[som]\nmodo = \"classico\"\n", "ClassicDefault");
        Assert.Equal(BuildStatus.Built, PackageBuilder.Build(classicDefault).Status);
        string iniClassic = File.ReadAllText(Path.Combine(_buses, "onibus-teste" + ShellGenerator.IniSuffix));
        Assert.DoesNotContain("sounds1=", iniClassic);
        Assert.False(File.Exists(Path.Combine(classicDefault, "_gerado", ClassicSoundRewriter.GeneratedFileName)));

        string fmod = CreatePackage("[som]\nmodo = \"fmod\"\n", "FmodBus");
        PackageBuildResult fmodResult = PackageBuilder.Build(fmod);
        Assert.Equal(BuildStatus.Built, fmodResult.Status);
        Assert.Contains(fmodResult.Diagnostics, d => d.Severity == DiagnosticSeverity.Warning && d.Message.Contains("modo = \"fmod\""));
        string iniFmod = File.ReadAllText(Path.Combine(_buses, "onibus-teste" + ShellGenerator.IniSuffix));
        Assert.DoesNotContain("sounds1=", iniFmod);
    }

    [Fact]
    public void ClassicModeWarnsWhenFmodBanksArePresentAndFmodModeFailsOnBrokenSomToml()
    {
        string classicWithBanks = CreatePackage("[som]\nmodo = \"classico\"\n", "ClassicBanks");
        Directory.CreateDirectory(Path.Combine(classicWithBanks, "som"));
        File.WriteAllBytes(Path.Combine(classicWithBanks, "som", "Master.bank"), new byte[] { 1 });

        PackageBuildResult classicResult = PackageBuilder.Build(classicWithBanks);
        Assert.Equal(BuildStatus.Built, classicResult.Status);
        Assert.Contains(classicResult.Diagnostics, d => d.Severity == DiagnosticSeverity.Warning && d.Message.Contains("ignorados"));

        string fmodBroken = CreatePackage("[som]\nmodo = \"fmod\"\n", "FmodBroken");
        File.WriteAllText(Path.Combine(fmodBroken, "som.toml"), "formato = 999\n");

        PackageBuildResult brokenBuild = PackageBuilder.Build(fmodBroken);
        Assert.Equal(BuildStatus.Failed, brokenBuild.Status);
        var (manifest, _, validateDiags) = PackageBuilder.Validate(fmodBroken);
        Assert.Null(manifest);
        Assert.Contains(validateDiags, d => d.Severity == DiagnosticSeverity.Error && d.Code == DiagnosticCodes.UnsupportedFormat);
    }
}
