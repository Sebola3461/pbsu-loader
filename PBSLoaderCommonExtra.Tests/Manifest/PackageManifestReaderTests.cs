using System.IO;
using System.Linq;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Manifest;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Manifest;

public class PackageManifestReaderTests
{
    static ManifestReadResult ReadText(string text)
    {
        using var folder = new PackageFolder();
        folder.WriteManifest(text);
        return PackageManifestReader.Read(folder.Path);
    }

    static ManifestReadResult ReadValidWith(string original, string replacement) =>
        ReadText(PackageFolder.ValidManifest.Replace(original, replacement));

    static PackageDiagnostic Single(ManifestReadResult result, string code)
    {
        Assert.False(result.Succeeded);
        return Assert.Single(result.Diagnostics, d => d.Code == code);
    }

    [Fact]
    public void ValidManifestIsReadWithAllFields()
    {
        ManifestReadResult result = ReadText(PackageFolder.ValidManifest);

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        PackageManifest manifest = result.Manifest!;
        Assert.Equal(1, manifest.Format);
        Assert.Equal("onibus-teste", manifest.Id);
        Assert.Equal("Ônibus Teste", manifest.Name);
        Assert.Equal("Fulano", manifest.Author);
        Assert.Equal("1.0.0", manifest.Version);
        Assert.Equal(new ModelSection("modelo.glb", ModelFront.PositiveZ), manifest.Model);
        Assert.Equal(new ChassisSection(ChassisType.Rigid, 11000), manifest.Chassis);
        Assert.Equal(new WheelsSection(0.52, "Roda.DE", "Roda.DD", "Roda.TE", "Roda.TD"), manifest.Wheels);
        Assert.Equal(new SteeringWheelSection("Volante", 2.5), manifest.SteeringWheel);
        Assert.Equal(2, manifest.Doors.Count);
        Assert.Equal(new[] { "Porta1.A", "Porta1.B" }, manifest.Doors[0].Leaves);
        Assert.Equal(DoorUse.Entrance, manifest.Doors[0].Use);
        Assert.Equal(VehicleSide.Right, manifest.Doors[1].Side);
        Assert.Equal(DoorUse.Exit, manifest.Doors[1].Use);
        Assert.Equal("Banco", manifest.Seats!.Prefix);
    }

    [Fact]
    public void OptionalSectionsMayBeAbsent()
    {
        string text = PackageFolder.ValidManifest.Split("[volante]")[0];
        ManifestReadResult result = ReadText(text);

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.Null(result.Manifest!.SteeringWheel);
        Assert.Null(result.Manifest.Seats);
        Assert.Empty(result.Manifest.Doors);
    }

    [Fact]
    public void ExplicitOptionalValuesAreKept()
    {
        ManifestReadResult result = ReadValidWith("arquivo = \"modelo.glb\"", "arquivo = \"modelo.glb\"\nfrente = \"-z\"");
        ManifestReadResult steering = ReadValidWith("no = \"Volante\"", "no = \"Volante\"\nvoltas = 3");

        Assert.Equal(ModelFront.NegativeZ, result.Manifest!.Model.Front);
        Assert.Equal(3, steering.Manifest!.SteeringWheel!.Turns);
    }

    [Fact]
    public void QuotedKeysAreAccepted()
    {
        ManifestReadResult result = ReadValidWith("id = \"onibus-teste\"", "\"id\" = \"onibus-teste\"");

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
    }

    [Fact]
    public void MissingManifestFileIsReported()
    {
        using var folder = new PackageFolder();

        PackageDiagnostic diagnostic = Single(PackageManifestReader.Read(folder.Path), DiagnosticCodes.FileNotFound);
        Assert.Equal(0, diagnostic.Line);
    }

    [Fact]
    public void OversizedManifestIsRejectedBeforeParsing()
    {
        ManifestReadResult result = ReadText(PackageFolder.ValidManifest + "\n#" + new string('x', PackageManifestReader.MaxFileBytes));

        Single(result, DiagnosticCodes.FileTooLarge);
    }

    [Fact]
    public void SyntaxErrorReportsLine()
    {
        ManifestReadResult result = ReadValidWith("massa_kg = 11000", "massa_kg = = 11000");

        PackageDiagnostic diagnostic = result.Diagnostics.First(d => d.Code == DiagnosticCodes.TomlSyntax);
        Assert.False(result.Succeeded);
        Assert.Equal(12, diagnostic.Line);
        Assert.StartsWith("Erro de sintaxe TOML:", diagnostic.Message);
    }

