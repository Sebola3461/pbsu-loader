using System;
using System.Linq;
using PBSLoaderCommonFailuresSimulation.Core;
using Xunit;

namespace PBSLoaderCommonFailuresSimulation.Tests
{
    public class ModelTests
    {
        static readonly FailureTuning Tuning = FailureTuning.Default;

        static UsageSample Driving(double seconds, double load = 0.6, double revs = 0.6, double ambient = 25) =>
            new(seconds, seconds * 7, true, revs, load, ambient, 0, 0, 0, 0, 0, 0, 0);

        static UsageSample EngineOff(double seconds, double ambient = 25) =>
            new(seconds, 0, false, 0, 0, ambient, 0, 0, 0, 0, 0, 0, 0);

        [Fact]
        public void SameSeedGivesTheSameSequence()
        {
            var a = new SeededRandom(42);
            var b = new SeededRandom(42);
            Assert.Equal(Enumerable.Range(0, 10).Select(_ => a.NextUInt64()), Enumerable.Range(0, 10).Select(_ => b.NextUInt64()));
            Assert.NotEqual(new SeededRandom(1).NextUInt64(), new SeededRandom(2).NextUInt64());
        }

        [Fact]
        public void MixSeparatesPlayersAndVehicles()
        {
            ulong one = SeededRandom.Mix(7, 1, "bus.ini");
            Assert.Equal(one, SeededRandom.Mix(7, 1, "bus.ini"));
            Assert.NotEqual(one, SeededRandom.Mix(7, 2, "bus.ini"));
            Assert.NotEqual(one, SeededRandom.Mix(7, 1, "other.ini"));
            Assert.Equal(0xCBF29CE484222325UL, SeededRandom.StableHash(""));
        }

        [Fact]
        public void ExponentialHasMeanOneAndIntsStayInRange()
        {
            var random = new SeededRandom(9);
            double mean = Enumerable.Range(0, 20_000).Select(_ => random.NextExponential()).Average();
            Assert.InRange(mean, 0.95, 1.05);
            Assert.All(Enumerable.Range(0, 1000).Select(_ => random.NextInt(4)), n => Assert.InRange(n, 0, 3));
            Assert.Throws<ArgumentOutOfRangeException>(() => random.NextInt(0));
        }

        [Fact]
        public void RulesTurnOffAndScale()
        {
            Assert.False(FailureRules.Disabled.IsActive);
            Assert.False(new FailureRules(true, FailureFrequency.Off, FailureKindMask.All).IsActive);
            Assert.False(new FailureRules(true, FailureFrequency.Normal, FailureKindMask.None).IsActive);
            var onlyTires = new FailureRules(true, FailureFrequency.Rare, FailureKindMask.FlatTire);
            Assert.True(onlyTires.Allows(FailureKind.FlatTire));
            Assert.False(onlyTires.Allows(FailureKind.Wipers));
            Assert.True(new FailureRules(true, FailureFrequency.Frequent, FailureKindMask.All).RateMultiplier > FailureRules.Default.RateMultiplier);
            Assert.Equal(0, FailureRules.Disabled.RateMultiplier);
        }

        [Fact]
        public void ProfileOnlySupportsPartsTheBusHas()
        {
            var bare = new VehicleProfile("x", 0, 0, false, true, 0);
            Assert.False(bare.Supports(FailureKind.FlatTire));
            Assert.False(bare.Supports(FailureKind.StuckDoor));
            Assert.False(bare.Supports(FailureKind.AirConditioning));
            Assert.False(bare.Supports(FailureKind.GearFault));
            Assert.True(bare.Supports(FailureKind.Overheat));
            Assert.True(new VehicleProfile("x", 4, 2, true, false, 0).Supports(FailureKind.GearFault));
            Assert.Throws<ArgumentException>(() => new VehicleProfile(" ", 4, 2, true, false, 6).Validated());
            Assert.Throws<ArgumentOutOfRangeException>(() => new VehicleProfile("x", -1, 2, true, false, 6).Validated());
        }

        [Fact]
        public void HealthyEngineStaysBelowTheWarningForAnHour()
        {
            var thermal = new ThermalModel(Tuning, 25);
            for (int i = 0; i < 3600; i++) thermal.Step(Driving(1, load: 1, revs: 1, ambient: 38), coolingFault: false);
            Assert.InRange(thermal.Celsius, Tuning.ThermostatCelsius, Tuning.WarningCelsius);
            Assert.Equal(1, thermal.ThrottleCap());
            Assert.Equal(0, thermal.SmokeLevel());
        }

