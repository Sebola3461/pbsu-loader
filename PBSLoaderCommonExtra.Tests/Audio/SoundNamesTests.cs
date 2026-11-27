using System;
using System.IO;
using PBSLoaderCommonExtra.Core.Audio;
using PBSLoaderCommonExtra.Core.State;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Audio;

public sealed class SoundNamesTests : IDisposable
{
    const string Engine = "a8b4b462-b379-4e1f-adc2-0bf6c81b3dc8";
    readonly string _folder = Path.Combine(Path.GetTempPath(), "extra-names-" + Guid.NewGuid().ToString("N"));

    public SoundNamesTests() => Directory.CreateDirectory(Path.Combine(_folder, "som"));

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void GuidLinesBecomeNamesBothWays()
    {
        SoundNames names = SoundNames.Parse("{" + Engine + "} event:/truck/engine/engine\r\n{e3504ea4-e791-43dd-af0b-beb87e487892} bus:/\n" +
                                            "lixo\n{nao-e-guid} event:/x\n{1315eda7-1829-4dd8-9d1a-176f65637ab2}\n{1315eda7-1829-4dd8-9d1a-176f65637ab3} sem caminho\n");

        Assert.Equal(2, names.Count);
        Assert.Equal("event:/truck/engine/engine", names.PathOf(Guid.Parse(Engine)));
        Assert.Equal(Guid.Parse("e3504ea4-e791-43dd-af0b-beb87e487892"), names.IdOf("bus:/"));
        Assert.Null(names.PathOf(Guid.NewGuid()));
        Assert.Null(names.IdOf("event:/nada"));
    }

    [Fact]
    public void FolderJoinsGuidsFilesAndSkipsHugeOnes()
    {
        string som = Path.Combine(_folder, "som");
        File.WriteAllText(Path.Combine(som, "motor.bank.guids"), "{" + Engine + "} event:/truck/engine/engine\n");
        File.WriteAllText(Path.Combine(som, "GUIDs.txt"), "{e3504ea4-e791-43dd-af0b-beb87e487892} bus:/\n");
        File.WriteAllText(Path.Combine(som, "outro.txt"), "{7634e744-ae11-4c23-b008-0c46d685a141} event:/ignorado\n");
        File.WriteAllText(Path.Combine(som, "grande.guids"), new string('x', (int)SoundNames.MaxFileBytes + 1));

        SoundNames names = SoundNames.FromFolder(som);

        Assert.Equal(2, names.Count);
        Assert.Same(SoundNames.Empty, SoundNames.FromFolder(Path.Combine(_folder, "nada")));
        Assert.Same(SoundNames.Empty, SoundNames.FromFolder(_folder));
    }

    [Theory]
    [InlineData("master.bank", true)]
    [InlineData("Master.strings.bank", false)]
    public void TheMasterBankIsDetectedInAnyCase(string bank, bool expected)
    {
        File.WriteAllText(Path.Combine(_folder, "som", bank), "x");
        File.WriteAllText(Path.Combine(_folder, "som", "GUIDs.txt"), "{" + Engine + "} event:/truck/engine/engine\n");

        SoundManifest manifest = SoundManifestReader.Read(_folder, Array.Empty<ValueDefinition>()).Manifest!;

        Assert.Equal(expected, manifest.HasMasterBank);
        Assert.Equal(1, manifest.Names!.Count);
    }

    [Fact]
    public void SoundTomlAlsoCarriesTheNames()
    {
        File.WriteAllText(Path.Combine(_folder, "som", "master.bank"), "x");
        File.WriteAllText(Path.Combine(_folder, "som", "a.bank.guids"), "{" + Engine + "} event:/truck/engine/engine\n");
        File.WriteAllText(Path.Combine(_folder, SoundManifestReader.FileName), "formato = 1\n");

        Assert.Equal(1, SoundManifestReader.Read(_folder, Array.Empty<ValueDefinition>()).Manifest!.Names!.Count);
    }

    [Theory]
    [InlineData("event:/truck/engine/exhaust", SoundRole.Engine)]
    [InlineData("event:/truck/engine/turbo", SoundRole.Engine)]
    [InlineData("event:/truck/horn/horn_01", SoundRole.Horn)]
    [InlineData("event:/truck/horn_air/air_horn_04", SoundRole.Horn)]
    [InlineData("event:/truck/effects/reverse", SoundRole.Reverse)]
    [InlineData("event:/truck/effects/air_gear", SoundRole.GearShift)]
    [InlineData("event:/truck/effects/air_cutoff", SoundRole.AirCutoff)]
    [InlineData("event:/truck/effects/air_brake", SoundRole.BrakeRelease)]
    [InlineData("event:/truck/noise/aero_noise", SoundRole.Rolling)]
    [InlineData("event:/interior/blinker_on", SoundRole.Indicator)]
    [InlineData("event:/interior/blinker_off", SoundRole.IndicatorOff)]
    [InlineData("event:/interior/stick_park_brake", SoundRole.HandbrakeApply)]
    [InlineData("event:/interior/stick_park_brake_off", SoundRole.HandbrakeRelease)]
    public void ScsEventNamesHaveRoles(string path, SoundRole role) => Assert.Equal(role, SoundConventions.RoleOf(path));

