using System;
using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonExtra.Core.State.Simulation;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.State;

public class SimulationTests
{
    [Theory]
    [InlineData(100, 60, 60, 101)]
    [InlineData(0, -36, 100, 1)]
    [InlineData(5, 50, 0, 5)]
    [InlineData(5, 50, -1, 5)]
    [InlineData(5, double.NaN, 1, 5)]
    [InlineData(5, 50, double.PositiveInfinity, 5)]
    public void OdometerAddsDistance(double startKm, double speedKmh, double seconds, double expectedKm)
    {
        Assert.Equal(expectedKm, OdometerModel.Advance(startKm, speedKmh, seconds), 9);
    }

    [Fact]
    public void RunningEngineWarmsTowardsWorkingTemperature()
    {
        TemperatureModel model = TemperatureModel.Default;

        double afterOneConstant = model.Advance(20, true, 0, model.HeatingTimeConstantS);
        double afterLong = model.Advance(20, true, 0, 100 * model.HeatingTimeConstantS);

        Assert.Equal(88 - 68 * Math.Exp(-1), afterOneConstant, 6);
        Assert.Equal(88, afterLong, 6);
    }

    [Fact]
    public void ThrottleWarmsFaster()
    {
        TemperatureModel model = TemperatureModel.Default;

        Assert.True(model.Advance(20, true, 1, 60) > model.Advance(20, true, 0, 60));
        Assert.Equal(model.Advance(20, true, 1, 60), model.Advance(20, true, 5, 60));
        Assert.Equal(model.Advance(20, true, 0, 60), model.Advance(20, true, double.NaN, 60));
    }

    [Fact]
    public void StoppedEngineCoolsTowardsAmbient()
    {
        TemperatureModel model = TemperatureModel.Default;

        Assert.Equal(20 + 68 * Math.Exp(-1), model.Advance(88, false, 1, model.CoolingTimeConstantS), 6);
        Assert.Equal(20, model.Advance(88, false, 0, 30 * 24 * 3600.0), 6);
    }

    [Fact]
    public void ManySmallStepsMatchOneBigStep()
    {
        TemperatureModel model = TemperatureModel.Default;
        double stepped = 20;
        for (int i = 0; i < 600; i++) stepped = model.Advance(stepped, true, 0.5, 1);

        Assert.Equal(model.Advance(20, true, 0.5, 600), stepped, 6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(double.NaN)]
    public void InvalidStepKeepsTemperature(double seconds)
    {
        Assert.Equal(55, TemperatureModel.Default.Advance(55, true, 0, seconds));
        Assert.Equal(double.NaN, TemperatureModel.Default.Advance(double.NaN, true, 0, 10));
    }

    [Fact]
    public void BusSimulationAdvancesExtraValuesFromGameValues()
    {
        StateRegistry registry = StateRegistry.Create(Array.Empty<ValueDefinition>());
        var simulation = new BusSimulation(registry);
        registry.Set(registry.IndexOf("jogo.velocidade_kmh"), 72);
        registry.SetFlag(registry.IndexOf("jogo.motor"), true);

        for (int i = 0; i < 100; i++) simulation.Step(1);

        Assert.Equal(2, registry.Get(registry.IndexOf(BuiltInValues.Odometer)), 6);
        Assert.Equal(TemperatureModel.Default.Advance(20, true, 0, 100), registry.Get(registry.IndexOf(BuiltInValues.EngineTemperature)), 6);
    }

    [Fact]
    public void RestCoolsWithoutMovingTheOdometer()
    {
        StateRegistry registry = StateRegistry.Create(Array.Empty<ValueDefinition>());
        var simulation = new BusSimulation(registry, new TemperatureModel(10, 90, 100, 100));
        registry.Set(registry.IndexOf(BuiltInValues.EngineTemperature), 90);
        registry.Set(registry.IndexOf("jogo.velocidade_kmh"), 50);

        simulation.Rest(100);

        Assert.Equal(10 + 80 * Math.Exp(-1), registry.Get(registry.IndexOf(BuiltInValues.EngineTemperature)), 6);
        Assert.Equal(0, registry.Get(registry.IndexOf(BuiltInValues.Odometer)));
    }

    [Theory]
    [InlineData(0, 88, 0, 1)]
    [InlineData(20, 88, 420, -1)]
    [InlineData(double.NaN, 88, 420, 1)]
    [InlineData(20, double.PositiveInfinity, 420, 1)]
    [InlineData(20, 88, double.PositiveInfinity, 1)]
    [InlineData(20, 88, 420, double.NaN)]
    public void InvalidModelParametersThrow(double ambient, double working, double heating, double cooling)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TemperatureModel(ambient, working, heating, cooling));
    }

    [Fact]
    public void LongFrameIsCappedToOneSecond()
    {
        StateRegistry registry = StateRegistry.Create(Array.Empty<ValueDefinition>());
        var simulation = new BusSimulation(registry);
        registry.Set(registry.IndexOf(BuiltInValues.GameSpeed), 3600);

        simulation.Step(20);

        Assert.Equal(BusSimulation.MaxStepSeconds, registry.Get(registry.IndexOf(BuiltInValues.Odometer)), 9);
    }
}
