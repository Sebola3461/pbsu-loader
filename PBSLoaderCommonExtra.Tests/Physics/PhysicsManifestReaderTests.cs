using System;
using System.IO;
using System.Linq;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Physics;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Physics;

public class PhysicsManifestReaderTests
{
    public const string Automatic = """
        formato = 1

        [motor]
        marcha_lenta_rpm = 650
        corte_rpm = 2300
        inercia_kgm2 = 3
        torque = [[600, 700], [1000, 1150], [1600, 1150], [2000, 950], [2300, 700]]

        [cambio]
        tipo = "automatico"
        relacoes = [3.36, 1.91, 1.42, 1.0, 0.72, 0.62]
        re = 4.24
        sobe_leve_kmh = [12, 22, 33, 45, 58]
        sobe_fundo_kmh = [18, 30, 45, 60, 75]

        [conversor]
        multiplicacao_estol = 2.2
        rpm_estol = 1800

        [retarder]
        niveis = 4
        torque_max_nm = 3000

        [diferencial]
        relacao = 4.8

        [freios]
        torque_max_nm = 30000
        """;

    const string Manual = """
        formato = 1

        [motor]
        marcha_lenta_rpm = 700
        corte_rpm = 2600
        torque = [[500, 500], [1400, 900], [2700, 600]]
        freio_motor = [[700, 30], [2600, 120]]

        [cambio]
        tipo = "manual"
        relacoes = [6.5, 3.5, 2.1, 1.3, 1.0]
        re = 6.0

        [embreagem]
        torque_max_nm = 2200

        [diferencial]
        relacao = 5.1
        """;

    static PhysicsReadResult Parse(string text) => PhysicsManifestReader.Parse(text);

    // O .gitattributes grava .cs com CRLF; os trechos procurados usam \n.
    static string Replace(string text, string from, string to)
    {
        string normalized = text.ReplaceLineEndings("\n");
        Assert.Contains(from, normalized);
        return normalized.Replace(from, to);
    }

    [Fact]
    public void AutomaticGearboxIsRead()
    {
        PhysicsReadResult result = Parse(Automatic);

        Assert.Empty(result.Diagnostics);
        PhysicsManifest physics = result.Manifest!;
        Assert.Equal(650, physics.Engine.IdleRpm);
        Assert.Equal(new CurvePoint(1000, 1150), physics.Engine.Torque[1]);
        Assert.Equal(new[] { new CurvePoint(650, 46), new CurvePoint(2300, 172.5) }, physics.Engine.EngineBrake);
        Assert.Equal(GearboxType.Automatic, physics.Gearbox.Type);
        Assert.Equal(6, physics.Gearbox.Ratios.Count);
        AutomaticShift shift = physics.Gearbox.Shift!;
        Assert.Equal((0.4, 0.7, true), (shift.ShiftSeconds, shift.DownshiftFactor, shift.Kickdown));
        Assert.Equal(new double[] { 12, 22, 33, 45, 58 }, shift.UpshiftLightKmh);
        Assert.Equal(new double[] { 18, 30, 45, 60, 75 }, shift.UpshiftFullKmh);
        Assert.Equal(new ConverterSection(2.2, 1800, 0.85, 2), physics.Converter);
        Assert.Null(physics.Clutch);
        Assert.Equal(new RetarderSection(4, 3000), physics.Retarder);
        Assert.Equal(4.8, physics.FinalDriveRatio);
        Assert.Equal(new BrakesSection(30000, null), physics.Brakes);
    }

    [Fact]
    public void ManualGearboxIsRead()
    {
        PhysicsReadResult result = Parse(Manual);

        Assert.Empty(result.Diagnostics);
        PhysicsManifest physics = result.Manifest!;
        Assert.Equal(GearboxType.Manual, physics.Gearbox.Type);
        Assert.Null(physics.Gearbox.Shift);
        Assert.Null(physics.Converter);
        Assert.Equal(new ClutchSection(2200), physics.Clutch);
        Assert.Equal(2.5, physics.Engine.InertiaKgm2);
        Assert.Equal(new CurvePoint(2600, 120), physics.Engine.EngineBrake[1]);
        Assert.Null(physics.Retarder);
        Assert.Null(physics.Brakes);
    }