    [Fact]
    public void UnknownKeySuggestsTheClosestKnownKey()
    {
        PackageDiagnostic diagnostic = Single(ReadValidWith("massa_kg = 11000", "massa_kg = 11000\nmasa_kg = 1"), DiagnosticCodes.UnknownKey);

        Assert.Equal("Você quis dizer \"massa_kg\"?", diagnostic.Suggestion);
        Assert.Equal(13, diagnostic.Line);
        Assert.Equal(1, diagnostic.Column);
    }

    [Fact]
    public void UnknownKeyFarFromEverythingHasNoSuggestion()
    {
        PackageDiagnostic diagnostic = Single(ReadValidWith("[bancos]", "[bancos]\nabcdefghijkl = 1"), DiagnosticCodes.UnknownKey);

        Assert.Null(diagnostic.Suggestion);
    }

    [Fact]
    public void UnknownSectionSuggestsTheClosestSection()
    {
        PackageDiagnostic diagnostic = Single(ReadValidWith("[bancos]", "[bancoz]"), DiagnosticCodes.UnknownKey);

        Assert.Equal("Você quis dizer [bancos]?", diagnostic.Suggestion);
    }

    [Fact]
    public void UnknownSectionFarFromEverythingHasNoSuggestion()
    {
        PackageDiagnostic diagnostic = Single(ReadText(PackageFolder.ValidManifest + "\n[xyzwvutsrq]\n"), DiagnosticCodes.UnknownKey);

        Assert.Null(diagnostic.Suggestion);
    }

    [Theory]
    [InlineData("formato = 1\n", "formato = 1\n#")]
    [InlineData("nome = \"Ônibus Teste\"", "")]
    public void MissingRootKeyIsReported(string original, string replacement)
    {
        Single(ReadValidWith(original, replacement), DiagnosticCodes.MissingRequired);
    }

    [Theory]
    [InlineData("[modelo]\narquivo = \"modelo.glb\"")]
    [InlineData("[chassi]\ntipo = \"rigido\"\nmassa_kg = 11000")]
    public void MissingRequiredSectionIsReported(string section)
    {
        PackageDiagnostic diagnostic = Single(ReadValidWith(section, ""), DiagnosticCodes.MissingRequired);

        Assert.StartsWith("Falta a seção", diagnostic.Message);
    }

    [Fact]
    public void MissingWheelsSectionIsReported()
    {
        string text = string.Join("\n", PackageFolder.ValidManifest.Split('\n')
            .Where(line => !line.StartsWith("[rodas]") && !line.StartsWith("raio_m") && !line.Contains("_esquerda") && !line.Contains("_direita")));

        Single(ReadText(text), DiagnosticCodes.MissingRequired);
    }

    [Theory]
    [InlineData("massa_kg = 11000", "massa_kg = \"11000\"")]
    [InlineData("formato = 1", "formato = 1.5")]
    [InlineData("id = \"onibus-teste\"", "id = 12")]
    [InlineData("tipo = \"rigido\"", "tipo = 1")]
    [InlineData("folhas = [\"Porta2\"]", "folhas = \"Porta2\"")]
    [InlineData("folhas = [\"Porta2\"]", "folhas = [\"Porta2\", 3]")]
    [InlineData("massa_kg = 11000", "massa_kg = { valor = 1 }")]
    public void WrongTypeIsReported(string original, string replacement)
    {
        Single(ReadValidWith(original, replacement), DiagnosticCodes.WrongType);
    }

    [Theory]
    [InlineData("raio_m = 0.52", "raio_m = 3")]
    [InlineData("massa_kg = 11000", "massa_kg = 500.5")]
    [InlineData("nome = \"Ônibus Teste\"", "nome = \"   \"")]
    [InlineData("id = \"onibus-teste\"", "id = \"Ônibus Teste\"")]
    [InlineData("versao = \"1.0.0\"", "versao = \"1.0\"")]
    [InlineData("formato = 1", "formato = 99999999999")]
    [InlineData("folhas = [\"Porta2\"]", "folhas = []")]
    [InlineData("folhas = [\"Porta2\"]", "folhas = [\"a\", \"b\", \"c\"]")]
    [InlineData("arquivo = \"modelo.glb\"", "arquivo = \"modelo.fbx\"")]
    public void InvalidValueIsReported(string original, string replacement)
    {
        Single(ReadValidWith(original, replacement), DiagnosticCodes.InvalidValue);
    }

