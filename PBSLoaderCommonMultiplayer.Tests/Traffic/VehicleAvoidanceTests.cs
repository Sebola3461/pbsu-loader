using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Traffic;
using Xunit;

namespace PBSLoaderCommonMultiplayer.Tests.Traffic
{
    public class VehicleAvoidanceTests
    {
        static readonly Quaternion AcrossTheRoad = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);

        static FootprintBox Bus(Vector3 center, Vector3? forward = null, Vector3? velocity = null) =>
            new(center, forward ?? Vector3.UnitZ, 6f, 1.275f, velocity ?? Vector3.Zero);

        static ObstacleAhead? Ahead(float speedMs, params FootprintBox[] boxes)
        {
            var car = new TrafficProbe(Vector3.Zero, Vector3.UnitZ, speedMs, VehicleAvoidance.CarHalfLength, VehicleAvoidance.CarHalfWidth);
            return VehicleAvoidance.FindAhead(boxes, car, d => new Vector3(0f, 0f, d));
        }

        static TrafficLane StraightLane(bool loop = false) => new("reta",
            Enumerable.Range(0, 21).Select(i => new LanePoint(new Vector3(0f, 0f, i * 20f), i * 20f, 1f, TrafficFlags.None)).ToList(),
            loop, allowsBuses: false);

        static TrafficSimulator Simulator(int vehicles = 6, int seed = 4) => new(
            new MapTrafficGraph(new[] { StraightLane() }, Array.Empty<TrafficStopSignal>()),
            new TrafficConfig(true, vehicles, 220f, 48), seed);

        static PlayerFocus Focus(params FootprintBox[] boxes) => new(boxes[0].Center, Vector3.UnitZ, boxes);

        [Fact]
        public void ParkedBusAheadIsSeenBeforeTheBrakingDistanceEnds()
        {
            ObstacleAhead found = Assert.NotNull(Ahead(12.2f, Bus(new Vector3(0f, 0f, 26f))));
            Assert.InRange(found.GapMetres, 15f, 19f);
            Assert.Equal(0f, found.SpeedAlongMs);
            Assert.InRange(VehicleAvoidance.AllowedSpeedMs(found), 8f, 12f);
        }

        [Fact]
        public void BusAcrossTheLaneBlocksEvenWithItsCenterInTheNextLane() =>
            Assert.NotNull(Ahead(10f, Bus(new Vector3(6f, 0f, 14f), Vector3.UnitX)));

        [Theory]
        [InlineData(3.2f, 0f, 14f)]
        [InlineData(0f, 6f, 14f)]
        [InlineData(0f, 0f, -12f)]
        [InlineData(0f, 0f, 90f)]
        public void BusInTheNextLaneOnTheOverpassBehindOrFarDoesNotBlock(float x, float y, float z) =>
            Assert.Null(Ahead(10f, Bus(new Vector3(x, y, z))));

        [Fact]
        public void BusMergingIntoTheLaneIsAnticipated()
        {
            var position = new Vector3(4.5f, 0f, 14f);
            Assert.Null(Ahead(10f, Bus(position)));
            Assert.NotNull(Ahead(10f, Bus(position, velocity: new Vector3(-4f, 0f, 4f))));
        }

        [Fact]
        public void FasterBusComingFromBehindDoesNotMakeTheCarBrake() =>
            Assert.Null(Ahead(8f, Bus(new Vector3(0f, 0f, -10f), velocity: new Vector3(0f, 0f, 16f))));

        [Fact]
        public void MovingBusIsFollowedAndOncomingBusCountsAsStopped()
        {
            ObstacleAhead following = Assert.NotNull(Ahead(12f, Bus(new Vector3(0f, 0f, 14f), velocity: new Vector3(0f, 0f, 9f))));
            Assert.Equal(9f, following.SpeedAlongMs, 3);
            Assert.True(VehicleAvoidance.AllowedSpeedMs(following) >= 9f);

            ObstacleAhead oncoming = Assert.NotNull(Ahead(12f, Bus(new Vector3(0f, 0f, 14f), velocity: new Vector3(0f, 0f, -9f))));
            Assert.Equal(0f, oncoming.SpeedAlongMs);
        }

        static RoutePath Route(params Vector3[] points)
        {
            var route = new RoutePath();
            route.Restart(points[0]);
            foreach (Vector3 point in points.Skip(1)) route.Add(point);
            return route;
        }