    [Theory]
    [InlineData("event:/truck/effects/gear_grind")]
    [InlineData("event:/truck/noise/rain_noise")]
    [InlineData("event:/x/123")]
    public void OtherScsEventsAreLeftAlone(string path) => Assert.Null(SoundConventions.RoleOf(path));

    static SoundSignals Signals(bool engine = false, bool inside = true, bool horn = false, int gear = 0, bool indicator = false,
        bool handbrake = false, bool compressor = false) =>
        new(engine, 800, 0.5, 0.5, 0, 0, 30, gear, 0.8, inside, 900, false, indicator, handbrake, false, compressor, 600, 2400, horn);

    [Fact]
    public void ScsParametersReadPlayOutsideAndAeroSpeed()
    {
        Assert.Equal(SoundSignal.Play, SoundConventions.SignalOf("play"));
        Assert.Equal(SoundSignal.Outside, SoundConventions.SignalOf("cabin_out"));
        Assert.Equal(SoundSignal.SpeedKmh, SoundConventions.SignalOf("aero_speed"));
        Assert.Equal(1, SoundConventions.ToParameter(SoundSignal.Play, Signals(engine: true), 0, 1));
        Assert.Equal(0, SoundConventions.ToParameter(SoundSignal.Play, Signals(), 0, 1));
        Assert.Equal(0, SoundConventions.ToParameter(SoundSignal.Outside, Signals(), 0, 1));
        Assert.Equal(1, SoundConventions.ToParameter(SoundSignal.Outside, Signals(inside: false), 0, 1));
    }

    [Fact]
    public void HornAndReversePlayWhileOn()
    {
        var horn = new AutoSoundLogic(SoundRole.Horn);
        var reverse = new AutoSoundLogic(SoundRole.Reverse);
        Assert.Equal(default, horn.Update(Signals()));
        Assert.True(horn.Update(Signals(horn: true)).Start);
        Assert.True(horn.Update(Signals()).Stop);
        Assert.True(reverse.Update(Signals(gear: -1)).Start);
        Assert.True(reverse.Update(Signals(gear: 1)).Stop);
    }

    [Theory]
    [InlineData(SoundRole.IndicatorOff)]
    [InlineData(SoundRole.HandbrakeRelease)]
    [InlineData(SoundRole.AirCutoff)]
    public void FallingEdgesFireOnce(SoundRole role)
    {
        var logic = new AutoSoundLogic(role);
        logic.Update(Signals(indicator: true, handbrake: true, compressor: true));
        Assert.True(logic.Update(Signals()).Fire);
        Assert.False(logic.Update(Signals()).Fire);
    }

    [Fact]
    public void HandbrakeApplyFiresOnlyWhenPulled()
    {
        var logic = new AutoSoundLogic(SoundRole.HandbrakeApply);
        logic.Update(Signals());
        Assert.True(logic.Update(Signals(handbrake: true)).Fire);
        Assert.False(logic.Update(Signals()).Fire);
    }
}

public sealed class UnnamedEventTests
{
    [Theory]
    [InlineData(new[] { "load", "brake", "rpm", "play" }, false, SoundRole.Engine)]
    [InlineData(new[] { "load", "rpm", "play" }, false, SoundRole.Engine)]
    [InlineData(new[] { "play", "turbo" }, false, SoundRole.Engine)]
    [InlineData(new[] { "retarder", "trans_rpm" }, false, SoundRole.Retarder)]
    public void ScsTemplateEventsAreRecognizedByTheirParameters(string[] parameters, bool oneShot, SoundRole role) =>
        Assert.Equal(role, SoundConventions.RoleFromParameters(parameters, oneShot));

    [Theory]
    [InlineData(new[] { "rpm", "play" }, true)]
    [InlineData(new[] { "rpm" }, false)]
    [InlineData(new[] { "aero_wnd", "cabin_rot" }, false)]
    [InlineData(new string[0], false)]
    public void OthersAreNot(string[] parameters, bool oneShot) => Assert.Null(SoundConventions.RoleFromParameters(parameters, oneShot));
}
