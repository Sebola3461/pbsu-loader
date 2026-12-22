using System.Collections.Generic;
using System.Linq;
using PBSLoaderCommonFailuresSimulation.Core;
using Xunit;

namespace PBSLoaderCommonFailuresSimulation.Tests
{
    public class FailureEngineTests
    {
        static readonly VehicleProfile Automatic = new("bus.ini", WheelCount: 4, DoorCount: 3, HasAirConditioning: true, ManualGearbox: false, ForwardGears: 0);
        static readonly VehicleProfile Manual = new("manual.ini", 6, 2, false, true, 5);

        static FailureEngine Engine(ulong seed = 1, FailureRules? rules = null, VehicleProfile? profile = null, WearLedger? wear = null) =>
            new(seed, rules ?? FailureRules.Default, FailureTuning.Default, profile ?? Automatic, wear ?? new WearLedger(), 25);

        /// <summary>A busy minute: every system gets used, so every kind ages.</summary>
        static UsageSample BusyMinute() => new(60, 400, true, 0.7, 0.7, 30, DoorCycles: 2, GearShifts: 4, HarshShifts: 0, SuspensionImpacts: 1, HardBrakes: 1, AirConditioningLevel: 2, WiperLevel: 1);

        static List<ActiveFailure> Drive(FailureEngine engine, int minutes, bool repair = true)
        {
            var all = new List<ActiveFailure>();
            for (int i = 0; i < minutes; i++)
            {
                IReadOnlyList<ActiveFailure> raised = engine.Step(BusyMinute());
                all.AddRange(raised);
                if (repair) foreach (ActiveFailure f in raised) engine.Repair(f.Kind);
            }
            return all;
        }

        [Fact]
        public void SameSeedAndSameDrivingGiveTheSameFailures()
        {
            List<ActiveFailure> first = Drive(Engine(seed: 5), 600);
            List<ActiveFailure> second = Drive(Engine(seed: 5), 600);
            Assert.NotEmpty(first);
            Assert.Equal(first, second);
            Assert.NotEqual(first, Drive(Engine(seed: 6), 600));
        }

        [Fact]
        public void SplittingTheSamplesDoesNotChangeWhenFailuresHappen()
        {
            FailureEngine coarse = Engine(seed: 3);
            FailureEngine fine = Engine(seed: 3);
            var coarseKinds = new List<FailureKind>();
            var fineKinds = new List<FailureKind>();
            UsageSample minute = BusyMinute();
            UsageSample second = minute with { DeltaSeconds = 1, DistanceMeters = minute.DistanceMeters / 60, DoorCycles = 0, GearShifts = 0, SuspensionImpacts = 0, HardBrakes = 0 };
            for (int m = 0; m < 300; m++)
            {
                coarseKinds.AddRange(coarse.Step(minute with { DoorCycles = 0, GearShifts = 0, SuspensionImpacts = 0, HardBrakes = 0 }).Select(f => f.Kind));
                for (int s = 0; s < 60; s++) fineKinds.AddRange(fine.Step(second).Select(f => f.Kind));
            }
            Assert.Equal(coarseKinds.Where(k => k != FailureKind.EngineFailure), fineKinds.Where(k => k != FailureKind.EngineFailure));
        }

        [Fact]
        public void DisabledRulesNeverRaiseButModelsStillRun()
        {
            FailureEngine engine = Engine(rules: FailureRules.Disabled);
            Assert.Empty(Drive(engine, 2000));
            Assert.True(engine.Thermal.Celsius > 80);
            Assert.Equal(EffectPlan.None with { ThrottleCap = engine.Thermal.ThrottleCap() }, engine.Effects());
        }

        [Fact]
        public void FrequentFailsMoreThanRare()
        {
            int rare = Drive(Engine(seed: 11, rules: new FailureRules(true, FailureFrequency.Rare, FailureKindMask.All)), 3000).Count;
            int frequent = Drive(Engine(seed: 11, rules: new FailureRules(true, FailureFrequency.Frequent, FailureKindMask.All)), 3000).Count;
            Assert.True(frequent > rare * 3, $"frequent {frequent}, rare {rare}");
        }

        [Fact]
        public void NormalFrequencyGivesRoughlyOneFailureEveryHourOrTwo()
        {
            int total = 0;
            for (ulong seed = 1; seed <= 20; seed++) total += Drive(Engine(seed), 600).Count;
            double perHour = total / (20 * 10.0);
            Assert.InRange(perHour, 0.3, 1.5);
        }

