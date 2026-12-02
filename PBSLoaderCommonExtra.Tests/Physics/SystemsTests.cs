using System;
using System.Linq;
using PBSLoaderCommonExtra.Core.Physics;
using PBSLoaderCommonExtra.Core.Physics.Systems;
using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonExtra.Core.State.Simulation;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Physics;

public class SystemsTests
{
    const double Dt = 0.02;

    static readonly CoolingSection Cooling = new(83, 95, 97, 92, 2800, 300000, 105, 108, 120, 25);
    static readonly ElectricalSection Electrical = new(24, 170, 150, 25, 700);
    static readonly FuelSection Fuel = new(275, 205, 2.5);

    static PhysicsReadResult Parse(string sections) =>
        PhysicsManifestReader.Parse(PhysicsManifestReaderTests.Automatic.ReplaceLineEndings("\n") + "\n" + sections);

    static SystemsSimulation Systems(CoolingSection? cooling = null, ElectricalSection? electrical = null, FuelSection? fuel = null) =>
        new(cooling, electrical, fuel, 600);

    static SystemsInput Idle(double dt = Dt) => new(dt, true, 600, 60, 0.05, 0, 0, true, false);

    static SystemsInput FullLoad(double speedKmh = 30) => new(Dt, true, 1800, 1000, 1, 1, speedKmh, true, false);

    static void Run(SystemsSimulation systems, SystemsInput input, double seconds)
    {
        for (double t = 0; t < seconds; t += input.DeltaSeconds) systems.Step(input);
    }

    [Fact]
    public void SectionsAreReadWithDefaults()
    {
        PhysicsReadResult result = Parse("[arrefecimento]\n\n[eletrico]\n\n[combustivel]\ntanque_l = 275\n\n[ar]\n");

        Assert.Empty(result.Diagnostics);
        Assert.Equal(Cooling, result.Manifest!.Cooling);
        Assert.Equal(Electrical, result.Manifest.Electrical);
        Assert.Equal(Fuel, result.Manifest.Fuel);
        Assert.Equal(new AirSection(1, 1), result.Manifest.Air);
    }

    [Fact]
    public void AirFactorsAreRead()
    {
        PhysicsReadResult result = Parse("[ar]\ncompressor_fator = 2\nreservatorio_fator = 1.5\n");

        Assert.Empty(result.Diagnostics);
        Assert.Equal(new AirSection(2, 1.5), result.Manifest!.Air);
    }

    [Fact]
    public void SectionsAreOptional()
    {
        PhysicsManifest manifest = Parse("").Manifest!;

        Assert.Null(manifest.Cooling);
        Assert.Null(manifest.Electrical);
        Assert.Null(manifest.Fuel);
        Assert.Null(manifest.Air);
    }

