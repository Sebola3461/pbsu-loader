using System.IO;
using System.Linq;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Manifest;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Manifest;

public class PartsManifestTests
{
    const string Trailer = """

        [[parte]]
        massa_kg = 7000
        prefixo = "Reboque"
        roda_esquerda = "Reboque.E"
        roda_direita = "Reboque.D"
        junta = "Junta"
        """;

    const string SecondTrailer = """

        [[parte]]
        massa_kg = 6000
        prefixo = "Terceira"
        roda_esquerda = "Terceira.E"
        roda_direita = "Terceira.D"
        junta = "Junta2"
        """;

    static ManifestReadResult Read(string chassis, string parts)
    {
        using var folder = new PackageFolder();
        folder.WriteManifest(PackageFolder.ValidManifest.Replace("tipo = \"rigido\"", chassis) + parts);
        return PackageManifestReader.Read(folder.Path);
    }

    [Fact]
    public void ArticulatedReadsThePartAndTheTraction()
    {
        ManifestReadResult result = Read("tipo = \"articulado\"\ntracao = \"puxador\"", Trailer);

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.Equal(new ChassisSection(ChassisType.Articulated, 11000, Traction.Puller), result.Manifest!.Chassis);
        Assert.Equal(new PartSection(7000, "Reboque", "Reboque.E", "Reboque.D", "Junta"), Assert.Single(result.Manifest.Parts!));
    }

    [Fact]
    public void ArticulatedIsAPusherByDefault()
    {
        ManifestReadResult result = Read("tipo = \"articulado\"", Trailer);

        Assert.Equal(Traction.Pusher, result.Manifest!.Chassis.Traction);
    }

    [Fact]
    public void BiArticulatedIsAlwaysAPuller()
    {
        ManifestReadResult result = Read("tipo = \"biarticulado\"", Trailer + SecondTrailer);

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.Equal(Traction.Puller, result.Manifest!.Chassis.Traction);
        Assert.Equal(new[] { "Reboque", "Terceira" }, result.Manifest.Parts!.Select(p => p.NodePrefix));
    }

    [Fact]
    public void BiArticulatedRejectsAPusher()
    {
        ManifestReadResult result = Read("tipo = \"biarticulado\"\ntracao = \"empurrador\"", Trailer + SecondTrailer);

        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.NotSupported && d.Message.Contains("puxador"));
        Assert.False(result.Succeeded);
    }

    [Fact]
    public void RigidRejectsTraction()
    {
        ManifestReadResult result = Read("tipo = \"rigido\"\ntracao = \"puxador\"", "");

        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.InvalidValue && d.Message.Contains("tracao"));
    }

    [Theory]
    [InlineData("tipo = \"articulado\"", "", 1, 0)]
    [InlineData("tipo = \"biarticulado\"", Trailer, 2, 1)]
    [InlineData("tipo = \"rigido\"", Trailer, 0, 1)]
    public void PartCountMustMatchTheChassis(string chassis, string parts, int expected, int found)
    {
        ManifestReadResult result = Read(chassis, parts);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.InvalidValue && d.Message.Contains($"precisa de {expected} [[parte]]")
            && d.Message.EndsWith($"há {found}."));
    }

    [Fact]
    public void PartWithMissingKeyIsAnError()
    {
        ManifestReadResult result = Read("tipo = \"articulado\"", Trailer.Replace("junta = \"Junta\"", ""));

        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains("junta"));
    }

    [Fact]
    public void PartNodesCannotRepeatOtherNodes()
    {
        ManifestReadResult result = Read("tipo = \"articulado\"", Trailer.Replace("\"Reboque.E\"", "\"Roda.DE\""));

        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.DuplicateNode && d.Message.Contains("Roda.DE"));
    }
}