        [Fact]
        public void KindsTheBusLacksOrTheRulesForbidNeverHappen()
        {
            var noAc = Automatic with { HasAirConditioning = false };
            var rules = new FailureRules(true, FailureFrequency.Frequent, FailureKindMask.All & ~FailureKindMask.Wipers);
            List<ActiveFailure> raised = Drive(Engine(seed: 2, rules: rules, profile: noAc), 5000);
            Assert.DoesNotContain(raised, f => f.Kind == FailureKind.AirConditioning);
            Assert.DoesNotContain(raised, f => f.Kind == FailureKind.Wipers);
            Assert.Contains(raised, f => f.Kind == FailureKind.FlatTire);
        }

        [Fact]
        public void DetailsPointAtRealPartsOfTheBus()
        {
            List<ActiveFailure> raised = Drive(Engine(seed: 4, rules: new FailureRules(true, FailureFrequency.Frequent, FailureKindMask.All), profile: Manual), 8000);
            Assert.All(raised.Where(f => f.Kind == FailureKind.FlatTire), f => Assert.InRange(f.Detail, 0, Manual.WheelCount - 1));
            Assert.All(raised.Where(f => f.Kind == FailureKind.StuckDoor), f => Assert.InRange(f.Detail, 0, Manual.DoorCount - 1));
            Assert.All(raised.Where(f => f.Kind == FailureKind.GearFault), f => Assert.InRange(f.Detail, 1, Manual.ForwardGears));
            Assert.Contains(raised, f => f.Kind == FailureKind.GearFault);
        }

        [Fact]
        public void WornBusFailsSooner()
        {
            var worn = new WearLedger();
            worn.AddKm(20_000);
            int fresh = Drive(Engine(seed: 8), 1200).Count;
            int old = Drive(Engine(seed: 8, wear: worn), 1200).Count;
            Assert.True(old > fresh, $"old {old}, fresh {fresh}");
        }

        [Fact]
        public void RepairRemovesTheFailureAndResetsItsWear()
        {
            var wear = new WearLedger();
            wear.AddKm(500);
            FailureEngine engine = Engine(wear: wear);
            Assert.NotNull(engine.Force(FailureKind.AirConditioning));
            Assert.True(engine.Effects().AirConditioningBroken);
            Assert.True(engine.Repair(FailureKind.AirConditioning));
            Assert.False(engine.IsActive(FailureKind.AirConditioning));
            Assert.Equal(0, wear.KmSinceService(FailureKind.AirConditioning));
            Assert.Equal(500, wear.KmSinceService(FailureKind.Wipers));
            Assert.False(engine.Repair(FailureKind.AirConditioning));
        }

        [Fact]
        public void ForceKeepsAValidDetailAndDrawsAnInvalidOne()
        {
            FailureEngine engine = Engine();
            Assert.Equal(2, engine.Force(FailureKind.StuckDoor, 2)!.Detail);
            Assert.InRange(engine.Force(FailureKind.FlatTire, 99)!.Detail, 0, 3);
            Assert.Null(engine.Force(FailureKind.FlatTire));
            Assert.Equal(ActiveFailure.GearStuckInCurrent, engine.Force(FailureKind.GearFault, 3)!.Detail);
            Assert.Null(Engine(profile: Automatic with { HasAirConditioning = false }).Force(FailureKind.AirConditioning));

            FailureEngine manual = Engine(profile: Manual);
            Assert.Equal(4, manual.Force(FailureKind.GearFault, 4)!.Detail);
            Assert.Equal(1, manual.Force(FailureKind.EngineFailure, ActiveFailure.EngineFailureFromOverheat)!.Detail);
            Assert.Equal(0, manual.Force(FailureKind.Wipers, 5)!.Detail);
        }

        [Fact]
        public void EffectsFollowTheActiveFailures()
        {
            FailureEngine engine = Engine(profile: Manual);
            engine.Force(FailureKind.FlatTire, 3);
            engine.Force(FailureKind.StuckDoor, 1);
            engine.Force(FailureKind.GearFault, 2);
            engine.Force(FailureKind.EngineFailure);
            engine.Force(FailureKind.Wipers);
            EffectPlan plan = engine.Effects();
            Assert.Equal(3, plan.FlatWheel);
            Assert.Equal(1, plan.LockedDoor);
            Assert.Equal(2, plan.BlockedGear);
            Assert.False(plan.GearStuck);
            Assert.True(plan.EngineDisabled);
            Assert.True(plan.WipersBroken);
            Assert.False(plan.AirConditioningBroken);

            FailureEngine automatic = Engine();
            automatic.Force(FailureKind.GearFault);
            Assert.True(automatic.Effects().GearStuck);
            Assert.Null(automatic.Effects().BlockedGear);
        }

