using System;
using System.Collections.Generic;
using System.Linq;
using PBSLoaderCommonExtra.Core.Physics;
using PBSLoaderCommonExtra.Core.Physics.Powertrain;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Physics;

public class PowertrainTests
{
    const double Dt = 0.02;

    static PhysicsManifest Physics(string text = PhysicsManifestReaderTests.Automatic) => PhysicsManifestReader.Parse(text).Manifest!;

    static PhysicsManifest ManualPhysics() => Physics("""
        formato = 1

        [motor]
        marcha_lenta_rpm = 650
        corte_rpm = 2300
        torque = [[600, 700], [1000, 1150], [1600, 1150], [2000, 950], [2300, 700]]

        [cambio]
        tipo = "manual"
        relacoes = [6.5, 3.5, 2.1, 1.3, 1.0]
        re = 6.0

        [embreagem]
        torque_max_nm = 2500

        [diferencial]
        relacao = 4.8
        """);

    // Ônibus de 15 t, roda de 0,5 m, rolamento e arrasto aerodinâmico; fecha o ciclo eixo → torque → velocidade.
    sealed class TestBus
    {
        const double Mass = 15000, Radius = 0.5;
        readonly double _finalDrive;
        public double SpeedMs;

        public TestBus(double finalDrive) => _finalDrive = finalDrive;

        public double ShaftW => SpeedMs / Radius * _finalDrive;
        public double SpeedKmh => SpeedMs * 3.6;

        public void Apply(double driveTorque)
        {
            double force = driveTorque * _finalDrive / Radius;
            double resist = Mass * 9.81 * 0.01 * Math.Sign(SpeedMs) + 0.5 * 1.2 * 7 * SpeedMs * Math.Abs(SpeedMs);
            SpeedMs += (force - resist) / Mass * Dt;
        }
    }

    static PowertrainInput Input(TestBus bus, double throttle, GearSelector selector = GearSelector.Drive, bool running = true,
        int manualGear = 0, double clutch = 0, int retarder = 0) =>
        new(Dt, bus.ShaftW, bus.SpeedKmh, throttle, running, selector, manualGear, clutch, retarder);

    static List<PowertrainOutput> Drive(PowertrainSimulation sim, TestBus bus, double seconds, Func<double, PowertrainInput> input)
    {
        var outputs = new List<PowertrainOutput>();
        for (double t = 0; t < seconds; t += Dt)
        {
            PowertrainOutput output = sim.Step(input(t));
            bus.Apply(output.DriveTorqueNm);
            outputs.Add(output);
        }

        return outputs;
    }

    [Fact]
    public void EngineCurveAndGovernors()
    {
        var engine = new EngineModel(Physics().Engine);

        Assert.Equal(700, engine.FullLoadTorque(100));
        Assert.Equal(925, engine.FullLoadTorque(800));
        Assert.Equal(700, engine.FullLoadTorque(9000));
        Assert.Equal(0, engine.EffectiveThrottle(1000, 1, running: false));
        Assert.Equal(0, engine.EffectiveThrottle(engine.CutoffRpm + EngineModel.GovernorBandRpm, 1, true));
        Assert.Equal(0.1, engine.EffectiveThrottle(engine.IdleRpm, 0, true), 6);
        Assert.Equal(0.6, engine.EffectiveThrottle(1500, 0.6, true), 6);
        Assert.Equal(-engine.FrictionTorque(1500), engine.NetTorque(1500, 0), 6);
        Assert.Equal(engine.FullLoadTorque(1500), engine.NetTorque(1500, 1), 6);
    }