        [Fact]
        public void RouteIsReadByDistanceAndStopsAtItsEnd()
        {
            RoutePath route = Route(Vector3.Zero, Vector3.Zero, new Vector3(0f, 0f, 10f), new Vector3(10f, 0f, 10f));
            Assert.Equal(20f, route.Length, 3);
            Assert.Equal(new Vector3(0f, 0f, 5f), route.At(5f));
            Assert.Equal(new Vector3(5f, 0f, 10f), route.At(15f));
            Assert.Equal(new Vector3(10f, 0f, 10f), route.At(50f));
            Assert.Equal(Vector3.One, Route(Vector3.One).At(7f));
        }

        [Fact]
        public void BusOutsideTheBendOnlyBlocksWhoGoesStraight()
        {
            FootprintBox[] outsideTheBend = { Bus(new Vector3(0f, 0f, 24f)) };
            var car = new TrafficProbe(Vector3.Zero, Vector3.UnitZ, 10f, VehicleAvoidance.CarHalfLength, VehicleAvoidance.CarHalfWidth);
            RoutePath bend = Route(Vector3.Zero, new Vector3(0f, 0f, 10f), new Vector3(30f, 0f, 14f));
            Assert.Null(VehicleAvoidance.FindAhead(outsideTheBend, car, bend.At));
            Assert.NotNull(VehicleAvoidance.FindAhead(outsideTheBend, car, Route(Vector3.Zero, new Vector3(0f, 0f, 40f)).At));
        }

        [Fact]
        public void QueueBehindABusAtTheStopIsStillThereAfterFortySeconds()
        {
            FootprintBox bus = Bus(new Vector3(0f, 0f, 200f));
            TrafficSimulator sim = Simulator();
            var stoppedAt = new Dictionary<ushort, double>();
            bool waitedFortySeconds = false;
            for (int step = 0; step < 2000 && !waitedFortySeconds; step++)
            {
                double t = step * 0.05;
                sim.Step(0.05, t, new[] { Focus(bus) });
                var alive = sim.BatchFor(bus.Center, 0).Vehicles.Where(v => v.Position.Z < 200f).ToList();
                Assert.All(stoppedAt.Keys, id => Assert.Contains(alive, v => v.Id == id));
                foreach (TrafficVehicleState car in alive.Where(v => v.SpeedKmh < 0.5f && v.Position.Z > 150f)) stoppedAt.TryAdd(car.Id, t);
                waitedFortySeconds = stoppedAt.Count >= 2 && stoppedAt.Values.Max() < t - 40.0;
            }
            Assert.True(waitedFortySeconds);
        }

        [Theory]
        [InlineData(0f, 5f, 0f)]
        [InlineData(3f, 5f, 4f)]
        [InlineData(3f, 0f, 0f)]
        public void AllowedSpeedInsideTheStopGapNeverClosesTheDistance(float gap, float busSpeed, float expected) =>
            Assert.Equal(expected, VehicleAvoidance.AllowedSpeedMs(new ObstacleAhead(gap, busSpeed)), 3);

        [Fact]
        public void FootprintFollowsTheCollidersOfEachSection()
        {
            var layout = new VehicleLayout(1, Array.Empty<SeatPlace>(), new[]
            {
                new ColliderBox(0, new Vector3(0f, 1.5f, 1f), new Vector3(2.4f, 3f, 8f)),
                new ColliderBox(0, new Vector3(0f, 1.5f, -4f), new Vector3(2.6f, 3f, 4f)),
            });
            var sections = new[]
            {
                new SectionPose(new Vector3(100f, 5f, 50f), AcrossTheRoad, new Vector3(1f, 0f, 0f)),
                new SectionPose(new Vector3(90f, 5f, 50f), Quaternion.Identity, Vector3.Zero),
            };
            var boxes = new List<FootprintBox>();
            VehicleFootprint.AddTo(sections, layout, boxes);

            Assert.Equal(2, boxes.Count);
            // Colisores da seção 0 vão de -6 a 5 no comprimento: meio em -0,5, que virado 90 graus cai no eixo X.
            Assert.Equal(99.5f, boxes[0].Center.X, 2);
            Assert.Equal(5f, boxes[0].Center.Y, 2);
            Assert.Equal(5.5f, boxes[0].HalfLength, 2);
            Assert.Equal(1.3f, boxes[0].HalfWidth, 2);
            Assert.Equal(1f, boxes[0].Forward.X, 3);
            Assert.Equal(6f, boxes[1].HalfLength, 2);
        }