        [Fact]
        public void CoolingFaultOverheatsUnderLoadAndCutsPower()
        {
            var thermal = new ThermalModel(Tuning, 85);
            for (int i = 0; i < 600; i++) thermal.Step(Driving(1, load: 1, revs: 1), coolingFault: true);
            Assert.True(thermal.Celsius >= Tuning.SeizeCelsius);
            Assert.Equal(Tuning.MinimumThrottleCap, thermal.ThrottleCap(), 3);
            Assert.Equal(1, thermal.SmokeLevel(), 3);
            Assert.True(thermal.SecondsAtSeize > 0);

            for (int i = 0; i < 1800; i++) thermal.Step(EngineOff(1), coolingFault: true);
            Assert.True(thermal.Celsius < Tuning.WarningCelsius);
            Assert.Equal(0, thermal.SecondsAtSeize);
        }

        [Fact]
        public void ZeroTimeDoesNotMoveTheTemperature()
        {
            var thermal = new ThermalModel(Tuning, 90);
            thermal.Step(Driving(0), coolingFault: true);
            Assert.Equal(90, thermal.Celsius);
        }

        [Fact]
        public void WearRoundTripsThroughTheSavedArrayAndIgnoresBadValues()
        {
            var ledger = new WearLedger();
            ledger.AddKm(123.4567);
            ledger.Reset(FailureKind.Wipers);
            WearLedger loaded = WearLedger.FromArray(ledger.ToArray());
            Assert.Equal(123.457, loaded.KmSinceService(FailureKind.FlatTire), 6);
            Assert.Equal(0, loaded.KmSinceService(FailureKind.Wipers));

            WearLedger bad = WearLedger.FromArray(new[] { -5, double.NaN, double.PositiveInfinity, 10 });
            Assert.Equal(0, bad.KmSinceService(FailureKind.Overheat));
            Assert.Equal(0, bad.KmSinceService(FailureKind.FlatTire));
            Assert.Equal(0, bad.KmSinceService(FailureKind.EngineFailure));
            Assert.Equal(10, bad.KmSinceService(FailureKind.AirLeak));
            Assert.Equal(0, bad.KmSinceService(FailureKind.Wipers));
            Assert.Equal(0, WearLedger.FromArray(null).KmSinceService(FailureKind.AirLeak));
        }

        [Fact]
        public void AirLeakNeedsTheAirSimulation()
        {
            Assert.True(new VehicleProfile("x", 4, 2, true, false, 0).Supports(FailureKind.AirLeak));
            Assert.False(new VehicleProfile("x", 4, 2, true, false, 0, HasAirSystem: false).Supports(FailureKind.AirLeak));
        }

        [Fact]
        public void EachKindAgesOnlyWithItsOwnUse()
        {
            UsageSample parked = EngineOff(3600);
            foreach (FailureKind kind in FailureKinds.All) Assert.Equal(0, Exposure.Of(kind, parked, Tuning));

            UsageSample hour = Driving(3600);
            Assert.InRange(Exposure.Of(FailureKind.Overheat, hour, Tuning), 0.5, 1.5);
            Assert.InRange(Exposure.Of(FailureKind.FlatTire, hour, Tuning), 0.5, 1.5);
            Assert.Equal(0, Exposure.Of(FailureKind.AirConditioning, hour, Tuning));
            Assert.Equal(0, Exposure.Of(FailureKind.Wipers, hour, Tuning));
            Assert.Equal(0, Exposure.Of(FailureKind.StuckDoor, hour, Tuning));

            UsageSample busy = new(3600, 0, true, 0.5, 0.5, 25, DoorCycles: 60, GearShifts: 150, HarshShifts: 0, 0, 0, AirConditioningLevel: 3, WiperLevel: 2);
            Assert.Equal(1, Exposure.Of(FailureKind.StuckDoor, busy, Tuning), 6);
            Assert.Equal(1, Exposure.Of(FailureKind.GearFault, busy, Tuning), 6);
            Assert.Equal(1, Exposure.Of(FailureKind.AirConditioning, busy, Tuning), 6);
            Assert.Equal(1.6, Exposure.Of(FailureKind.Wipers, busy, Tuning), 6);
            Assert.Equal(0, Exposure.Of((FailureKind)99, busy, Tuning));
        }
    }
}
