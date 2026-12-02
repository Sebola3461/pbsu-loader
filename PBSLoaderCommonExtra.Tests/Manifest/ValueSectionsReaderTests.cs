using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.State;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Manifest;

public class ValueSectionsReaderTests
{
    static ManifestReadResult ReadWith(string sections)
    {
        using var folder = new PackageFolder();
        return PackageManifestReader.Parse(PackageFolder.ValidManifest + "\n" + sections, folder.Path);
    }

    [Fact]
    public void ManifestDeclaresStatesAndParameters()
    {
        string sections = """
            [[estado]]
            nome = "luz.salao"
            inicial = true
            salvar = true

            [[parametro]]
            nome = "combustivel"
            unidade = "%"
            inicial = 80
            minimo = 0
            maximo = 100
            salvar = true

            [[parametro]]
            nome = "contador"
            """;

        ManifestReadResult result = ReadWith(sections);

        Assert.Empty(result.Diagnostics);
        var values = result.Manifest!.Values;
        Assert.Equal(ValueDefinition.Flag("luz.salao", ValueOrigin.Package, true, true), values[0]);
        Assert.Equal(ValueDefinition.Number("combustivel", ValueOrigin.Package, "%", 80, 0, 100, true), values[1]);
        Assert.Equal(double.NegativeInfinity, values[2].Minimum);
        Assert.Equal(0, values[2].Initial);
        Assert.False(values[2].Persist);
    }

    [Fact]
    public void ManifestWithoutValuesHasAnEmptyList()
    {
        Assert.Empty(ReadWith("").Manifest!.Values);
    }

    [Theory]
    [InlineData("minimo = 5\nmaximo = 10", 5)]
    [InlineData("minimo = -10\nmaximo = -2", -2)]
    public void MissingInitialStartsAtZeroInsideTheRange(string range, double expected)
    {
        ManifestReadResult result = ReadWith($"[[parametro]]\nnome = \"pressao.ar\"\n{range}");

        Assert.Empty(result.Diagnostics);
        Assert.Equal(expected, result.Manifest!.Values[0].Initial);
    }

    [Theory]
    [InlineData("[[estado]]\nnome = \"Luz Salao\"", "minúsculas")]
    [InlineData("[[estado]]\nnome = \"jogo.farol_extra\"", "jogo.")]
    [InlineData("[[estado]]\nnome = \"ou\"", "palavra das expressões")]
    [InlineData("[[parametro]]\nnome = \"verdadeiro\"", "palavra das expressões")]
    [InlineData("[[estado]]\nnome = \"motor.temperatura_c\"", "já existe")]
    [InlineData("[[estado]]\nnome = \"a\"\n\n[[parametro]]\nnome = \"a\"", "já existe")]
    [InlineData("[[parametro]]\nnome = \"x\"\nminimo = 10\nmaximo = 5", "maior que")]
    [InlineData("[[parametro]]\nnome = \"x\"\nminimo = 0\nmaximo = 5\ninicial = 9", "fora da faixa")]
    [InlineData("[[estado]]\nnome = \"x\"\ninicial = 1", "true ou false")]
    [InlineData("[[estado]]\nnome = \"x\"\nlixo = 1", "desconhecida")]
    [InlineData("[estado]\nnome = \"x\"", "colchetes duplos")]
    public void InvalidValueSectionsAreReported(string sections, string fragment)
    {
        ManifestReadResult result = ReadWith(sections);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains(fragment));
    }

    [Fact]
    public void UnknownSectionSuggestsValueSections()
    {
        ManifestReadResult result = ReadWith("[[parametros]]\nnome = \"x\"");

        Assert.Contains(result.Diagnostics, d => d.Suggestion == "Você quis dizer [parametro]?");
    }
}
