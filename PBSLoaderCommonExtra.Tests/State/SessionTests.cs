using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonExtra.Core.State.Persistence;
using PBSLoaderCommonExtra.Core.State.Session;
using PBSLoaderCommonExtra.Core.State.Simulation;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.State;

public class SessionTests
{
    static readonly DateTimeOffset Now = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);

    static readonly ValueDefinition[] PackageValues = { ValueDefinition.Flag("luz.salao", ValueOrigin.Package, persist: true) };

    static Dictionary<string, Func<double>> AllGameReaders(double speed = 0) =>
        BuiltInValues.Game.ToDictionary(d => d.Name, d => d.Name == BuiltInValues.GameSpeed ? () => speed : (Func<double>)(() => 0));

    [Fact]
    public void BindingCopiesEveryGameValue()
    {
        StateRegistry registry = StateRegistry.Create(Array.Empty<ValueDefinition>());
        Dictionary<string, Func<double>> readers = AllGameReaders(speed: 42);
        readers[BuiltInValues.GameEngine] = () => 1;

        new GameValueBinding(registry, readers).Copy();

        Assert.Equal(42, registry.Get(registry.IndexOf(BuiltInValues.GameSpeed)));
        Assert.True(registry.GetFlag(registry.IndexOf(BuiltInValues.GameEngine)));
    }

    [Theory]
    [InlineData("nao.existe")]
    [InlineData(BuiltInValues.Odometer)]
    public void BindingRejectsNamesThatAreNotGameValues(string name)
    {
        StateRegistry registry = StateRegistry.Create(Array.Empty<ValueDefinition>());
        Dictionary<string, Func<double>> readers = AllGameReaders();
        readers[name] = () => 0;

        Assert.Throws<ArgumentException>(() => new GameValueBinding(registry, readers));
    }

    [Fact]
    public void BindingRequiresAReaderForEveryGameValue()
    {
        StateRegistry registry = StateRegistry.Create(Array.Empty<ValueDefinition>());
        Dictionary<string, Func<double>> readers = AllGameReaders();
        readers.Remove("jogo.farol");

        Assert.Contains("jogo.farol", Assert.Throws<ArgumentException>(() => new GameValueBinding(registry, readers)).Message);
    }

    [Fact]
    public void StartRestoresAndCoolsForTheTimeTheGameWasClosed()
    {
        JsonElement saved = JsonSerializer.SerializeToElement(new SavedState
        {
            Format = 1,
            SavedAtUnixSeconds = Now.ToUnixTimeSeconds() - 3600,
            Values = new() { [BuiltInValues.EngineTemperature] = 88, [BuiltInValues.Odometer] = 12.5, ["luz.salao"] = 1 },
        });

        BusStateSession session = BusStateSession.Start(PackageValues, saved, Now);

        StateRegistry registry = session.Registry;
        Assert.Equal(RestoreStatus.Restored, session.Restore.Status);
        Assert.Equal(12.5, registry.Get(registry.IndexOf(BuiltInValues.Odometer)));
        Assert.True(registry.GetFlag(registry.IndexOf("luz.salao")));
        Assert.Equal(TemperatureModel.Default.Advance(88, false, 0, 3600), registry.Get(registry.IndexOf(BuiltInValues.EngineTemperature)), 6);
    }

    [Fact]
    public void TickAsksToSaveEveryIntervalOfRealTime()
    {
        BusStateSession session = BusStateSession.Start(PackageValues, default, Now);

        var saves = Enumerable.Range(0, 25).Select(_ => session.Tick(0, 1)).ToList();

        Assert.Equal(2, saves.Count(s => s));
        Assert.True(saves[9]);
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidRealTimeDoesNotMoveTheSaveCadence(double invalid)
    {
        BusStateSession session = BusStateSession.Start(PackageValues, default, Now);
        for (int i = 0; i < 19; i++) session.Tick(0, 0.5);

        Assert.False(session.Tick(0, invalid));
        Assert.False(session.Tick(0, 0.4));
        Assert.True(session.Tick(0, 0.2));
    }

    [Fact]
    public void TickAdvancesTheSimulationWithGameTime()
    {
        BusStateSession session = BusStateSession.Start(PackageValues, default, Now);
        StateRegistry registry = session.Registry;
        registry.Set(registry.IndexOf(BuiltInValues.GameSpeed), 36);

        for (int i = 0; i < 100; i++) session.Tick(1, 0);

        Assert.Equal(1, registry.Get(registry.IndexOf(BuiltInValues.Odometer)), 9);
    }

    [Fact]
    public void CaptureIsBlockedWhenTheSaveIsFromANewerVersion()
    {
        BusStateSession newer = BusStateSession.Start(PackageValues, JsonDocument.Parse("{\"formato\": 9}").RootElement, Now);
        BusStateSession fresh = BusStateSession.Start(PackageValues, default, Now);

        Assert.Null(newer.Capture(Now));
        Assert.Equal(Now.ToUnixTimeSeconds(), fresh.Capture(Now)!.SavedAtUnixSeconds);
    }

    [Fact]
    public void PeriodicCaptureSkipsWhenNothingSavedChanged()
    {
        BusStateSession session = BusStateSession.Start(PackageValues, default, Now);
        StateRegistry registry = session.Registry;

        Assert.NotNull(session.Capture(Now, onlyIfChanged: true));
        registry.Set(registry.IndexOf("jogo.rpm"), 900);
        Assert.Null(session.Capture(Now, onlyIfChanged: true));
        Assert.NotNull(session.Capture(Now));

        registry.SetFlag(registry.IndexOf("luz.salao"), true);
        Assert.NotNull(session.Capture(Now, onlyIfChanged: true));
        Assert.Null(session.Capture(Now, onlyIfChanged: true));
    }
}