        [Fact]
        public void UnrepairedOverheatSeizesTheEngineEvenWithEngineFailuresOff()
        {
            var rules = new FailureRules(true, FailureFrequency.Rare, FailureKindMask.Overheat);
            FailureEngine engine = Engine(rules: rules);
            engine.Force(FailureKind.Overheat);
            var raised = new List<ActiveFailure>();
            for (int i = 0; i < 1200 && !engine.IsActive(FailureKind.EngineFailure); i++)
                raised.AddRange(engine.Step(new UsageSample(1, 10, true, 1, 1, 30, 0, 0, 0, 0, 0, 0, 0)));
            ActiveFailure seized = Assert.Single(raised, f => f.Kind == FailureKind.EngineFailure);
            Assert.Equal(ActiveFailure.EngineFailureFromOverheat, seized.Detail);
            Assert.True(engine.Effects().SmokeLevel > 0.9);
            Assert.True(engine.Effects().ThrottleCap < 0.5);

            IReadOnlyList<ActiveFailure> removed = engine.ApplyRules(new FailureRules(true, FailureFrequency.Rare, FailureKindMask.Wipers));
            Assert.Single(removed, f => f.Kind == FailureKind.Overheat);
            Assert.True(engine.IsActive(FailureKind.EngineFailure));
        }

        [Fact]
        public void RepairedSeizedEngineDoesNotSeizeAgainWhileStillHot()
        {
            FailureEngine engine = Engine(rules: new FailureRules(true, FailureFrequency.Rare, FailureKindMask.Overheat));
            engine.Force(FailureKind.Overheat);
            var hot = new UsageSample(1, 10, true, 1, 1, 30, 0, 0, 0, 0, 0, 0, 0);
            for (int i = 0; i < 1200 && !engine.IsActive(FailureKind.EngineFailure); i++) engine.Step(hot);
            Assert.True(engine.Thermal.Celsius >= FailureTuning.Default.SeizeCelsius);

            engine.Repair(FailureKind.Overheat);
            engine.Repair(FailureKind.EngineFailure);
            Assert.Empty(engine.Step(hot with { DeltaSeconds = 5 }));
            Assert.Empty(engine.Step(new UsageSample(60, 0, false, 0, 0, 30, 0, 0, 0, 0, 0, 0, 0)));
        }

        [Fact]
        public void BadNumbersFromTheGameDoNotFreezeTheSimulation()
        {
            FailureEngine engine = Engine(rules: new FailureRules(true, FailureFrequency.Frequent, FailureKindMask.All));
            engine.Step(new UsageSample(double.NaN, double.PositiveInfinity, true, double.NaN, double.NaN, double.NaN, -3, -1, -1, -1, -1, -1, -1));
            Assert.True(double.IsFinite(engine.Thermal.Celsius));
            Assert.NotEmpty(Drive(engine, 3000));
        }

        [Fact]
        public void SheetReadsSupportAndWearFromTheEngine()
        {
            var wear = new WearLedger();
            wear.AddKm(42);
            FailureEngine engine = Engine(profile: Automatic with { HasAirSystem = false }, wear: wear);
            Assert.False(engine.Supports(FailureKind.AirLeak));
            Assert.True(engine.Supports(FailureKind.FlatTire));
            Assert.Equal(42, engine.KmSinceService(FailureKind.Wipers));
        }

        [Fact]
        public void VeryOldBusIsCappedAtTheMaximumWear()
        {
            var ledger = new WearLedger();
            ledger.AddKm(1_000_000);
            Assert.Equal(FailureTuning.Default.MaxWearMultiplier, ledger.HazardMultiplier(FailureKind.FlatTire, FailureTuning.Default));
        }

        [Fact]
        public void TurningEverythingOffClearsEveryFailure()
        {
            FailureEngine engine = Engine();
            engine.Force(FailureKind.Overheat);
            engine.Force(FailureKind.EngineFailure, ActiveFailure.EngineFailureFromOverheat);
            Assert.Equal(2, engine.ApplyRules(FailureRules.Disabled).Count);
            Assert.Empty(engine.Active);
            Assert.Empty(engine.Step(BusyMinute()));
        }

        [Fact]
        public void AirLeakAsksForTheTunedLeakUntilRepaired()
        {
            FailureEngine engine = Engine(rules: new FailureRules(true, FailureFrequency.Rare, FailureKindMask.AirLeak));
            Assert.Equal(0, engine.Effects().AirLeakLitersPerSecond);
            engine.Force(FailureKind.AirLeak);
            Assert.Equal(FailureTuning.Default.AirLeakLitersPerSecond, engine.Effects().AirLeakLitersPerSecond);
            engine.Repair(FailureKind.AirLeak);
            Assert.Equal(EffectPlan.None, engine.Effects() with { ThrottleCap = 1, SmokeLevel = 0 });
        }
    }
}