        [Fact]
        public void OversizedCollidersFromAnotherPlayerAreCapped()
        {
            var layout = new VehicleLayout(1, Array.Empty<SeatPlace>(), new[] { new ColliderBox(0, Vector3.Zero, new Vector3(40f, 40f, 40f)) });
            var boxes = new List<FootprintBox>();
            VehicleFootprint.AddTo(new[] { new SectionPose(Vector3.Zero, Quaternion.Identity, Vector3.Zero) }, layout, boxes);
            Assert.Equal(10f, boxes[0].HalfLength);
            Assert.Equal(1.6f, boxes[0].HalfWidth);
        }

        [Fact]
        public void BusStandingOnItsNoseStillHasAValidHeading()
        {
            var boxes = new List<FootprintBox>();
            var noseDown = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f);
            VehicleFootprint.AddTo(new[] { new SectionPose(Vector3.Zero, noseDown, Vector3.Zero) }, null, boxes);
            Assert.Equal(1f, boxes[0].Forward.Length(), 3);
        }

        [Theory]
        [InlineData(0f, false)]
        [InlineData(5.5f, true)]
        public void TrafficStopsWithoutTouchingTheBusAndGoesOnWhenItLeaves(float busX, bool across)
        {
            FootprintBox bus = Bus(new Vector3(busX, 0f, 200f), across ? Vector3.UnitX : Vector3.UnitZ);
            TrafficSimulator sim = Simulator();
            ushort? stopped = null;
            float rear = across ? 200f - 1.275f : 194f;
            for (int step = 0; step < 1200 && stopped == null; step++)
            {
                sim.Step(0.05, step * 0.05, new[] { Focus(bus) });
                foreach (TrafficVehicleState car in sim.BatchFor(bus.Center, 0).Vehicles.Where(v => v.Position.Z < 200f))
                {
                    Assert.True(car.Position.Z + VehicleAvoidance.CarHalfLength < rear, $"carro {car.Id} em {car.Position.Z:F1} m");
                    if (car.SpeedKmh < 0.5f && car.Position.Z > 170f) stopped = car.Id;
                }
            }
            Assert.NotNull(stopped);

            FootprintBox gone = bus with { Center = new Vector3(20f, 0f, 200f), Forward = Vector3.UnitZ };
            for (int step = 0; step < 60; step++) sim.Step(0.05, 60 + step * 0.05, new[] { Focus(gone) });
            Assert.True(sim.BatchFor(gone.Center, 0).Vehicles.Single(v => v.Id == stopped).SpeedKmh > 15f);
        }

        [Fact]
        public void RearSectionOfAnArticulatedBusAlsoStopsTheTraffic()
        {
            FootprintBox front = Bus(new Vector3(8f, 0f, 205f), Vector3.UnitX), rear = Bus(new Vector3(0f, 0f, 200f));
            TrafficSimulator sim = Simulator();
            bool stopped = false;
            for (int step = 0; step < 1200 && !stopped; step++)
            {
                sim.Step(0.05, step * 0.05, new[] { Focus(front, rear) });
                foreach (TrafficVehicleState car in sim.BatchFor(rear.Center, 0).Vehicles.Where(v => v.Position.Z < 200f))
                {
                    Assert.True(car.Position.Z + VehicleAvoidance.CarHalfLength < 194f);
                    stopped |= car.SpeedKmh < 0.5f && car.Position.Z > 170f;
                }
            }
            Assert.True(stopped);
        }

        [Fact]
        public void BusCuttingInAtTheLastMomentIsNotDrivenInto()
        {
            TrafficSimulator sim = Simulator(vehicles: 1);
            FootprintBox away = Bus(new Vector3(30f, 0f, 200f));
            TrafficVehicleState car = default;
            for (int step = 0; step < 600; step++)
            {
                sim.Step(0.05, step * 0.05, new[] { Focus(away) });
                car = sim.BatchFor(away.Center, 0).Vehicles.FirstOrDefault();
                if (car.SpeedKmh > 40f && car.Position.Z is > 100f and < 300f) break;
            }
            Assert.True(car.SpeedKmh > 40f);

            // Lado do ônibus a 3 m do para-choque: a freada máxima precisaria de uns 10 m.
            float side = car.Position.Z + VehicleAvoidance.CarHalfLength + 3f;
            FootprintBox across = Bus(new Vector3(0f, 0f, side + 1.275f), Vector3.UnitX);
            for (int step = 0; step < 100; step++)
            {
                sim.Step(0.05, 30 + step * 0.05, new[] { Focus(across) });
                TrafficVehicleState now = sim.BatchFor(across.Center, 0).Vehicles.First(v => v.Id == car.Id);
                Assert.True(now.Position.Z + VehicleAvoidance.CarHalfLength < side, $"para-choque em {now.Position.Z + VehicleAvoidance.CarHalfLength:F2}, ônibus em {side:F2}");
            }
        }
    }
}
