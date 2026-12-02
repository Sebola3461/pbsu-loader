using System;
using System.Linq;
using PBSLoaderCommonExtra.Core.Physics;
using PBSLoaderCommonExtra.Core.Physics.Suspension;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Physics;

public class SuspensionTests
{
    const double Dt = 0.02;

    static PhysicsReadResult Parse(string sections) =>
        PhysicsManifestReader.Parse(PhysicsManifestReaderTests.Automatic.ReplaceLineEndings("\n") + "\n" + sections);

    static SuspensionSection Air(double kneel = 80, double lift = 60, KneelAxles axles = KneelAxles.Front) =>
        new(SuspensionType.Air, null, new AirSuspension(1.2, 0.3, 15, kneel, true, axles, 60, lift));

    [Fact]
    public void AirSuspensionDefaultsAreRead()
    {
        PhysicsReadResult result = Parse("[suspensao]\ntipo = \"ar\"\najoelhar_mm = 70\n\n[articulacao]\n");

        Assert.Empty(result.Diagnostics);
        AirSuspension air = result.Manifest!.Suspension!.Air!;
        Assert.Equal(new AirSuspension(1.2, 0.3, 15, 70, true, KneelAxles.Front, 60, 0), air);
        ArticulationSection articulation = result.Manifest.Articulation!;
        Assert.Equal(40000, articulation.DampingNmsPerRad);
        Assert.Equal(45, articulation.LimitDegrees);
        Assert.Equal(31.5, articulation.SoftLimitDegrees, 0.001);
        Assert.Equal(40000, articulation.LateralDampingNmsPerRad);
    }

    [Fact]
    public void SpringSuspensionAndArticulationAreRead()
    {
        PhysicsReadResult result = Parse("[suspensao]\ntipo = \"mola\"\nrigidez_kn_m = 250\namortecedor_kns_m = 25\n\n" +
                                         "[articulacao]\namortecimento_knms_rad = 80\nlimite_graus = 50\n" +
                                         "limite_suave_graus = 30\nlateral_amortecimento_knms_rad = 60\n");

        Assert.Empty(result.Diagnostics);
        Assert.Equal(new SpringSuspension(250000, 25000), result.Manifest!.Suspension!.Spring);
        Assert.Equal(new ArticulationSection(80000, 50, 30, 60000), result.Manifest.Articulation);
    }

