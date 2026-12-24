using System;
using System.IO;
using System.Linq;
using System.Numerics;
using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using Xunit;

namespace PBSLoaderCommonFailuresSimulation.Tests
{
    public class RepairTests
    {
        static readonly VehicleProfile Bus = new("bus.ini", 4, 3, true, true, 6);
        static readonly VehiclePart Wheel0 = new(PartKind.Wheel, 0);

        static readonly VehicleGeometry Geometry = new(new(-1.25f, 0.3f, -7), new(1.25f, 3.2f, 6),
            new WheelPlace[] { new(new(-1, 0.5f, 3.5f), 0.5f), new(new(1, 0.5f, 3.5f), 0.5f), new(new(-1, 0.5f, -3.5f), 0.5f), new(new(1, 0.5f, -3.5f), 0.5f) },
            new PartBox?[] { new PartBox(new(1.25f, 1.5f, 5), new(0.2f, 1.9f, 1)), new PartBox(new(1.25f, 1.5f, 0), new(0.2f, 1.9f, 1)), new PartBox(new(1.25f, 1.5f, -5), new(0.2f, 1.9f, 1)) },
            EngineInFront: false);

        static BenchOutcome Hold(MechanicBench bench, VehiclePart? part, double seconds, double multiplier = 1)
        {
            bench.Work(part, false, 0, multiplier);
            for (double t = 0; t < seconds; t += 0.1)
            {
                BenchOutcome outcome = bench.Work(part, true, 0.1, multiplier);
                if (outcome != BenchOutcome.None) return outcome;
            }
            return BenchOutcome.None;
        }

        [Fact]
        public void EveryFailureHasExactlyOneKindOfPart()
        {
            var failures = Enum.GetValues<PartKind>().Select(k => new VehiclePart(k, 0).Failure).ToList();
            Assert.Equal(FailureKinds.All.OrderBy(k => k), failures.OrderBy(k => k));
            Assert.Throws<ArgumentOutOfRangeException>(() => new VehiclePart((PartKind)99, 0).Failure);
        }

        [Fact]
        public void PartsFollowWhatTheBusHas()
        {
            var parts = VehiclePart.Of(Bus);
            Assert.Equal(4, parts.Count(p => p.Kind == PartKind.Wheel));
            Assert.Equal(3, parts.Count(p => p.Kind == PartKind.Door));
            Assert.Equal(4 + 3 + 6, parts.Count);
            var bare = VehiclePart.Of(new VehicleProfile("b", 0, 0, false, false, 0, HasAirSystem: false));
            Assert.Equal(new[] { PartKind.Radiator, PartKind.Engine, PartKind.Gearbox, PartKind.Wipers }, bare.Select(p => p.Kind));
        }

        [Fact]
        public void OnlyTheNumberedPartThatFailedIsBroken()
        {
            var flat = new ActiveFailure(FailureKind.FlatTire, 2, 0);
            Assert.True(new VehiclePart(PartKind.Wheel, 2).IsBrokenBy(flat));
            Assert.False(Wheel0.IsBrokenBy(flat));
            Assert.False(new VehiclePart(PartKind.Door, 2).IsBrokenBy(flat));
            Assert.True(new VehiclePart(PartKind.Gearbox, 0).IsBrokenBy(new ActiveFailure(FailureKind.GearFault, 3, 0)));
        }

        [Fact]
        public void ReadingsSeparateBrokenFromHealthyForEveryPartAndSeed()
        {
            foreach (PartKind kind in Enum.GetValues<PartKind>())
                for (ulong seed = 0; seed < 50; seed++)
                {
                    var part = new VehiclePart(kind, 0);
                    PartReading good = PartMeter.Read(part, null, seed);
                    PartReading bad = PartMeter.Read(part, new ActiveFailure(part.Failure, 0, 0), seed);
                    Assert.Equal(good, PartMeter.Read(part, null, seed));
                    Assert.Equal(good.Normal, bad.Normal);
                    Assert.True(Math.Abs(bad.Value - bad.Normal) > 5 * Math.Abs(good.Value - good.Normal) || Math.Abs(good.Value - good.Normal) < 0.1 * good.Normal,
                        $"{kind} {seed}: {good.Value} x {bad.Value}");
                }
        }

