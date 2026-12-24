using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PBSLoaderCommonUtils.Partida;
using Xunit;

namespace PBSLoaderCommonUtils.Tests
{
    public class InteriorMapTests
    {
        const float SaloonY = 1.1f;
        static readonly Vector3 Min = new(-1.3f, 0.3f, -6f), Max = new(1.3f, 3.2f, 6f);
        static readonly InteriorDoorway Front = new(0, 1f, 4.5f, 5.5f, "frontal"), Rear = new(2, -1f, -4.5f, -3.5f, "traseira");

        // Da calçada, pelos degraus da porta dianteira direita, até o fundo do corredor.
        static readonly Vector3[] Path =
        {
            new(1.7f, 0.2f, 5f), new(1.1f, 0.6f, 5f), new(1.1f, 0.8f, 5f), new(0f, SaloonY, 5f), new(0f, SaloonY, -5f),
        };

        static InteriorMap Map(params Vector3[][] paths) => new(Min, Max, paths, new[] { Front, Rear });

        static readonly Func<int, bool> AllOpen = _ => true;

        [Fact]
        public void FloorFollowsTheStepsUpToTheAisle()
        {
            InteriorMap map = Map(Path);

            Assert.Equal(SaloonY, map.FloorAt(new Vector3(0.3f, 0, 0)));
            Assert.Equal(0.4f, map.FloorAt(new Vector3(1.4f, 0, 5f)), 0.01f);
            Assert.Equal(SaloonY, map.SaloonFloor);
        }

        [Fact]
        public void WalkerStaysCloseToTheAisle()
        {
            InteriorMap map = Map(Path);

            Assert.Equal(new Vector3(0.4f, 1f, 0f), map.ClampToAisle(new Vector3(0.4f, 1f, 0f), 0.45f));
            Assert.True(Vector3.Distance(new Vector3(0.45f, 1f, 0f), map.ClampToAisle(new Vector3(1.2f, 1f, 0f), 0.45f)) < 1e-4f);
        }

        [Fact]
        public void BusWithoutPathsHasOnlyAnEstimatedFloor()
        {
            InteriorMap map = Map();

            Assert.False(map.HasPaths);
            Assert.Equal(1f, map.FloorAt(Vector3.Zero), 0.001f);
            Assert.Equal(Vector3.One, map.ClampToAisle(Vector3.One, 0.1f));
            Assert.Null(map.NearestSaloonPoint(Vector3.Zero));
            Assert.Null(map.NearestAisle(Vector3.Zero));
        }

        [Fact]
        public void NearestAisleSkipsTheDoorSteps()
        {
            InteriorMap map = Map(Path);
            var byTheDoor = new Vector3(1.1f, 0, 5f);

            Assert.Equal(1.1f, map.NearestSaloonPoint(byTheDoor)!.Value.X);
            Assert.Equal(new Vector3(0f, SaloonY, 5f), map.NearestAisle(byTheDoor));
        }

        [Fact]
        public void LowPathStillHasSaloonPoints()
        {
            var low = new[] { new Vector3(0, 0.1f, 1f), new Vector3(0, 0.1f, 2f) };

            Assert.NotNull(new InteriorMap(new Vector3(-1, 0.5f, -5), new Vector3(1, 3, 5), new[] { low }, Array.Empty<InteriorDoorway>()).NearestSaloonPoint(Vector3.Zero));
        }

        public static IEnumerable<object[]> Approaches() => new[]
        {
            new object[] { new Vector3(1.6f, 0.2f, 5f), new Vector3(-1, 0, 0), 0 },
            new object[] { new Vector3(-1.6f, 0.2f, -4f), new Vector3(1, 0, 0), 2 },
            new object[] { new Vector3(1.6f, 0.2f, 5f), new Vector3(1, 0, 0), -1 },
            new object[] { new Vector3(1.6f, 0.2f, 5f), new Vector3(0, 0, 1), -1 },
            new object[] { new Vector3(1.6f, 0.2f, 0f), new Vector3(-1, 0, 0), -1 },
            new object[] { new Vector3(3f, 0.2f, 5f), new Vector3(-1, 0, 0), -1 },
            new object[] { new Vector3(1.6f, 4f, 5f), new Vector3(-1, 0, 0), -1 },
        };

        [Theory]
        [MemberData(nameof(Approaches))]
        public void EntersOnlyByTheDoorwayAndWalkingIn(Vector3 at, Vector3 heading, int expectedDoor)
        {
            Assert.Equal(expectedDoor, Map(Path).EnteringDoor(at, heading, AllOpen)?.Index ?? -1);
        }

        [Fact]
        public void ClosedDoorDoesNotLetAnyoneIn()
        {
            Assert.Null(Map(Path).EnteringDoor(new Vector3(1.6f, 0.2f, 5f), new Vector3(-1, 0, 0), door => door != Front.Index));
        }

        [Fact]
        public void WhoEntersStartsInsideTheDoorway()
        {
            Vector3 inside = Map(Path).JustInside(Front, new Vector3(1.6f, 0.2f, 5.49f));

            Assert.True(Vector3.Distance(new Vector3(1.1f, 0.2f, 5.35f), inside) < 1e-4f);
        }

        [Fact]
        public void DoorsComeFromTheNearestToTheFarthest()
        {
            Assert.Equal(new[] { 2, 0 }, Map(Path).DoorsByDistance(new Vector3(0, SaloonY, -4f)).Select(d => d.Index));
        }
    }
}