    [Fact]
    public void InvalidChoiceSuggestsTheClosestOption()
    {
        PackageDiagnostic diagnostic = Single(ReadValidWith("tipo = \"rigido\"", "tipo = \"rigida\""), DiagnosticCodes.InvalidValue);

        Assert.Equal("Você quis dizer \"rigido\"?", diagnostic.Suggestion);
        Assert.Contains("\"articulado\"", diagnostic.Message);
    }

    [Fact]
    public void InvalidChoiceFarFromEverythingHasNoSuggestion()
    {
        PackageDiagnostic diagnostic = Single(ReadValidWith("uso = \"saida\"", "uso = \"qualquer coisa\""), DiagnosticCodes.InvalidValue);

        Assert.Null(diagnostic.Suggestion);
    }

    [Fact]
    public void NewerFormatIsTheOnlyErrorReported()
    {
        ManifestReadResult result = ReadText(PackageFolder.ValidManifest.Replace("formato = 1", "formato = 2") + "\n[secao_nova]\nx = 1\n");

        PackageDiagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.UnsupportedFormat, diagnostic.Code);
        Assert.Equal(1, diagnostic.Line);
    }

    [Fact]
    public void NameWithLineBreakIsRejected()
    {
        PackageDiagnostic diagnostic = Single(ReadValidWith("nome = \"Ônibus Teste\"", "nome = \"Linha\\n[config]\""), DiagnosticCodes.InvalidValue);

        Assert.Contains("quebra de linha", diagnostic.Message);
    }

    [Fact]
    public void ChoiceIgnoresSurroundingSpaces()
    {
        ManifestReadResult result = ReadValidWith("tipo = \"rigido\"", "tipo = \" rigido \"");

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
    }

    [Fact]
    public void NodeStartingWithSeatPrefixIsReported()
    {
        ManifestReadResult result = ReadValidWith("prefixo = \"Banco\"", "prefixo = \"Roda\"");

        Assert.False(result.Succeeded);
        Assert.Equal(4, result.Diagnostics.Count(d => d.Code == DiagnosticCodes.DuplicateNode && d.Message.Contains("prefixo dos bancos")));
    }

    [Fact]
    public void ParseWithoutPackageDirectoryIsAProgrammingError()
    {
        Assert.Throws<System.ArgumentException>(() => PackageManifestReader.Parse(PackageFolder.ValidManifest, " "));
    }

    [Fact]
    public void UnreadableManifestBecomesADiagnostic()
    {
        using var folder = new PackageFolder();
        folder.WriteManifest(PackageFolder.ValidManifest);
        using var locked = new FileStream(Path.Combine(folder.Path, PackageManifestReader.FileName), FileMode.Open, FileAccess.Read, FileShare.None);

        PackageDiagnostic diagnostic = Single(PackageManifestReader.Read(folder.Path), DiagnosticCodes.FileNotFound);
        Assert.Equal("Não foi possível ler pacote.toml: o arquivo está em uso ou sumiu.", diagnostic.Message);
        Assert.DoesNotContain(folder.Path, diagnostic.Message);
    }

    [Fact]
    public void OutOfRangeMessageUsesDecimalPoint()
    {
        PackageDiagnostic diagnostic = Single(ReadValidWith("raio_m = 0.52", "raio_m = 1.25"), DiagnosticCodes.InvalidValue);

        Assert.Contains("vale 1.25, fora da faixa de 0.2 a 1.", diagnostic.Message);
    }

    [Theory]
    [InlineData("../fora.glb")]
    [InlineData("C:/Windows/fora.glb")]
    [InlineData("sub/../../fora.glb")]
    public void ModelPathOutsideThePackageIsRejected(string path)
    {
        Single(ReadValidWith("arquivo = \"modelo.glb\"", $"arquivo = \"{path}\""), DiagnosticCodes.UnsafePath);
    }

    [Fact]
    public void MissingModelFileIsReportedAtTheKey()
    {
        using var folder = new PackageFolder(withModel: false);
        folder.WriteManifest(PackageFolder.ValidManifest);

        PackageDiagnostic diagnostic = Single(PackageManifestReader.Read(folder.Path), DiagnosticCodes.FileNotFound);
        Assert.Equal(8, diagnostic.Line);
    }

    [Fact]
    public void ModelInSubfolderIsAccepted()
    {
        using var folder = new PackageFolder();
        Directory.CreateDirectory(Path.Combine(folder.Path, "sub"));
        File.Copy(Path.Combine(folder.Path, "modelo.glb"), Path.Combine(folder.Path, "sub", "m.glb"));
        folder.WriteManifest(PackageFolder.ValidManifest.Replace("arquivo = \"modelo.glb\"", "arquivo = \"sub/m.glb\""));

        Assert.True(PackageManifestReader.Read(folder.Path).Succeeded);
    }

    [Fact]
    public void NodeUsedTwiceIsReported()
    {
        PackageDiagnostic diagnostic = Single(ReadValidWith("no = \"Volante\"", "no = \"Roda.DE\""), DiagnosticCodes.DuplicateNode);

        Assert.Contains("Roda.DE", diagnostic.Message);
    }

    [Theory]
    [InlineData("articulado")]
    [InlineData("biarticulado")]
    public void ArticulatedChassisIsNotSupportedYet(string type)
    {
        Single(ReadValidWith("tipo = \"rigido\"", $"tipo = \"{type}\""), DiagnosticCodes.NotSupported);
    }

    [Fact]
    public void DottedKeyIsNotSupported()
    {
        Single(ReadValidWith("massa_kg = 11000", "massa_kg = 11000\nx.y = 1"), DiagnosticCodes.NotSupported);
    }

    [Fact]
    public void DuplicateKeyIsReportedInPortuguese()
    {
        PackageDiagnostic diagnostic = Single(ReadValidWith("massa_kg = 11000", "massa_kg = 11000\nmassa_kg = 12000"), DiagnosticCodes.DuplicateKey);

        Assert.Equal("\"chassi.massa_kg\" já foi definido na linha 12.", diagnostic.Message);
        Assert.Equal(13, diagnostic.Line);
    }

    [Fact]
    public void DuplicateSectionIsReported()
    {
        ManifestReadResult result = ReadText(PackageFolder.ValidManifest + "\n[bancos]\nprefixo = \"B\"\n");

        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.DuplicateKey && d.Message.StartsWith("\"bancos\""));
    }

    [Fact]
    public void DoorsWithSingleBracketsAreReported()
    {
        string withoutDoors = PackageFolder.ValidManifest.Split("[[portas]]")[0];
        ManifestReadResult result = ReadText(withoutDoors + "[portas]\nlado = \"direito\"\n");

        PackageDiagnostic diagnostic = Single(result, DiagnosticCodes.WrongType);
        Assert.Contains("[[portas]]", diagnostic.Message);
    }

    [Fact]
    public void TableWithDoubleBracketsIsReported()
    {
        PackageDiagnostic diagnostic = Single(ReadValidWith("[bancos]", "[[bancos]]"), DiagnosticCodes.WrongType);

        Assert.Contains("colchetes simples", diagnostic.Message);
    }

    [Fact]
    public void MoreThanSixDoorsOnOneSideIsRejected()
    {
        string doors = string.Concat(Enumerable.Range(3, 5).Select(i =>
            $"\n[[portas]]\nlado = \"direito\"\nfolhas = [\"P{i}\"]\nuso = \"ambas\"\n"));

        PackageDiagnostic diagnostic = Single(ReadText(PackageFolder.ValidManifest + doors), DiagnosticCodes.InvalidValue);
        Assert.Contains("6 portas", diagnostic.Message);
    }

    [Fact]
    public void IncompleteDoorIsSkippedWithError()
    {
        Single(ReadValidWith("uso = \"saida\"", ""), DiagnosticCodes.MissingRequired);
    }

    [Fact]
    public void AllProblemsAreReportedTogether()
    {
        string text = PackageFolder.ValidManifest
            .Replace("raio_m = 0.52", "raio_m = 9")
            .Replace("tipo = \"rigido\"", "tipo = \"xyz\"")
            .Replace("versao = \"1.0.0\"", "versao = \"v1\"");

        ManifestReadResult result = ReadText(text);

        Assert.False(result.Succeeded);
        Assert.Equal(3, result.Diagnostics.Count(d => d.Code == DiagnosticCodes.InvalidValue));
    }
}