    [Fact]
    public void ConverterIsCalibratedByStallRpm()
    {
        PhysicsManifest physics = Physics();
        var engine = new EngineModel(physics.Engine);
        var converter = new TorqueConverterModel(physics.Converter!, engine);
        double stallW = 1800 * TorqueConverterModel.RpmToRadPerSec;

        Assert.Equal(engine.FullLoadTorque(1800), converter.PumpTorque(stallW, 0), 6);
        Assert.Equal(2.2, converter.TorqueRatio(0), 6);
        Assert.Equal(1.6, converter.TorqueRatio(0.425), 6);
        Assert.Equal(1, converter.TorqueRatio(0.9));
        Assert.Equal(converter.PumpTorque(stallW, 0) * 2.2, converter.TurbineTorque(stallW, 0), 6);
        Assert.True(converter.TurbineTorque(100, 150) < 0);
        Assert.Equal(converter.PumpTorque(100, 150), converter.TurbineTorque(100, 150));
        Assert.Equal(0, converter.TurbineTorque(0, 0));
    }

    [Fact]
    public void ShiftScheduleInterpolatesAndHoldsHysteresis()
    {
        var schedule = new ShiftSchedule(Physics().Gearbox.Shift!, 6);

        Assert.Equal(15, schedule.UpshiftKmh(1, 0.5), 6);
        Assert.Equal(12 * 0.7, schedule.DownshiftKmh(2, 0), 6);
        Assert.Equal(2, schedule.Target(1, 13, 0, 6));
        Assert.Equal(1, schedule.Target(1, 13, 1, 6));
        Assert.Equal(2, schedule.Target(2, 10, 0, 6));
        Assert.Equal(1, schedule.Target(2, 8, 0, 6));
        Assert.Equal(2, schedule.Target(3, 25, 1, 6));
        Assert.Equal(3, schedule.Target(3, 25, 0.5, 6));
        Assert.Equal(3, schedule.Target(3, 29, 1, 6));
        Assert.Equal(3, schedule.Target(3, 60, 0, 2));
        Assert.Equal(2, schedule.Target(3, 25, 0, 2));
        Assert.Equal(6, schedule.Target(6, 80, 0, 2));
        Assert.Equal(2, schedule.Target(2, 60, 0, 2));
        Assert.Equal(1, schedule.GearForSpeed(5, 6));
        Assert.Equal(6, schedule.GearForSpeed(-80, 6));
        Assert.Equal(2, schedule.GearForSpeed(80, 2));
        Assert.Equal(0.4, schedule.ShiftSeconds);
    }

    [Fact]
    public void EnteringDriveWhileMovingPicksAGearForTheSpeed()
    {
        var sim = new PowertrainSimulation(Physics());
        sim.SetEngineRpm(700);
        var bus = new TestBus(4.8) { SpeedMs = 80 / 3.6 };

        sim.Step(Input(bus, 0, GearSelector.Neutral));
        PowertrainOutput output = sim.Step(Input(bus, 0, GearSelector.Drive));

        Assert.Equal(6, output.Gear);
    }

    [Theory]
    [InlineData(GearSelector.Reverse, 50)]
    [InlineData(GearSelector.Drive, -10)]
    public void OppositeDirectionStaysInNeutral(GearSelector selector, double speedKmh)
    {
        var sim = new PowertrainSimulation(Physics());
        sim.SetEngineRpm(700);
        var bus = new TestBus(4.8) { SpeedMs = speedKmh / 3.6 };

        PowertrainOutput output = sim.Step(Input(bus, 0.5, selector));

        Assert.Equal(0, output.Gear);
        Assert.Equal(0, output.DriveTorqueNm);
    }

    [Fact]
    public void ManualReverseWhileRollingForwardStaysInNeutral()
    {
        var sim = new PowertrainSimulation(ManualPhysics());
        sim.SetEngineRpm(1000);
        var bus = new TestBus(4.8) { SpeedMs = 30 / 3.6 };

        Assert.Equal(0, sim.Step(Input(bus, 0.5, manualGear: -1)).Gear);
    }

    [Fact]
    public void ManualInGearWithEngineOffHoldsAgainstRollingBack()
    {
        var sim = new PowertrainSimulation(ManualPhysics());
        var rollingBack = new TestBus(4.8) { SpeedMs = -0.3 };

        PowertrainOutput output = sim.Step(Input(rollingBack, 0, running: false, manualGear: 1, clutch: 0));

        Assert.True(output.DriveTorqueNm >= 0);
        Assert.False(output.ConverterLocked);
    }