    [Theory]
    [InlineData("[arrefecimento]\ntermostato_abre_c = 96", "acima de \"termostato_abre_c\"")]
    [InlineData("[arrefecimento]\nventoinha_desliga_c = 99", "acima de \"ventoinha_desliga_c\"")]
    [InlineData("[arrefecimento]\nreducao_c = 104", "acima de \"alarme_c\"")]
    [InlineData("[arrefecimento]\nalarme_c = 96\nreducao_c = 101\ncorte_c = 100", "acima de \"reducao_c\"")]
    [InlineData("[arrefecimento]\nalarme_c = 90", "acima de \"termostato_aberto_c\"")]
    [InlineData("[arrefecimento]\nradiador_kw_c = 0", "fora da faixa")]
    [InlineData("[eletrico]\ntensao_v = 18", "12 ou 24")]
    [InlineData("[eletrico]\nturbo = 1", "Chave desconhecida")]
    [InlineData("[combustivel]\nconsumo_g_kwh = 200", "Falta \"tanque_l\"")]
    [InlineData("[ar]\ncompressor_fator = 0.1", "fora da faixa")]
    [InlineData("[ar]\nturbo = 1", "Chave desconhecida")]
    public void InvalidSectionsAreReported(string sections, string fragment)
    {
        PhysicsReadResult result = Parse(sections);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains(fragment));
    }

    [Fact]
    public void WithoutSectionsNothingLimitsTheEngine()
    {
        SystemsSimulation systems = Systems();
        Run(systems, FullLoad(), 600);

        Assert.False(systems.SimulatesCooling);
        Assert.Equal(1, systems.ThrottleFactor);
        Assert.Equal(EngineBlock.None, systems.StartBlock);
        Assert.Equal(1, systems.FuelLevel);
        Assert.Equal(0, systems.FuelLiters);
        Assert.False(systems.Reserve);
        Assert.False(systems.Overheated);
        Assert.True(systems.FuelLPerH > 0);
    }

    [Fact]
    public void IdleWarmsUpSlowlyAndTheThermostatHoldsTheTemperature()
    {
        SystemsSimulation systems = Systems(Cooling);
        Run(systems, Idle(), 600);
        double afterTenMinutes = systems.TemperatureC;
        Run(systems, FullLoad(), 1800);

        Assert.InRange(afterTenMinutes, 35, 60);
        Assert.InRange(systems.TemperatureC, 83, 97);
        Assert.False(systems.Overheated);
        Assert.Equal(1, systems.ThrottleFactor);
    }

    [Fact]
    public void FanSwitchesWithHysteresis()
    {
        SystemsSimulation systems = Systems(Cooling);
        systems.Restore(97.5, 1, 1);
        systems.Step(Idle());
        Assert.True(systems.Fan);

        systems.Restore(94, 1, 1);
        systems.Step(Idle());
        Assert.True(systems.Fan);

        systems.Restore(91, 1, 1);
        systems.Step(Idle());
        Assert.False(systems.Fan);
    }

    [Fact]
    public void WeakRadiatorOverheatsDeratesAndShutsDownUntilItCools()
    {
        SystemsSimulation systems = Systems(Cooling with { RadiatorWPerC = 600 });
        Run(systems, FullLoad(speedKmh: 10), 900);

        Assert.True(systems.Overheated);
        Assert.True(systems.ShutdownLatched);
        Assert.Equal(0.5, systems.ThrottleFactor, 2);
        Assert.Equal(EngineBlock.Overheated, systems.RunBlock);
        Assert.Equal(EngineBlock.Overheated, systems.StartBlock);

        systems.Restore(110, 1, 1);
        Assert.False(systems.ShutdownLatched);
        Assert.Equal(1 - 0.5 * 2 / 12, systems.ThrottleFactor, 6);
    }

    [Fact]
    public void ShutdownLatchClearsFifteenDegreesBelowTheCut()
    {
        SystemsSimulation systems = Systems(Cooling);
        systems.Restore(121, 1, 1);
        Assert.True(systems.ShutdownLatched);

        var off = new SystemsInput(10, false, 0, 0, 0, 0, 0, false, false);
        systems.Step(off);
        Assert.True(systems.ShutdownLatched);
        while (systems.TemperatureC >= 105) systems.Step(off);
        Assert.False(systems.ShutdownLatched);
    }

    [Fact]
    public void EngineOffCoolsTowardAmbientWithoutTheFan()
    {
        SystemsSimulation systems = Systems(Cooling);
        systems.Restore(98, 1, 1);
        Run(systems, new SystemsInput(1, false, 0, 0, 0, 0, 0, false, false), 3600);

        Assert.False(systems.Fan);
        Assert.InRange(systems.TemperatureC, 25, 60);
    }

    [Fact]
    public void IdleConsumesTheIdleFlowAndFullLoadFollowsTheBsfc()
    {
        SystemsSimulation systems = Systems(fuel: Fuel);
        systems.Step(Idle());
        Assert.Equal(2.5, systems.FuelLPerH, 6);

        systems.Step(FullLoad());
        double power = 1000 * 1800 * Math.PI / 30;
        Assert.Equal(power * 205 / 3.6e9 / SystemsSimulation.DieselKgPerL * 3600, systems.FuelLPerH, 6);
    }

    [Fact]
    public void PartLoadCostsMorePerKilowatt()
    {
        SystemsSimulation systems = Systems(fuel: Fuel);
        systems.Step(new SystemsInput(Dt, true, 1800, 300, 0.3, 0.3, 30, true, false));
        double power = 300 * 1800 * Math.PI / 30;

        Assert.Equal(power * 205 * (1 + 0.6 * 0.49) / 3.6e9 / SystemsSimulation.DieselKgPerL * 3600, systems.FuelLPerH, 6);
    }

    [Fact]
    public void LiftingTheFootCutsTheInjectionAboveIdle()
    {
        SystemsSimulation systems = Systems(fuel: Fuel);
        systems.Step(new SystemsInput(Dt, true, 1500, -200, 0, 0, 40, true, false));

        Assert.Equal(0, systems.FuelLPerH);
    }

    [Fact]
    public void EmptyTankStopsTheEngineAndReserveLightsBefore()
    {
        SystemsSimulation systems = Systems(fuel: Fuel with { TankL = 20 });
        systems.Restore(25, 1, 0.12);
        Assert.False(systems.Reserve);
        Assert.Equal(2.4, systems.FuelLiters, 6);

        Run(systems, FullLoad(), 60);
        Assert.True(systems.Reserve);
        Run(systems, FullLoad(), 600);

        Assert.Equal(0, systems.FuelLevel);
        Assert.Equal(EngineBlock.NoFuel, systems.RunBlock);
        Assert.Equal(EngineBlock.NoFuel, systems.StartBlock);
    }

    [Fact]
    public void EngineOffBurnsNoFuel()
    {
        SystemsSimulation systems = Systems(fuel: Fuel);
        Run(systems, new SystemsInput(1, false, 0, 0, 0, 0, 0, true, false), 600);

        Assert.Equal(1, systems.FuelLevel);
        Assert.Equal(0, systems.FuelLPerH);
    }

    [Fact]
    public void AlternatorChargesWithWhatTheLoadLeaves()
    {
        SystemsSimulation systems = Systems(electrical: Electrical);
        systems.Restore(25, 0.5, 1);
        systems.Step(FullLoad());

        Assert.True(systems.Charging);
        Assert.Equal((11.4 + 0.7) * 2 + 125 * 0.012, systems.BatteryVoltage, 6);
        Assert.Equal(0.5 + 125 * Dt / 3600 / 170, systems.BatteryCharge, 9);
    }

    [Fact]
    public void RegulatorCapsTheVoltageWithABigAlternator()
    {
        SystemsSimulation systems = Systems(electrical: Electrical with { AlternatorA = 500 });
        systems.Step(FullLoad());

        Assert.Equal(28.2, systems.BatteryVoltage, 6);
    }

    [Fact]
    public void IgnitionOnWithTheEngineOffDrainsTheBattery()
    {
        SystemsSimulation systems = Systems(electrical: Electrical);
        Run(systems, new SystemsInput(10, false, 0, 0, 0, 0, 0, true, false), 3600);

        Assert.False(systems.Charging);
        Assert.Equal(1 - 25.0 / 170, systems.BatteryCharge, 6);
        Assert.True(systems.BatteryVoltage < (11.4 + 1.4 * systems.BatteryCharge) * 2);
    }

    [Fact]
    public void LowIdleAlternatorCannotCoverTheLoad()
    {
        SystemsSimulation systems = Systems(electrical: Electrical);
        systems.Step(Idle());

        Assert.False(systems.Charging);
        Assert.True(systems.BatteryCharge < 1);
    }

    [Fact]
    public void WeakBatteryCannotCrank()
    {
        SystemsSimulation systems = Systems(electrical: Electrical);
        systems.Restore(25, 0.15, 1);
        Assert.Equal(EngineBlock.WeakBattery, systems.StartBlock);
        Assert.Equal(EngineBlock.None, systems.RunBlock);

        systems.Restore(25, 0.4, 1);
        Assert.Equal(EngineBlock.None, systems.StartBlock);
    }

    [Fact]
    public void CrankingDrawsTheStarterCurrent()
    {
        SystemsSimulation systems = Systems(electrical: Electrical);
        systems.Step(new SystemsInput(1, false, 0, 0, 0, 0, 0, true, true));

        Assert.Equal(1 - 725.0 / 3600 / 170, systems.BatteryCharge, 9);
    }

    [Fact]
    public void RestoreClampsAndIgnoresNonFiniteValues()
    {
        SystemsSimulation systems = Systems(Cooling, Electrical, Fuel);
        systems.Restore(double.NaN, 3, -1);

        Assert.Equal(25, systems.TemperatureC);
        Assert.Equal(1, systems.BatteryCharge);
        Assert.Equal(0, systems.FuelLevel);
    }

    [Fact]
    public void InvalidStepChangesNothing()
    {
        SystemsSimulation systems = Systems(Cooling, Electrical, Fuel);
        systems.Step(FullLoad() with { DeltaSeconds = 0 });
        systems.Step(FullLoad() with { DeltaSeconds = double.NaN });
        systems.Step(FullLoad() with { EngineRpm = double.NaN, EngineTorqueNm = double.PositiveInfinity, Throttle = double.NaN, EngineLoad = double.NaN, SpeedKmh = double.NaN });

        Assert.True(double.IsFinite(systems.TemperatureC));
        Assert.Equal(1, systems.FuelLevel, 3);
        Assert.Equal(25, systems.TemperatureC, 1);
    }

    [Fact]
    public void BindingRestoresPublishesAndTakesOverTheTemperature()
    {
        StateRegistry registry = StateRegistry.Create(Array.Empty<ValueDefinition>());
        registry.Set(registry.IndexOf(BuiltInValues.EngineTemperature), 70);
        registry.Set(registry.IndexOf(BuiltInValues.BatteryCharge), 0.6);
        registry.Set(registry.IndexOf(BuiltInValues.FuelLevel), 0.05);
        var simulation = new BusSimulation(registry);
        SystemsSimulation systems = Systems(Cooling, Electrical, Fuel);

        var binding = new SystemsStateBinding(registry, systems, simulation);

        Assert.False(simulation.SimulatesEngineTemperature);
        Assert.Equal(70, systems.TemperatureC);
        Assert.Equal(0.6, systems.BatteryCharge);
        Assert.True(registry.GetFlag(registry.IndexOf(BuiltInValues.FuelReserve)));
        Assert.Equal(0.05 * 275, registry.Get(registry.IndexOf(BuiltInValues.FuelLiters)), 6);

        systems.Restore(100, 0.6, 0.05);
        systems.Step(FullLoad());
        binding.Publish();
        Assert.True(registry.GetFlag(registry.IndexOf(BuiltInValues.Fan)));
        Assert.True(registry.Get(registry.IndexOf(BuiltInValues.EngineTemperature)) > 99);
        Assert.True(registry.GetFlag(registry.IndexOf(BuiltInValues.Charging)));
        Assert.True(registry.Get(registry.IndexOf(BuiltInValues.FuelConsumption)) > 0);
        Assert.False(registry.GetFlag(registry.IndexOf(BuiltInValues.Overheated)));
        Assert.True(registry.Get(registry.IndexOf(BuiltInValues.BatteryVoltage)) > 24);
    }

    [Fact]
    public void WithoutCoolingTheSimpleModelKeepsTheTemperature()
    {
        StateRegistry registry = StateRegistry.Create(Array.Empty<ValueDefinition>());
        registry.Set(registry.IndexOf(BuiltInValues.EngineTemperature), 50);
        var simulation = new BusSimulation(registry);
        new SystemsStateBinding(registry, Systems(fuel: Fuel), simulation).Publish();

        Assert.True(simulation.SimulatesEngineTemperature);
        simulation.Step(1);
        Assert.True(registry.Get(registry.IndexOf(BuiltInValues.EngineTemperature)) < 50);
    }
}