    [Theory]
    [InlineData("[suspensao]\ntipo = \"hidraulica\"", "não aceita")]
    [InlineData("[suspensao]\ntipo = \"mola\"\nrigidez_kn_m = 250\namortecedor_kns_m = 25\nfrequencia_hz = 1", "só vale com tipo = \"ar\"")]
    [InlineData("[suspensao]\ntipo = \"ar\"\nrigidez_kn_m = 250", "só vale com tipo = \"mola\"")]
    [InlineData("[suspensao]\ntipo = \"mola\"", "Falta \"rigidez_kn_m\"")]
    [InlineData("[suspensao]\ntipo = \"ar\"\nfrequencia_hz = 9", "fora da faixa")]
    [InlineData("[suspensao]\ntipo = \"ar\"\najoelhar_lado = \"meio\"", "não aceita")]
    [InlineData("[suspensao]\ntipo = \"ar\"\nturbo = 1", "Chave desconhecida")]
    [InlineData("[articulacao]\nlimite_graus = 90", "fora da faixa")]
    [InlineData("[articulacao]\nlimite_graus = 40\nlimite_suave_graus = 41", "fora da faixa")]
    public void InvalidSuspensionIsReported(string sections, string fragment)
    {
        PhysicsReadResult result = Parse(sections);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains(fragment));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(31.5, 1)]
    [InlineData(45, 3)]
    [InlineData(38.25, 1.5)]
    public void YawDamperGrowsPastSoftLimit(double angleDegrees, double expectedMultiplier)
    {
        var articulation = new ArticulationSection(40000, 45, 31.5, 40000);

        double damper = ArticulationDynamics.YawDamperNmsPerRad(articulation, angleDegrees);

        Assert.Equal(articulation.DampingNmsPerRad * expectedMultiplier, damper, 0.01);
    }

    [Theory]
    [InlineData(31.5, 1)]
    [InlineData(45, 0.35)]
    [InlineData(-45, 0.35)]
    public void TorqueFractionHasAFloorAtHardLimit(double angleDegrees, double expectedFraction)
    {
        var articulation = new ArticulationSection(40000, 45, 31.5, 40000);

        double fraction = ArticulationDynamics.TorqueFraction(articulation, angleDegrees);

        Assert.Equal(expectedFraction, fraction, 0.01);
    }

    [Fact]
    public void SpringTypeAppliesFixedValues()
    {
        var wheel = new WheelSuspension(new SuspensionSection(SuspensionType.Spring, new SpringSuspension(300000, 30000), null), false);

        WheelOutput output = wheel.Step(Dt, new WheelInput(0.3, 20000, 0.4, 0.3, true), 0, true);

        Assert.Equal(new WheelOutput(300000, 30000, 0.3, 0), output);
    }

    [Fact]
    public void AirSpringWaitsForTheBusToSettleThenFollowsTheLoad()
    {
        var wheel = new WheelSuspension(Air(), false);
        var input = new WheelInput(0.3, 19620, 0.4, 0.3, true);

        WheelOutput first = wheel.Step(Dt, input, 0, true);
        WheelOutput output = first;
        for (int i = 0; i < 110; i++) output = wheel.Step(Dt, input, 0, true);

        Assert.Equal(new WheelOutput(null, null, 0.3, 0), first);
        Assert.True(wheel.Settled);
        double mass = 19620 / WheelSuspension.Gravity;
        double spring = mass * Math.Pow(2 * Math.PI * 1.2, 2);
        Assert.Equal(spring, output.SpringNPerM!.Value, 3);
        Assert.Equal(2 * 0.3 * Math.Sqrt(spring * mass), output.DamperNsPerM!.Value, 3);
        Assert.Equal(0.4 * (0.3 - 0.3), wheel.ReferenceHeightM, 9);
    }

    [Fact]
    public void LeavingTheGroundRestartsTheSettlingClock()
    {
        var wheel = new WheelSuspension(Air(), false);
        for (int i = 0; i < 90; i++) wheel.Step(Dt, new WheelInput(0.3, 19620, 0.4, 0.3, true), 0, true);
        wheel.Step(Dt, new WheelInput(0, 0, 0.4, 0.3, false), 0, true);
        for (int i = 0; i < 20; i++) wheel.Step(Dt, new WheelInput(0.3, 19620, 0.4, 0.3, true), 0, true);

        Assert.False(wheel.Settled);
    }

    [Fact]
    public void SharedValveLevelsTheAverageAndEqualizesTheAnchors()
    {
        var active = new WheelPrepared(true, 1, 1, 0.02, false);
        var errors = SuspensionValves.Errors(new[]
        {
            (active with { DeficitM = 0.03 }, 0.0, 0, 0.6, 0.4),
            (active with { DeficitM = 0.01 }, 0.0, 0, 0.4, 0.4),
            (active with { DeficitM = 0.05 }, 0.0, SuspensionValves.OwnValve, 0.5, 0.4),
            (active with { DeficitM = 0.0 }, -0.07, 0, 0.5, 0.4),
            (active with { DeficitM = 0.01, Transitioning = true }, 0.0, 0, 0.5, 0.4),
        });

        Assert.Equal(0.02 + (0.5 - 0.6) * 0.4, errors[0], 9);
        Assert.Equal(0.02 + (0.5 - 0.4) * 0.4, errors[1], 9);
        Assert.Equal(0.05, errors[2], 9);
        Assert.Equal(-0.07, errors[3], 9);
        Assert.Equal(0.01, errors[4], 9);
        Assert.Equal(new double[] { 0.04 }, SuspensionValves.Errors(new[] { (active with { DeficitM = 0.04 }, 0.0, SuspensionValves.OwnValve, 0.5, 0.4) }));
    }

    // Roda simulada: compressão = carga ÷ (rigidez × curso), a altura segue curso × (anchor − compressão).
    // Roda simulada que guarda mola e fixação entre chamadas: compressão = carga ÷ (rigidez × curso), e a altura segue
    // curso × (anchor − compressão).
    sealed class SimWheel
    {
        public SimWheel(WheelSuspension model) => Model = model;

        public WheelSuspension Model { get; }
        public double Anchor { get; private set; } = 0.3;
        public double Spring { get; private set; } = 250000;
        public double Air { get; private set; }
        public double Height(double load) => 0.4 * (Anchor - load / (Spring * 0.4));

        public SimWheel Run(SuspensionControl control, double seconds, double load, bool airAvailable = true)
        {
            Air = 0;
            for (double t = 0; t < seconds; t += Dt)
            {
                var input = new WheelInput(load / (Spring * 0.4), load, 0.4, Anchor, true);
                WheelOutput output = Model.Step(Dt, input, control.OffsetFor(Model), airAvailable);
                Anchor = output.Anchor;
                Air += output.AirLiters;
                Spring = output.SpringNPerM ?? Spring;
            }

            return this;
        }
    }

    [Fact]
    public void LevelingRestoresHeightAfterLoadingAtValveSpeed()
    {
        var control = new SuspensionControl(Air());
        var wheel = new SimWheel(new WheelSuspension(Air(), false)).Run(control, 20, 19000);
        double settled = wheel.Anchor;

        double afterOneSecond = wheel.Run(control, 1, 26000).Anchor;
        wheel.Run(control, 60, 26000);

        Assert.True(afterOneSecond - settled <= 0.015 / 0.4 * 1.0001 + 1e-9);
        Assert.InRange(wheel.Height(26000), wheel.Model.ReferenceHeightM - 0.006, wheel.Model.ReferenceHeightM + 0.006);
    }

    [Fact]
    public void RaisingUsesAir()
    {
        var control = new SuspensionControl(Air());
        var wheel = new SimWheel(new WheelSuspension(Air(), false)).Run(control, 20, 19000);

        Assert.True(wheel.Run(control, 10, 26000).Air > 0);
    }

    [Fact]
    public void WithoutAirTheSuspensionCannotRise()
    {
        var control = new SuspensionControl(Air());
        var wheel = new SimWheel(new WheelSuspension(Air(), false)).Run(control, 20, 19000);
        double settled = wheel.Anchor;

        wheel.Run(control, 10, 26000, airAvailable: false);

        Assert.True(wheel.Anchor <= settled + 1e-9);
        Assert.Equal(0, wheel.Air);
    }

    [Fact]
    public void KneelingLowersOnlyTheKneelWheelsFasterThanLeveling()
    {
        var control = new SuspensionControl(Air());
        var door = new SimWheel(new WheelSuspension(Air(), control.IsKneelWheel(0, right: true))).Run(control, 20, 19000);
        var other = new SimWheel(new WheelSuspension(Air(), control.IsKneelWheel(0, right: false))).Run(control, 20, 19000);
        double otherAnchor = other.Anchor;

        Assert.True(control.ToggleKneel(0));
        door.Model.BeginTransition();
        door.Run(control, 2, 19000);
        other.Run(control, 2, 19000);

        double reference = door.Model.ReferenceHeightM;
        Assert.InRange(door.Height(19000), reference - 0.085, reference - 0.075);
        Assert.InRange(other.Anchor, otherAnchor - 0.005, otherAnchor + 0.005);
    }

    [Fact]
    public void TransitionEndsWhenTheAnchorHitsTheStop()
    {
        var control = new SuspensionControl(Air(lift: 200));
        var wheel = new SimWheel(new WheelSuspension(Air(lift: 200), false)).Run(control, 20, 19000);

        Assert.True(control.ToggleLift(0));
        wheel.Model.BeginTransition();
        wheel.Run(control, 10, 19000);

        Assert.Equal(1, wheel.Anchor, 9);
        var input = new WheelInput(19000 / (wheel.Spring * 0.4), 19000, 0.4, wheel.Anchor, true);
        Assert.False(wheel.Model.Prepare(Dt, input).Transitioning);
    }

    [Fact]
    public void RaisingChargesFreeAirWithTheGaugeRatio()
    {
        var wheel = new WheelSuspension(Air(), false);
        var input = new WheelInput(0.3, 20000, 0.4, 0.5, true);
        for (int i = 0; i < 110; i++) wheel.Step(Dt, input, 0, true);
        WheelPrepared prepared = wheel.Prepare(Dt, input);

        WheelOutput output = wheel.Apply(Dt, input, prepared, 0.01, true);

        double raised = (output.Anchor - 0.5) * 0.4;
        Assert.Equal(raised * 20000 / WheelSuspension.AtmospherePa * WheelSuspension.AbsoluteToGaugeRatio * 1000, output.AirLiters, 6);
    }

    [Fact]
    public void ControlRespectsSpeedAndConfiguration()
    {
        var control = new SuspensionControl(Air());
        Assert.True(control.HasKneel);
        Assert.False(new SuspensionControl(Air(kneel: 0)).HasKneel);
        Assert.False(new SuspensionControl(null).HasKneel);

        Assert.False(control.ToggleKneel(20));
        Assert.True(control.ToggleKneel(2));
        Assert.True(control.Kneeling);
        Assert.True(control.ToggleLift(10));
        Assert.False(control.Kneeling);
        Assert.Equal(0.06, control.OffsetFor(new WheelSuspension(Air(), true)), 9);
        Assert.True(control.ApplySpeedLimits(40));
        Assert.False(control.Lifted);
        Assert.False(control.ApplySpeedLimits(40));
        Assert.True(control.ToggleKneel(0));
        Assert.True(control.ApplySpeedLimits(10));
        Assert.False(control.ToggleLift(50));

        var noAir = new SuspensionControl(null);
        Assert.False(noAir.ToggleKneel(0));
        Assert.False(noAir.ToggleLift(0));
        Assert.Equal(0, noAir.OffsetFor(new WheelSuspension(Air(), true)));
        Assert.False(noAir.IsKneelWheel(0, true));
        Assert.False(new SuspensionControl(Air(kneel: 0, lift: 0)).ToggleKneel(0));
        Assert.False(new SuspensionControl(Air(kneel: 0, lift: 0)).ToggleLift(0));
    }

    [Theory]
    [InlineData(KneelAxles.Front, 0, true, true)]
    [InlineData(KneelAxles.Front, 1, true, false)]
    [InlineData(KneelAxles.All, 2, true, true)]
    [InlineData(KneelAxles.All, 0, false, false)]
    public void KneelWheelsFollowTheConfiguration(KneelAxles axles, int axle, bool right, bool expected)
    {
        Assert.Equal(expected, new SuspensionControl(Air(axles: axles)).IsKneelWheel(axle, right));
    }

    [Fact]
    public void WheelInTheAirIsLeftAlone()
    {
        var wheel = new WheelSuspension(Air(), false);

        WheelOutput output = wheel.Step(Dt, new WheelInput(0, 0, 0.4, 0.5, false), 0, true);

        Assert.Equal(new WheelOutput(null, null, 0.5, 0), output);
    }
}