    [Fact]
    public void PressingTheClutchWhileBrakingUncouplesTheEngine()
    {
        PhysicsManifest physics = ManualPhysics();
        var sim = new PowertrainSimulation(physics);
        sim.SetEngineRpm(650);
        var bus = new TestBus(physics.FinalDriveRatio);
        Drive(sim, bus, 6, t => Input(bus, 0.8, manualGear: 1, clutch: Math.Clamp(1 - t / 3, 0, 1)));
        Assert.True(sim.Step(Input(bus, 0.3, manualGear: 1)).ConverterLocked);

        PowertrainOutput last = default;
        for (int i = 0; i < 200; i++)
        {
            bus.SpeedMs = Math.Max(0, bus.SpeedMs - 0.1);
            last = sim.Step(Input(bus, 0, manualGear: 1, clutch: 0.97));
        }

        Assert.False(last.ConverterLocked);
        Assert.False(last.Stalled);
        Assert.InRange(last.EngineRpm, 550, 800);
    }

    [Fact]
    public void ChangingManualGearUnlocksTheClutch()
    {
        PhysicsManifest physics = ManualPhysics();
        var sim = new PowertrainSimulation(physics);
        sim.SetEngineRpm(650);
        var bus = new TestBus(physics.FinalDriveRatio);
        Drive(sim, bus, 6, t => Input(bus, 0.8, manualGear: 1, clutch: Math.Clamp(1 - t / 3, 0, 1)));
        double rpmBefore = sim.EngineRpm;

        PowertrainOutput output = sim.Step(Input(bus, 0.3, manualGear: 3));

        Assert.False(output.ConverterLocked);
        Assert.True(Math.Abs(output.EngineRpm - rpmBefore) < 300);
    }

    [Fact]
    public void StalledEngineNeedsANewStart()
    {
        var sim = new PowertrainSimulation(ManualPhysics());
        sim.SetEngineRpm(650);
        var heldBus = new TestBus(4.8);
        for (int i = 0; i < 100; i++) sim.Step(Input(heldBus, 0, manualGear: 1));

        PowertrainOutput clutchIn = default;
        for (int i = 0; i < 100; i++) clutchIn = sim.Step(Input(heldBus, 1, manualGear: 1, clutch: 1));
        Assert.True(clutchIn.Stalled);
        Assert.True(clutchIn.EngineRpm < 100);

        sim.Step(Input(heldBus, 0, running: false, clutch: 1));
        PowertrainOutput restarted = sim.Step(Input(heldBus, 0, manualGear: 0, clutch: 1));
        Assert.False(restarted.Stalled);
        Assert.InRange(restarted.EngineRpm, 600, 700);
    }

    [Fact]
    public void NewSimulationStartsTheEngineWhenIgnitionIsOn()
    {
        var sim = new PowertrainSimulation(Physics());

        PowertrainOutput output = sim.Step(Input(new TestBus(4.8), 0, GearSelector.Neutral));

        Assert.InRange(output.EngineRpm, 600, 700);
        Assert.False(output.Stalled);
    }

    // Roda patinando: a transmissão é só um eixo leve, integrado de forma explícita a 50 Hz como o VPP faz.
    static List<double> SpinFreeShaft(double inertiaPassedToModel)
    {
        const double shaftInertia = 0.44;
        var sim = new PowertrainSimulation(Physics());
        sim.SetEngineRpm(600);
        double shaftW = 0;
        var speeds = new List<double>();
        for (int i = 0; i < 250; i++)
        {
            var input = new PowertrainInput(Dt, shaftW, 0, 1, true, GearSelector.Drive, 0, 0, 0, inertiaPassedToModel);
            shaftW += sim.Step(input).DriveTorqueNm / shaftInertia * Dt;
            speeds.Add(shaftW);
        }

        return speeds;
    }

