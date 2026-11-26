using System;
using System.IO;
using PBSLoaderCommonExtra.Core.Audio;
using PBSLoaderCommonExtra.Core.State;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Audio;

public sealed class SoundConventionTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), "extra-conv-" + Guid.NewGuid().ToString("N"));

    public SoundConventionTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, true);

    static SoundSignals Signals(bool engine = false, double rpm = 0, double load = 0, double speed = 0, int gear = 0, bool doors = false,
        bool indicator = false, bool handbrake = false, bool fan = false, bool compressor = false, double retarder = 0, double brake = 0) =>
        new(engine, rpm, load, 0.5, brake, retarder, speed, gear, 0.8, true, 900, doors, indicator, handbrake, fan, compressor, 600, 2400);

    [Theory]
    [InlineData("event:/Onibus/Motor", SoundRole.Engine)]
    [InlineData("event:/bus/ENGINE", SoundRole.Engine)]
    [InlineData("event:/Character/Door Open", SoundRole.DoorOpen)]
    [InlineData("event:/a/porta-fechar", SoundRole.DoorClose)]
    [InlineData("event:/a/Freio de mão", SoundRole.Handbrake)]
    [InlineData("event:/a/Alívio Freio", SoundRole.BrakeRelease)]
    [InlineData("Ventoinha", SoundRole.Fan)]
    public void EventRolesComeFromTheLastPathSegment(string path, SoundRole role) => Assert.Equal(role, SoundConventions.RoleOf(path));

    [Fact]
    public void UnknownEventHasNoRole() => Assert.Null(SoundConventions.RoleOf("event:/Vehicles/Car Engine"));

    [Theory]
    [InlineData("RPM", SoundSignal.Rpm)]
    [InlineData("Load", SoundSignal.Load)]
    [InlineData("Pressão Ar", SoundSignal.Air)]
    [InlineData("trans_rpm", SoundSignal.TransmissionRpm)]
    [InlineData("Interno", SoundSignal.Inside)]
    public void ParametersComeFromTheirNames(string name, SoundSignal signal) => Assert.Equal(signal, SoundConventions.SignalOf(name));

    [Fact]
    public void UnknownParameterIsIgnored() => Assert.Null(SoundConventions.SignalOf("play"));

    [Fact]
    public void FractionsAreScaledToTheParameterRangeAndRealValuesClamped()
    {
        SoundSignals s = Signals(rpm: 2500, load: 0.25, speed: -40, gear: 3);

        Assert.Equal(-0.5, SoundConventions.ToParameter(SoundSignal.Load, s, -1, 1), 6);
        Assert.Equal(2000, SoundConventions.ToParameter(SoundSignal.Rpm, s, 0, 2000));
        Assert.Equal(40, SoundConventions.ToParameter(SoundSignal.SpeedKmh, s, 0, 200));
        Assert.Equal(3, SoundConventions.ToParameter(SoundSignal.Gear, s, 0, 10));
        Assert.Equal(1, SoundConventions.ToParameter(SoundSignal.Inside, s, 0, 1));
        Assert.Equal(0.8, SoundConventions.ToParameter(SoundSignal.Air, s, 0, 1), 6);
        Assert.Equal(0.5, SoundConventions.ToParameter(SoundSignal.Throttle, s, 0, 1), 6);
        Assert.Equal(900, SoundConventions.ToParameter(SoundSignal.TransmissionRpm, s, 0, 3000));
        Assert.Equal(0.25, SoundConventions.ToParameter(SoundSignal.Turbo, s, 0, 1), 6);
        Assert.Equal(0, SoundConventions.ToParameter(SoundSignal.Brake, s, 0, 1));
        Assert.Equal(0, SoundConventions.ToParameter(SoundSignal.Retarder, s, 0, 1));
        Assert.Equal(0, SoundConventions.ToParameter(SoundSignal.Load, s with { Load = double.NaN }, 0, 1));
        Assert.Equal(5, SoundConventions.ToParameter(SoundSignal.Gear, s with { Gear = 5 }, 1, 0));
    }

    [Theory]
    [InlineData(SoundRole.Engine)]
    [InlineData(SoundRole.Fan)]
    [InlineData(SoundRole.Compressor)]
    [InlineData(SoundRole.Rolling)]
    [InlineData(SoundRole.Retarder)]
    public void ContinuousRolesStartAndStop(SoundRole role)
    {
        var logic = new AutoSoundLogic(role);
        Assert.Equal(role, logic.Role);
        Assert.Equal(default, logic.Update(Signals()));

        SoundSignals on = Signals(engine: true, fan: true, compressor: true, speed: 20, retarder: 0.5);
        Assert.Equal(new SoundCommand(true, false, false), logic.Update(on));
        Assert.Equal(default, logic.Update(on));
        Assert.Equal(new SoundCommand(false, true, false), logic.Update(Signals()));
    }

    [Theory]
    [InlineData(SoundRole.Start)]
    [InlineData(SoundRole.DoorOpen)]
    [InlineData(SoundRole.Indicator)]
    [InlineData(SoundRole.Handbrake)]
    [InlineData(SoundRole.GearShift)]
    public void OneShotsFireOnTheRisingEdgeButNotOnTheFirstFrame(SoundRole role)
    {
        var logic = new AutoSoundLogic(role);
        SoundSignals on = Signals(engine: true, doors: true, indicator: true, handbrake: true, gear: 2);

        Assert.False(logic.Update(on).Fire);
        Assert.False(logic.Update(Signals()).Fire && role is not (SoundRole.Handbrake or SoundRole.GearShift));
        Assert.True(logic.Update(on).Fire);
        Assert.False(logic.Update(on).Fire);
    }

    [Theory]
    [InlineData(SoundRole.Stop)]
    [InlineData(SoundRole.DoorClose)]
    public void FallingOneShotsFireWhenTheStateEnds(SoundRole role)
    {
        var logic = new AutoSoundLogic(role);
        logic.Update(Signals(engine: true, doors: true));

        Assert.True(logic.Update(Signals()).Fire);
    }

    [Fact]
    public void BrakeReleaseNeedsAPressFirst()
    {
        var logic = new AutoSoundLogic(SoundRole.BrakeRelease);
        logic.Update(Signals());
        Assert.False(logic.Update(Signals(brake: 0)).Fire);
        logic.Update(Signals(brake: 0.6));
        Assert.False(logic.Update(Signals(brake: 0.2)).Fire);
        Assert.True(logic.Update(Signals(brake: 0)).Fire);
        Assert.False(logic.Update(Signals(brake: 0)).Fire);
    }

    [Fact]
    public void BanksAreDiscoveredMasterFirst()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "som"));
        foreach (string name in new[] { "Vehicles.bank", "Master.strings.bank", "Master.bank", "Ambiente.bank", "leia.txt" })
            File.WriteAllText(Path.Combine(_folder, "som", name), "x");

        Assert.Equal(new[] { "som/Master.bank", "som/Master.strings.bank", "som/Ambiente.bank", "som/Vehicles.bank" },
            SoundManifestReader.DiscoverBanks(_folder));
        Assert.Empty(SoundManifestReader.DiscoverBanks(Path.Combine(_folder, "nada")));
    }

    [Fact]
    public void WithoutSoundTomlTheBanksFolderMakesAnAutomaticSound()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "som"));
        File.WriteAllText(Path.Combine(_folder, "som", "Master.bank"), "x");

        SoundReadResult result = SoundManifestReader.Read(_folder, Array.Empty<ValueDefinition>());

        Assert.False(result.Missing);
        Assert.Equal(new SoundManifest(new[] { "som/Master.bank" }, Array.Empty<SoundEventSection>()) with { Banks = result.Manifest!.Banks, Events = result.Manifest.Events },
            result.Manifest);
        Assert.True(result.Manifest.Automatic);
    }

    [Fact]
    public void SoundTomlWithoutBanksUsesTheFolderAndCanTurnOffTheConvention()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "som"));
        File.WriteAllText(Path.Combine(_folder, "som", "Master.bank"), "x");
        File.WriteAllText(Path.Combine(_folder, SoundManifestReader.FileName), "formato = 1\nautomatico = false\n");

        SoundReadResult result = SoundManifestReader.Read(_folder, Array.Empty<ValueDefinition>());

        Assert.Equal(new[] { "som/Master.bank" }, result.Manifest!.Banks);
        Assert.False(result.Manifest.Automatic);
    }

    [Fact]
    public void SoundTomlWithNoBanksAnywhereIsAnError()
    {
        File.WriteAllText(Path.Combine(_folder, SoundManifestReader.FileName), "formato = 1\n");

        SoundReadResult result = SoundManifestReader.Read(_folder, Array.Empty<ValueDefinition>());

        Assert.Null(result.Manifest);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains("Nenhum banco"));
    }

    [Fact]
    public void RolesTableNamesEventsOutsideTheConvention()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "som"));
        File.WriteAllText(Path.Combine(_folder, "som", "Master.bank"), "x");
        File.WriteAllText(Path.Combine(_folder, SoundManifestReader.FileName),
            "formato = 1\n[papeis]\nmotor = \"event:/Vehicles/Car Engine\"\n\"Porta Abrir\" = \"event:/x/abre\"\n");

        SoundReadResult result = SoundManifestReader.Read(_folder, Array.Empty<ValueDefinition>());

        Assert.Equal("event:/Vehicles/Car Engine", result.Manifest!.Roles![SoundRole.Engine]);
        Assert.Equal("event:/x/abre", result.Manifest.Roles[SoundRole.DoorOpen]);
    }

    [Theory]
    [InlineData("buzina = \"event:/a\"", "não é um papel")]
    [InlineData("motor = \"Car Engine\"", "event:/")]
    public void BadRolesAreReported(string line, string fragment)
    {
        File.WriteAllText(Path.Combine(_folder, SoundManifestReader.FileName), "formato = 1\nbancos = [\"a.bank\"]\n[papeis]\n" + line + "\n");

        SoundReadResult result = SoundManifestReader.Read(_folder, Array.Empty<ValueDefinition>());

        Assert.Null(result.Manifest);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains(fragment));
    }
}
