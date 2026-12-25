using System.Linq;
using System.Numerics;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using Xunit;

namespace PBSLoaderCommonFailuresSimulation.Tests
{
    public class PartOrderTests
    {
        static PartSpot Spot(PartKind kind, int index, float x, float z) => new(new VehiclePart(kind, index), new PartBox(new Vector3(x, 0.5f, z), Vector3.One));

        static readonly PartSpot[] Bus =
        {
            Spot(PartKind.Wheel, 0, -1.2f, 4), Spot(PartKind.Wheel, 1, 1.2f, 4),
            Spot(PartKind.Wheel, 2, -1.2f, -3), Spot(PartKind.Wheel, 3, -0.9f, -3.1f), Spot(PartKind.Wheel, 4, 1.2f, -3), Spot(PartKind.Wheel, 5, -1.2f, -4.4f),
            Spot(PartKind.Door, 0, 1.3f, -4), Spot(PartKind.Door, 1, 1.3f, 5), Spot(PartKind.Door, 2, -1.3f, 0),
        };

        [Theory]
        [InlineData(PartKind.Wheel, 0, true, 1)]
        [InlineData(PartKind.Wheel, 1, false, 1)]
        [InlineData(PartKind.Wheel, 2, true, 2)]
        [InlineData(PartKind.Wheel, 3, true, 2)]
        [InlineData(PartKind.Wheel, 4, false, 2)]
        [InlineData(PartKind.Wheel, 5, true, 3)]
        [InlineData(PartKind.Door, 0, false, 2)]
        [InlineData(PartKind.Door, 1, false, 1)]
        [InlineData(PartKind.Door, 2, true, 1)]
        public void PartsAreCountedFromTheFrontOnEachSide(PartKind kind, int index, bool left, int fromFront) =>
            Assert.Equal(new PartOrder(left, fromFront), PartOrder.Of(new VehiclePart(kind, index), Bus));

        [Fact]
        public void NormalReadingIsTheSameWithOrWithoutTheBus()
        {
            foreach (PartKind kind in System.Enum.GetValues<PartKind>())
                Assert.Equal(PartMeter.Read(new VehiclePart(kind, 0), null, 7).Normal, PartMeter.NormalOf(kind));
            Assert.Equal(8, System.Enum.GetValues<PartKind>().Count());
        }
    }
}