    [Fact]
    public void FreeSpinningDrivelineDivergesWithoutDamping()
    {
        List<double> speeds = SpinFreeShaft(0);

        Assert.Contains(speeds, w => !double.IsFinite(w) || Math.Abs(w) > 1000);
    }

    [Fact]
    public void DampingKeepsAFreeSpinningDrivelineBounded()
    {
        List<double> speeds = SpinFreeShaft(0.44);

        Assert.All(speeds, w => Assert.True(double.IsFinite(w) && w >= -1 && w < 120, $"eixo em {w:0.0} rad/s"));
        Assert.True(speeds[^1] > 30);
    }

    [Fact]
    public void ShaftLimitFollowsTheEngagedGear()
    {
        PhysicsManifest physics = Physics();
        var sim = new PowertrainSimulation(physics);
        sim.SetEngineRpm(700);
        var bus = new TestBus(4.8);

        PowertrainOutput first = sim.Step(Input(bus, 0.2));
        PowertrainOutput neutral = sim.Step(Input(bus, 0.2, GearSelector.Neutral));

        double expected = physics.Engine.CutoffRpm * PowertrainSimulation.ShaftLimitMargin * TorqueConverterModel.RpmToRadPerSec / 3.36;
        Assert.Equal(expected, first.MaxShaftRadPerSec, 6);
        Assert.Equal(double.PositiveInfinity, neutral.MaxShaftRadPerSec);
    }

    [Fact]
    public void OverrunningTurbineBrakesWithinTheLockCapacity()
    {
        PhysicsManifest physics = Physics();
        var sim = new PowertrainSimulation(physics);
        sim.SetEngineRpm(700);
        double lockCapacity = 1150 * PowertrainSimulation.LockCapacityFactor;

        PowertrainOutput output = sim.Step(new PowertrainInput(Dt, 3000, 5, 0, true, GearSelector.Drive, 0, 0, 0));

        Assert.True(output.DriveTorqueNm >= -lockCapacity * 3.36 - 1e-6, $"{output.DriveTorqueNm}");
        Assert.True(output.EngineRpm <= physics.Engine.CutoffRpm * PowertrainSimulation.EngineOverspeedFactor + 1e-6);
    }

    [Fact]
    public void OutputReportsEngineTorqueNotDriveTorque()
    {
        PhysicsManifest physics = Physics();
        var sim = new PowertrainSimulation(physics);
        sim.SetEngineRpm(650);
        var bus = new TestBus(4.8);

        List<PowertrainOutput> outputs = Drive(sim, bus, 3, _ => Input(bus, 1));

        PowertrainOutput last = outputs[^1];
        Assert.InRange(last.EngineTorqueNm, 0, physics.Engine.Torque.Max(p => p.Nm));
        Assert.True(last.DriveTorqueNm > last.EngineTorqueNm * 2);
    }

    [Fact]
    public void NonFiniteInputsAreTreatedAsZero()
    {
        var sim = new PowertrainSimulation(Physics());
        sim.SetEngineRpm(800);

        PowertrainOutput output = sim.Step(new PowertrainInput(Dt, 10, double.NaN, double.NaN, true, GearSelector.Drive, 0, double.NaN, 2));

        Assert.True(double.IsFinite(output.DriveTorqueNm));
        Assert.True(double.IsFinite(output.EngineRpm));
        Assert.True(double.IsFinite(output.EngineLoad));
    }

    [Fact]
    public void AutomaticLaunchClimbsGearsWithoutOscillating()
    {
        PhysicsManifest physics = Physics();
        var sim = new PowertrainSimulation(physics);
        sim.SetEngineRpm(650);
        var bus = new TestBus(physics.FinalDriveRatio);

        List<PowertrainOutput> outputs = Drive(sim, bus, 60, _ => Input(bus, 1));

        Assert.True(bus.SpeedKmh > 60, $"velocidade final {bus.SpeedKmh:0.0}");
        Assert.True(outputs.Max(o => o.Gear) >= 5);
        Assert.True(outputs.Max(o => o.EngineRpm) < physics.Engine.CutoffRpm + EngineModel.GovernorBandRpm);
        Assert.Contains(outputs, o => o.Shifting);
        Assert.Equal(0, CountReversals(outputs.Take(150).Select(o => o.EngineRpm).ToList()));
    }