        [Fact]
        public void SeizedEngineHasNoCompressionAndAnotherFailureDoesNotTouchTheReading()
        {
            var engine = new VehiclePart(PartKind.Engine, 0);
            Assert.Equal(0, PartMeter.Read(engine, new ActiveFailure(FailureKind.EngineFailure, ActiveFailure.EngineFailureFromOverheat, 0), 1).Value);
            Assert.Equal(PartMeter.Read(engine, null, 1), PartMeter.Read(engine, new ActiveFailure(FailureKind.Overheat, 0, 0), 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => PartMeter.Read(new VehiclePart((PartKind)99, 0), null, 1));
        }

        [Fact]
        public void EveryRecipeHasTwoToFiveSteps()
        {
            foreach (PartKind kind in Enum.GetValues<PartKind>())
            {
                Assert.InRange(RepairRecipe.Of(kind).Count, 2, 5);
                Assert.All(RepairRecipe.Of(kind), s => Assert.True(s.Seconds > 0 && s.TextKey.Length > 0));
            }
            Assert.True(RepairRecipe.NeedsSecuredBus(PartKind.Engine));
            Assert.False(RepairRecipe.NeedsSecuredBus(PartKind.Door));
        }

        [Fact]
        public void EveryPartHasItsTextsInTheThreeLanguages()
        {
            var table = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "strings.tsv")).Select(l => l.Split('\t')).Where(c => c.Length == 5)
                .ToDictionary(c => c[0], c => new[] { c[1], c[3], c[4] });
            foreach (PartKind kind in Enum.GetValues<PartKind>())
            {
                Assert.All(table[PartTextKeys.Name(kind)], t => Assert.NotEmpty(t));
                Assert.All(table[PartTextKeys.Measure(kind)], t => Assert.True(t.Contains("{0:") && t.Contains("{1:"), t));
                foreach (RepairStep step in RepairRecipe.Of(kind)) Assert.All(table[PartTextKeys.Step(kind, step)], t => Assert.NotEmpty(t));
            }
        }

        [Fact]
        public void MeasuresThenReplacesStepByStep()
        {
            var bench = new MechanicBench();
            Assert.Null(bench.NextStep(Wheel0));
            Assert.Equal(BenchOutcome.Measured, Hold(bench, Wheel0, 5));
            Assert.True(bench.IsMeasured(Wheel0));
            Assert.Equal("loosen", bench.NextStep(Wheel0)!.TextKey);
            Assert.Equal(BenchOutcome.StepDone, Hold(bench, Wheel0, 10));
            Assert.Equal(1, bench.StepsDone(Wheel0));
            for (int step = 2; step < RepairRecipe.Of(PartKind.Wheel).Count; step++) Assert.Equal(BenchOutcome.StepDone, Hold(bench, Wheel0, 10));
            Assert.Equal(BenchOutcome.Replaced, Hold(bench, Wheel0, 10));
            Assert.False(bench.IsMeasured(Wheel0));
            Assert.Equal(0, bench.StepsDone(Wheel0));
        }

        [Fact]
        public void KeepingTheKeyDownDoesNotStartTheNextStep()
        {
            var bench = new MechanicBench();
            Hold(bench, Wheel0, 5);
            for (int i = 0; i < 200; i++) Assert.Equal(BenchOutcome.None, bench.Work(Wheel0, true, 0.1));
            Assert.Equal(0, bench.Progress);
            Assert.Equal(0, bench.StepsDone(Wheel0));
        }

        [Fact]
        public void LettingGoOrLookingAwayLosesOnlyTheCurrentStep()
        {
            var bench = new MechanicBench();
            Hold(bench, Wheel0, 5);
            Hold(bench, Wheel0, 10);
            Assert.Equal(BenchOutcome.None, Hold(bench, Wheel0, 2));
            Assert.True(bench.Progress > 0.2);
            bench.Work(new VehiclePart(PartKind.Engine, 0), true, 0.1);
            Assert.True(bench.Progress < 0.1);
            Assert.Equal(1, bench.StepsDone(Wheel0));
            bench.Work(null, true, 0.1);
            Assert.Equal(0, bench.Progress);
            bench.Clear();
            Assert.False(bench.IsMeasured(Wheel0));
        }

        [Fact]
        public void StageCountsFinishedStepsPlusTheHeldPart()
        {
            var bench = new MechanicBench();
            Hold(bench, Wheel0, 1);
            Assert.Equal(0, bench.Stage(Wheel0));
            Hold(bench, Wheel0, 5);
            Hold(bench, Wheel0, 10);
            Assert.Equal(1, bench.Stage(Wheel0));
            Hold(bench, Wheel0, 2.5);
            Assert.InRange(bench.Stage(Wheel0), 1.4, 1.6);
            Assert.Equal(0, bench.Stage(new VehiclePart(PartKind.Engine, 0)));
        }

