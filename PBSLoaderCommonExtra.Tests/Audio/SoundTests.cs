using System;
using System.IO;
using System.Linq;
using PBSLoaderCommonExtra.Core.Audio;
using PBSLoaderCommonExtra.Core.State;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Audio;

public sealed class SoundTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), "extra-som-" + Guid.NewGuid().ToString("N"));

    static readonly ValueDefinition[] Values = { ValueDefinition.Flag("painel.chave", ValueOrigin.Package) };

    const string Valid = """
        formato = 1
        bancos = ["som/Master.bank", "som/Motor.bank"]
        silenciar_motor_do_jogo = false

        [[evento]]
        nome = "event:/Motor"
        quando = "jogo.motor"
        parametros = ["RPM = jogo.rpm * 3", "Load = jogo.acelerador * 2 - 1"]
        no = "Motor"
        volume_interno = 0.5

        [[evento]]
        nome = "event:/Bip"
        disparo = "painel.chave"
        """;

    public SoundTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "som"));
        File.WriteAllText(Path.Combine(_folder, "som", "Master.bank"), "x");
        File.WriteAllText(Path.Combine(_folder, "som", "Motor.bank"), "x");
    }

    public void Dispose() => Directory.Delete(_folder, true);

    SoundReadResult Read(string text)
    {
        File.WriteAllText(Path.Combine(_folder, SoundManifestReader.FileName), text);
        return SoundManifestReader.Read(_folder, Values);
    }

    [Fact]
    public void ValidSoundIsRead()
    {
        SoundReadResult result = Read(Valid);

        Assert.Empty(result.Diagnostics);
        SoundManifest sound = result.Manifest!;
        Assert.Equal(new[] { "som/Master.bank", "som/Motor.bank" }, sound.Banks);
        Assert.False(sound.MuteGameEngine);
        SoundEventSection engine = sound.Events[0];
        Assert.Equal(("event:/Motor", "jogo.motor", (string?)null, "Motor", 0.5, 1.0),
            (engine.Path, engine.While, engine.Trigger, engine.Node, engine.InsideVolume, engine.OutsideVolume));
        Assert.Equal(new[] { new SoundParameter("RPM", "jogo.rpm * 3"), new SoundParameter("Load", "jogo.acelerador * 2 - 1") }, engine.Parameters);
        Assert.Equal("painel.chave", sound.Events[1].Trigger);
    }

    [Fact]
    public void MissingFileMeansNoSound()
    {
        Directory.Delete(Path.Combine(_folder, "som"), true);
        SoundReadResult result = SoundManifestReader.Read(_folder, Values);

        Assert.True(result.Missing);
        Assert.Null(result.Manifest);
    }

    [Theory]
    [InlineData("formato = 2\nbancos = [\"som/Master.bank\"]", "não é suportado")]
    [InlineData("formato = 1\nbancos = [\"som/Master.txt\"]", "não é um .bank")]
    [InlineData("formato = 1\nbancos = [\"../Master.bank\"]", "dentro da pasta do pacote")]
    [InlineData("formato = 1\nbancos = [\"som/Nada.bank\"]", "não existe")]
    [InlineData("formato = 1\nbancos = [\"som/Master.bank\"]\n\n[motor]\n", "Seção desconhecida")]
    [InlineData("formato = 1\nbancos = [\"som/Master.bank\"]\n\n[[evento]]\nnome = \"Motor\"\nquando = \"1\"", "event:/")]
    [InlineData("formato = 1\nbancos = [\"som/Master.bank\"]\n\n[[evento]]\nnome = \"event:/A\"", "não dos dois")]
    [InlineData("formato = 1\nbancos = [\"som/Master.bank\"]\n\n[[evento]]\nnome = \"event:/A\"\nquando = \"1\"\ndisparo = \"1\"", "não dos dois")]
    [InlineData("formato = 1\nbancos = [\"som/Master.bank\"]\n\n[[evento]]\nnome = \"event:/A\"\nquando = \"nada\"", "Expressão inválida")]
    [InlineData("formato = 1\nbancos = [\"som/Master.bank\"]\n\n[[evento]]\nnome = \"event:/A\"\ndisparo = \"nada\"", "Expressão inválida")]
    [InlineData("formato = 1\nbancos = [\"som/Master.bank\"]\n\n[[evento]]\nnome = \"event:/A\"\nquando = \"1\"\nparametros = [\"RPM\"]", "NOME = expressão")]
    [InlineData("formato = 1\nbancos = [\"som/Master.bank\"]\n\n[[evento]]\nnome = \"event:/A\"\nquando = \"1\"\nparametros = [\"RPM = jogo.rpmm\"]", "Expressão inválida")]
    [InlineData("formato = 1\nbancos = [", "")]
    public void InvalidSoundIsReported(string text, string fragment)
    {
        SoundReadResult result = Read(text);

        Assert.Null(result.Manifest);
        Assert.False(result.Missing);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains(fragment));
    }

    [Fact]
    public void HugeBankIsRefused()
    {
        using (FileStream stream = File.Create(Path.Combine(_folder, "som", "Grande.bank")))
            stream.SetLength(SoundManifestReader.MaxBankBytes + 1);

        Assert.Contains(Read("formato = 1\nbancos = [\"som/Grande.bank\"]").Diagnostics, d => d.Message.Contains("passa de"));
    }

    [Fact]
    public void ContinuousEventStartsAndStopsWithTheStateAndFeedsParameters()
    {
        StateRegistry registry = StateRegistry.Create(Values);
        SoundEventSection section = Read(Valid).Manifest!.Events[0];
        var logic = new SoundEventLogic(section, registry);

        Assert.Equal(default, logic.Update());
        registry.SetFlag(registry.IndexOf(BuiltInValues.GameEngine), true);
        registry.Set(registry.IndexOf("jogo.rpm"), 600);
        registry.Set(registry.IndexOf(BuiltInValues.GameThrottle), 1);
        Assert.Equal(new SoundCommand(true, false, false), logic.Update());
        Assert.Equal(new[] { 1800.0, 1.0 }, logic.ParameterValues);
        Assert.Equal(default, logic.Update());
        registry.SetFlag(registry.IndexOf(BuiltInValues.GameEngine), false);
        Assert.Equal(new SoundCommand(false, true, false), logic.Update());
    }

    [Fact]
    public void TriggerFiresOnlyOnTheRisingEdge()
    {
        StateRegistry registry = StateRegistry.Create(Values);
        int key = registry.IndexOf("painel.chave");
        registry.SetFlag(key, true);
        var logic = new SoundEventLogic(Read(Valid).Manifest!.Events[1], registry);

        Assert.False(logic.Update().Fire);
        registry.SetFlag(key, false);
        Assert.False(logic.Update().Fire);
        registry.SetFlag(key, true);
        Assert.True(logic.Update().Fire);
        Assert.False(logic.Update().Fire);
    }

    [Fact]
    public void DivisionByZeroInAParameterGivesZero()
    {
        StateRegistry registry = StateRegistry.Create(Values);
        var section = new SoundEventSection("event:/A", "1", null, new[] { new SoundParameter("X", "1 / jogo.rpm") }, null, 1, 1);
        var logic = new SoundEventLogic(section, registry);
        registry.Set(registry.IndexOf("jogo.rpm"), 2);
        logic.Update();
        registry.Set(registry.IndexOf("jogo.rpm"), 0);
        logic.Update();

        Assert.Equal(0, logic.ParameterValues.Single());
        Assert.Throws<ArgumentException>(() => new SoundEventLogic(section with { While = "nada" }, registry));
    }
}