    [Fact]
    public void ConverterLocksWhenCruising()
    {
        PhysicsManifest physics = Physics();
        var sim = new PowertrainSimulation(physics);
        sim.SetEngineRpm(650);
        var bus = new TestBus(physics.FinalDriveRatio);

        List<PowertrainOutput> outputs = Drive(sim, bus, 40, t => Input(bus, t < 25 ? 1 : 0.4));

        Assert.Contains(outputs.Skip(1500), o => o.ConverterLocked);
    }

    static int CountReversals(IReadOnlyList<double> values)
    {
        int reversals = 0;
        for (int i = 2; i < values.Count; i++)
        {
            double a = values[i - 1] - values[i - 2], b = values[i] - values[i - 1];
            if (Math.Abs(a) > 5 && Math.Abs(b) > 5 && Math.Sign(a) != Math.Sign(b)) reversals++;
        }

        return reversals;
    }

    [Theory]
    [InlineData(GearSelector.Neutral)]
    [InlineData(GearSelector.Park)]
    public void NeutralAndParkIdleWithoutTorque(GearSelector selector)
    {
        var sim = new PowertrainSimulation(Physics());
        sim.SetEngineRpm(1500);
        var bus = new TestBus(4.8);

        List<PowertrainOutput> outputs = Drive(sim, bus, 10, _ => Input(bus, 0, selector));

        Assert.All(outputs, o => Assert.Equal(0, o.DriveTorqueNm));
        Assert.Equal(0, outputs[^1].Gear);
        Assert.InRange(outputs[^1].EngineRpm, 600, 720);
    }

    [Fact]
    public void ReversePushesBackwards()
    {
        var sim = new PowertrainSimulation(Physics());
        sim.SetEngineRpm(650);
        var bus = new TestBus(4.8);

        List<PowertrainOutput> outputs = Drive(sim, bus, 5, _ => Input(bus, 0.5, GearSelector.Reverse));

        Assert.Equal(-1, outputs[^1].Gear);
        Assert.True(bus.SpeedKmh < -2);
    }

    [Fact]
    public void LowHoldsSecondGear()
    {
        var sim = new PowertrainSimulation(Physics());
        sim.SetEngineRpm(650);
        var bus = new TestBus(4.8);

        List<PowertrainOutput> outputs = Drive(sim, bus, 40, _ => Input(bus, 1, GearSelector.Low));

        Assert.Equal(2, outputs.Max(o => o.Gear));
    }

    [Fact]
    public void EngineOffSpinsDown()
    {
        var sim = new PowertrainSimulation(Physics());
        sim.SetEngineRpm(800);
        var bus = new TestBus(4.8);

        Drive(sim, bus, 10, _ => Input(bus, 1, GearSelector.Neutral, running: false));

        Assert.Equal(0, sim.EngineRpm);
    }

    static double RetarderEffect(double speedKmh, int level)
    {
        var bus = new TestBus(4.8) { SpeedMs = speedKmh / 3.6 };
        var with = new PowertrainSimulation(Physics());
        var without = new PowertrainSimulation(Physics());
        with.SetEngineRpm(1200);
        without.SetEngineRpm(1200);
        return with.Step(Input(bus, 0, retarder: level)).DriveTorqueNm - without.Step(Input(bus, 0)).DriveTorqueNm;
    }

    [Fact]
    public void RetarderBrakesAndFadesAtLowSpeed()
    {
        Assert.Equal(-3000, RetarderEffect(50, 4), 6);
        Assert.Equal(-1500, RetarderEffect(50, 2), 6);
        Assert.Equal(-1500, RetarderEffect(4, 9), 6);
        Assert.Equal(0, RetarderEffect(50, 0));
    }