    [Fact]
    public void SingleGearAutomaticNeedsNoShiftSpeeds()
    {
        string text = Replace(Automatic, "relacoes = [3.36, 1.91, 1.42, 1.0, 0.72, 0.62]", "relacoes = [1.0]");
        text = Replace(text, "sobe_leve_kmh = [12, 22, 33, 45, 58]\n", "");
        text = Replace(text, "sobe_fundo_kmh = [18, 30, 45, 60, 75]\n", "");
        text = Replace(text, "multiplicacao_estol = 2.2", "multiplicacao_estol = 2.2\ntrava_desde_marcha = 1");

        PhysicsReadResult result = Parse(text);

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.Empty(result.Manifest!.Gearbox.Shift!.UpshiftLightKmh);
    }

    [Theory]
    [InlineData("corte_rpm = 2300", "corte_rpm = 800", "200 rpm acima")]
    [InlineData("[600, 700], [1000, 1150]", "[1000, 700], [1000, 1150]", "crescentes, sem repetir")]
    [InlineData("[2000, 950], [2300, 700]", "[2000, 950], [2200, 700]", "cobrir da marcha lenta ao corte")]
    [InlineData("torque = [[600, 700]", "freio_motor = [[900, 10], [800, 20]]\ntorque = [[600, 700]", "\"freio_motor\" precisam ser crescentes")]
    [InlineData("relacoes = [3.36, 1.91", "relacoes = [1.91, 3.36", "decrescentes")]
    [InlineData("sobe_leve_kmh = [12, 22", "sobe_leve_kmh = [22, 12", "\"sobe_leve_kmh\" precisam ser crescentes")]
    [InlineData("sobe_fundo_kmh = [18, 30", "sobe_fundo_kmh = [10, 30", "maior ou igual")]
    [InlineData("sobe_leve_kmh = [12, 22, 33, 45, 58]", "sobe_leve_kmh = [12, 22]", "o aceito é de 5 a 5")]
    [InlineData("rpm_estol = 1800", "rpm_estol = 600", "acima da marcha lenta")]
    [InlineData("rpm_estol = 1800", "rpm_estol = 1800\ntrava_desde_marcha = 7", "entre 1 e 6")]
    [InlineData("niveis = 4", "niveis = 11", "entre 1 e 10")]
    [InlineData("tipo = \"automatico\"", "tipo = \"automatica\"", "não aceita")]
    [InlineData("formato = 1", "formato = 2", "não é suportado")]
    [InlineData("relacao = 4.8", "relacao = 40", "fora da faixa")]
    [InlineData("re = 4.24", "re = \"x\"", "precisa ser um número")]
    [InlineData("torque = [[600, 700]", "torque = [[600, 700, 1]", "uma lista de pares")]
    [InlineData("torque = [[600, 700]", "torque = [[600, \"a\"]", "uma lista de pares")]
    [InlineData("torque = [[600, 700]", "torque = [[600, 99999]", "fora da faixa")]
    [InlineData("torque = [[600, 700]", "torque = [[-5, 700]", "fora da faixa")]
    [InlineData("relacoes = [3.36", "relacoes = [\"a\"", "só aceita números")]
    [InlineData("relacoes = [3.36", "relacoes = [99", "fora da faixa")]
    [InlineData("relacoes = [3.36, 1.91, 1.42, 1.0, 0.72, 0.62]", "relacoes = 3", "uma lista de números")]
    [InlineData("torque = [[600, 700], [1000, 1150], [1600, 1150], [2000, 950], [2300, 700]]", "torque = 5", "uma lista de pares")]
    [InlineData("[diferencial]", "[diferenciais]", "Seção desconhecida")]
    [InlineData("[freios]", "[[freios]]", "colchetes simples")]
    [InlineData("inercia_kgm2 = 3", "inercia_kgm2 = 3\nturbo = true", "Chave desconhecida")]
    public void InvalidValuesAreReported(string from, string to, string fragment)
    {
        PhysicsReadResult result = Parse(Replace(Automatic, from, to));

        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains(fragment));
    }

    [Theory]
    [InlineData("[conversor]\nmultiplicacao_estol = 2.2\nrpm_estol = 1800", "[embreagem]\ntorque_max_nm = 2000", "Falta a seção [conversor]")]
    [InlineData("[retarder]", "[embreagem]\ntorque_max_nm = 2000\n\n[retarder]", "não combina com tipo = \"automatico\"")]
    public void CouplingMustMatchTheGearbox(string from, string to, string fragment)
    {
        PhysicsReadResult result = Parse(Replace(Automatic, from, to));

        Assert.Contains(result.Diagnostics, d => d.Message.Contains(fragment));
    }

    [Fact]
    public void ManualRejectsAutomaticKeysAndConverter()
    {
        string text = Replace(Manual, "re = 6.0", "re = 6.0\nhisterese = 0.6\nkickdown = false");
        text += "\n[conversor]\nmultiplicacao_estol = 2\nrpm_estol = 1500\n";

        PhysicsReadResult result = Parse(text);

        Assert.Contains(result.Diagnostics, d => d.Message == "\"histerese\" só vale com tipo = \"automatico\".");
        Assert.Contains(result.Diagnostics, d => d.Message == "\"kickdown\" só vale com tipo = \"automatico\".");
        Assert.Contains(result.Diagnostics, d => d.Message.Contains("[conversor] não combina com tipo = \"manual\""));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == DiagnosticCodes.UnknownKey);
    }

    [Fact]
    public void NewerFormatStopsBeforeCheckingKeys()
    {
        PhysicsReadResult result = Parse(Replace(Automatic, "formato = 1", "formato = 2\nversao_fisica = 3"));

        Assert.Equal(DiagnosticCodes.UnsupportedFormat, result.Diagnostics.Single().Code);
    }

    [Fact]
    public void WrongGearboxTypeDoesNotFlagAutomaticKeysAsUnknown()
    {
        PhysicsReadResult result = Parse(Replace(Automatic, "tipo = \"automatico\"", "tipo = \"automatica\""));

        Assert.DoesNotContain(result.Diagnostics, d => d.Code == DiagnosticCodes.UnknownKey);
    }

    [Fact]
    public void InvalidGearboxStillReportsCouplingErrors()
    {
        string text = Replace(Automatic, "relacoes = [3.36, 1.91, 1.42, 1.0, 0.72, 0.62]", "relacoes = 3");
        text = Replace(text, "rpm_estol = 1800", "rpm_estol = 99999\nlixo = 1");
        text += "\n[embreagem]\ntorque_max_nm = 1\n";

        PhysicsReadResult result = Parse(text);

        Assert.Contains(result.Diagnostics, d => d.Message.Contains("\"rpm_estol\"") && d.Message.Contains("fora da faixa"));
        Assert.Contains(result.Diagnostics, d => d.Message.Contains("\"lixo\""));
        Assert.Contains(result.Diagnostics, d => d.Message.Contains("\"torque_max_nm\" em [embreagem]"));
    }

    [Fact]
    public void LockGearWithWrongTypeIsNotReplacedByTheDefault()
    {
        PhysicsReadResult result = Parse(Replace(Automatic, "rpm_estol = 1800", "rpm_estol = 1800\ntrava_desde_marcha = \"2\""));

        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.WrongType);
    }

    [Fact]
    public void MissingSectionsAreReported()
    {
        PhysicsReadResult result = Parse("formato = 1\n");

        Assert.Contains(result.Diagnostics, d => d.Message == "Falta a seção [motor].");
        Assert.Contains(result.Diagnostics, d => d.Message == "Falta a seção [cambio].");
        Assert.Contains(result.Diagnostics, d => d.Message == "Falta a seção [diferencial].");
        Assert.False(result.Missing);
    }

    [Fact]
    public void BrokenTomlIsReported()
    {
        PhysicsReadResult result = Parse("formato = = 1");

        Assert.Null(result.Manifest);
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.TomlSyntax);
    }

    [Fact]
    public void ReadFromFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "extra-fisica-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            PhysicsReadResult missing = PhysicsManifestReader.Read(folder);
            Assert.True(missing.Missing);
            Assert.Empty(missing.Diagnostics);

            string path = Path.Combine(folder, PhysicsManifestReader.FileName);
            File.WriteAllText(path, Automatic);
            Assert.True(PhysicsManifestReader.Read(folder).Succeeded);

            File.WriteAllText(path, new string('#', 70 * 1024));
            PhysicsReadResult tooLarge = PhysicsManifestReader.Read(folder);
            Assert.False(tooLarge.Missing);
            Assert.Equal(DiagnosticCodes.FileTooLarge, tooLarge.Diagnostics.Single().Code);

            File.Delete(path);
            Directory.CreateDirectory(path);
            PhysicsReadResult folderInstead = PhysicsManifestReader.Read(folder);
            Assert.False(folderInstead.Missing);
            Assert.Contains("é uma pasta", folderInstead.Diagnostics.Single().Message);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