        [Theory]
        [InlineData(PartKind.Wheel, 1f)]
        [InlineData(PartKind.Wheel, -1f)]
        [InlineData(PartKind.Door, 1f)]
        [InlineData(PartKind.Door, -1f)]
        [InlineData(PartKind.Wipers, 1f)]
        [InlineData(PartKind.Wipers, -1f)]
        public void SwapStartsAndEndsFittedAndNeverJumps(PartKind kind, float side)
        {
            float steps = RepairRecipe.Of(kind).Count;
            Assert.True(PartMotion.IsAnimated(kind));
            Assert.Equal(PiecePose.Fitted, PartMotion.At(kind, 0, side, 0.5f).Old);
            PiecePose last = PartMotion.At(kind, steps, side, 0.5f).New;
            Assert.True(last.Offset.Length() < 1e-4 && last.Scale == 1 && Math.Abs(last.Rotation.W) > 0.9999f);

            SwapScene before = PartMotion.At(kind, 0, side, 0.5f);
            for (float stage = 0; stage <= steps; stage += 0.005f)
            {
                SwapScene now = PartMotion.At(kind, stage, side, 0.5f);
                Assert.True(Vector3.Distance(before.Old.Offset, now.Old.Offset) < 0.08f, $"antiga pula em {stage}");
                if (before.New.Scale > 0) Assert.True(Vector3.Distance(before.New.Offset, now.New.Offset) < 0.08f, $"nova pula em {stage}");
                else Assert.True(now.New.Scale < 0.2f, $"nova surge em {stage}");
                before = now;
            }
        }

        [Theory]
        [InlineData(1f)]
        [InlineData(-1f)]
        public void OldWheelLiesOnTheGroundOutsideTheBus(float side)
        {
            PiecePose old = PartMotion.At(PartKind.Wheel, 3.5f, side, 0.5f).Old;
            Assert.True(old.Offset.X * side > 0.7f);
            Assert.Equal(-0.34f, old.Offset.Y, 3);
            Assert.True(Vector3.Transform(new Vector3(side, 0, 0), old.Rotation).Y > 0.999f);
        }

        [Theory]
        [InlineData(PartKind.Wheel, "loosen", RepairSound.ImpactWrench)]
        [InlineData(PartKind.Radiator, "fill", RepairSound.Water)]
        [InlineData(PartKind.AirSystem, "bleed", RepairSound.Gas)]
        [InlineData(PartKind.Engine, "replace", RepairSound.Wrench)]
        [InlineData(PartKind.Door, "replace", RepairSound.None)]
        public void EachStepHasTheSoundOfItsTool(PartKind kind, string step, RepairSound sound) =>
            Assert.Equal(sound, RepairRecipe.Of(kind).Single(s => s.TextKey == step).Sound);

        [Fact]
        public void EveryReplacementEndsWithThePieceFittingIn()
        {
            foreach (PartKind kind in Enum.GetValues<PartKind>())
            {
                RepairStep replace = RepairRecipe.Of(kind).Single(s => s.TextKey == "replace");
                Assert.Equal(RepairSound.Piece, replace.End);
                Assert.Equal(PartMotion.IsAnimated(kind) ? RepairSound.Piece : RepairSound.None, replace.Start);
            }
        }

        [Theory]
        [InlineData(1f, 1f)]
        [InlineData(-1f, -1f)]
        public void LooseEndOfTheWiperMovesAwayFromTheGlass(float side, float looseEnd)
        {
            PiecePose lifted = PartMotion.At(PartKind.Wipers, 1, side, 0).Old;
            Assert.True(Vector3.Transform(new Vector3(0, looseEnd, 0), lifted.Rotation).Z > 0.2f);
        }

        [Fact]
        public void WiperIsHeldAtTheEndThatStaysStill()
        {
            Assert.True(PartMotion.HangsFromTop(new[] { (1.90f, 2.91f), (1.78f, 2.92f) }));
            Assert.False(PartMotion.HangsFromTop(new[] { (1.20f, 1.40f), (1.20f, 2.10f) }));
            Assert.False(PartMotion.HangsFromTop(new[] { (1.20f, 1.40f) }));
        }

        [Fact]
        public void WheelOffARaisedBusStaysOnTheGround()
        {
            const float raised = 0.07f;
            Assert.Equal(PiecePose.Fitted, PartMotion.At(PartKind.Wheel, 0, 1, 0.5f, raised).Old);
            SwapScene bothOut = PartMotion.At(PartKind.Wheel, 2.6f, 1, 0.5f, raised), onTheRoad = PartMotion.At(PartKind.Wheel, 2.6f, 1, 0.5f);
            Assert.Equal(onTheRoad.Old.Offset.Y - raised, bothOut.Old.Offset.Y, 3);
            Assert.Equal(onTheRoad.New.Offset.Y - raised, bothOut.New.Offset.Y, 3);
        }