    [Fact]
    public void ManualLaunchSlipsThenLocks()
    {
        PhysicsManifest physics = ManualPhysics();
        var sim = new PowertrainSimulation(physics);
        sim.SetEngineRpm(650);
        var bus = new TestBus(physics.FinalDriveRatio);

        List<PowertrainOutput> outputs = Drive(sim, bus, 8,
            t => Input(bus, 0.8, manualGear: 1, clutch: Math.Clamp(1 - t / 3, 0, 1)));

        Assert.Contains(outputs.Take(100), o => !o.ConverterLocked);
        Assert.True(outputs[^1].ConverterLocked);
        Assert.True(bus.SpeedKmh > 3);
        Assert.InRange(outputs[^1].EngineRpm, 650, 2400);
        Assert.DoesNotContain(outputs, o => o.Stalled);
    }

    [Fact]
    public void ReleasingTheClutchWithTheBusHeldStallsTheEngine()
    {
        var sim = new PowertrainSimulation(ManualPhysics());
        sim.SetEngineRpm(650);
        var heldBus = new TestBus(4.8);

        PowertrainOutput last = default;
        for (int i = 0; i < 100; i++) last = sim.Step(Input(heldBus, 0, manualGear: 1, clutch: 0));

        Assert.True(last.Stalled);
        Assert.True(last.EngineRpm < 100);
    }

    [Fact]
    public void LockUpEngagesGraduallyWithoutRpmJump()
    {
        PhysicsManifest physics = Physics();
        var sim = new PowertrainSimulation(physics);
        sim.SetEngineRpm(650);
        var bus = new TestBus(physics.FinalDriveRatio);

        List<PowertrainOutput> outputs = Drive(sim, bus, 40, t => Input(bus, t < 25 ? 1 : 0.4));

        double biggestDrop = outputs.Zip(outputs.Skip(1), (a, b) => a.EngineRpm - b.EngineRpm).Where((_, i) => !outputs[i + 1].Shifting && !outputs[i].Shifting).Max();
        Assert.True(biggestDrop < 120, $"maior queda de rpm num passo: {biggestDrop:0}");
    }

    [Fact]
    public void ManualNeutralAndPressedClutchSendNoTorque()
    {
        var sim = new PowertrainSimulation(ManualPhysics());
        sim.SetEngineRpm(1000);
        var bus = new TestBus(4.8);

        Assert.Equal(0, sim.Step(Input(bus, 1, manualGear: 0)).DriveTorqueNm);
        Assert.Equal(0, sim.Step(Input(bus, 1, manualGear: 1, clutch: 1)).DriveTorqueNm);
        Assert.True(sim.Step(Input(bus, 1, manualGear: -1, clutch: 0.5)).DriveTorqueNm < 0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.02)]
    [InlineData(double.NaN)]
    public void InvalidStepDoesNothing(double dt)
    {
        var sim = new PowertrainSimulation(Physics());
        sim.SetEngineRpm(900);

        PowertrainOutput output = sim.Step(new PowertrainInput(dt, 10, 10, 1, true, GearSelector.Drive, 0, 0, 0));

        Assert.Equal(0, output.DriveTorqueNm);
        Assert.Equal(900, output.EngineRpm, 6);
        Assert.Equal(1, output.Gear);
    }

    [Fact]
    public void NonFiniteShaftSpeedIsTreatedAsStopped()
    {
        var sim = new PowertrainSimulation(Physics());
        sim.SetEngineRpm(650);

        PowertrainOutput output = sim.Step(new PowertrainInput(Dt, double.NaN, 0, 1, true, GearSelector.Drive, 0, 0, 0));

        Assert.True(double.IsFinite(output.DriveTorqueNm));
        Assert.True(output.DriveTorqueNm > 0);
    }
}