        [Fact]
        public void WheelOnlyComesOffWithTheBusOnTheJack()
        {
            Assert.Equal(new[] { "loosen", "jack", "replace", "lower", "tighten" }, RepairRecipe.Of(PartKind.Wheel).Select(s => s.TextKey));
            for (float stage = 0; stage <= 5; stage += 0.01f)
            {
                SwapScene wheel = PartMotion.At(PartKind.Wheel, stage, 1, 0.5f);
                bool off = wheel.Old.Offset.X > 0.02f && (wheel.New.Scale == 0 || wheel.New.Offset.X > 0.02f);
                if (off) Assert.True(PartMotion.JackAt(stage).Raised > 0.99f, $"roda fora sem macaco em {stage}");
            }
        }

        [Fact]
        public void JackReachesTheChassisBeforeLiftingAndLeavesAfterLowering()
        {
            Assert.Equal(JackPose.Away, PartMotion.JackAt(0.5f));
            Assert.Equal(JackPose.Away, PartMotion.JackAt(4.5f));
            for (float stage = 0; stage <= 5; stage += 0.01f)
            {
                JackPose jack = PartMotion.JackAt(stage);
                if (jack.Raised > 0) Assert.True(jack.Extended > 0.99f && jack.Outside < 0.01f, $"ergue sem encostar em {stage}");
                if (jack.Outside > 0.01f) Assert.True(jack.Extended < 0.01f, $"anda aberto em {stage}");
            }
        }

        [Fact]
        public void PartsWithoutAPieceOfTheirOwnStayPut()
        {
            Assert.False(PartMotion.IsAnimated(PartKind.Engine));
            Assert.Equal(new SwapScene(PiecePose.Fitted, PiecePose.Hidden), PartMotion.At(PartKind.Engine, 1.5f, 1, 0.5f));
        }

        [Fact]
        public void ServerMultiplierStretchesTheWork()
        {
            var bench = new MechanicBench();
            Assert.Equal(BenchOutcome.None, Hold(bench, Wheel0, MechanicBench.MeasureSeconds * 1.8, 2));
            Assert.Equal(BenchOutcome.Measured, Hold(bench, Wheel0, MechanicBench.MeasureSeconds * 2.2, 2));
        }

        [Fact]
        public void EveryPartIsPlacedAndEveryPartCanBeReachedAndAimed()
        {
            var spots = PartLayout.Place(VehiclePart.Of(Bus), Geometry);
            Assert.Equal(VehiclePart.Of(Bus).Count, spots.Count);
            foreach (PartSpot spot in spots)
            {
                Vector3 outward = spot.Part.Kind switch
                {
                    PartKind.Radiator or PartKind.Engine or PartKind.Gearbox => new(0, 0, -1),
                    PartKind.Wipers => new(0, 0, 1),
                    PartKind.AirConditioner => new(0, 0, -1),
                    _ => new(Math.Sign(spot.Box.Center.X), 0, 0),
                };
                Vector3 eye = spot.Box.Center + outward * 1.4f;
                eye.Y = spot.Part.Kind == PartKind.AirConditioner ? 2.4f : 1.55f;
                Assert.Equal(spot.Part, PartAim.Pick(spots, eye, spot.Box.Center - eye)!.Value.Part);
            }
        }

        [Fact]
        public void EngineSideFollowsTheBusAndMissingPlacesAreSkipped()
        {
            var engine = new[] { new VehiclePart(PartKind.Engine, 0) };
            Assert.Equal(-7, PartLayout.Place(engine, Geometry)[0].Box.Center.Z);
            Assert.Equal(6, PartLayout.Place(engine, Geometry with { EngineInFront = true })[0].Box.Center.Z);
            Assert.Empty(PartLayout.Place(new VehiclePart[] { new(PartKind.Wheel, 9), new(PartKind.Door, 9), new((PartKind)99, 0) }, Geometry));
        }

        [Fact]
        public void AimIgnoresFarPartsAndTheOnesBehind()
        {
            var spots = PartLayout.Place(new[] { Wheel0 }, Geometry);
            Vector3 center = spots[0].Box.Center;
            Assert.Null(PartAim.Pick(spots, center + new Vector3(-4, 0, 0), new(1, 0, 0)));
            Assert.Null(PartAim.Pick(spots, center + new Vector3(-1.5f, 0, 0), new(-1, 0, 0)));
            Assert.NotNull(PartAim.Pick(spots, center, new(1, 0, 0)));
        }

        [Fact]
        public void WireHasTwelveBeamsInsideTheBox()
        {
            (Vector3[] vertices, int[] triangles) = BoxWire.Build(new(1, 2, 3), 0.02f);
            Assert.Equal(12 * 8, vertices.Length);
            Assert.Equal(12 * 36, triangles.Length);
            Assert.All(triangles, i => Assert.InRange(i, 0, vertices.Length - 1));
            Assert.All(vertices, v => Assert.True(Math.Abs(v.X) <= 0.511f && Math.Abs(v.Y) <= 1.011f && Math.Abs(v.Z) <= 1.511f));
        }
    }
}
