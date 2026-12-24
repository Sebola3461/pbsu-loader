using PBSLoaderCommonInterface.MapView;
using Xunit;

namespace PBSLoaderCommonInterface.Tests.MapView
{
    public sealed class DetailExtentTests
    {
        static readonly int[] FacingUp = { 0, 2, 1, 0, 3, 2 };
        static readonly int[] FacingDown = { 0, 1, 2, 0, 2, 3 };

        readonly DetailExtent _extent = new();

        static float[] Rectangle(float minX, float minZ, float maxX, float maxZ, float height = 0f, float heightAtMaxZ = 0f) =>
            new[] { minX, height, minZ, maxX, height, minZ, maxX, heightAtMaxZ, maxZ, minX, heightAtMaxZ, maxZ };

        void AddTown() => _extent.Add(Rectangle(10, 10, 90, 90), FacingUp);

        [Fact]
        public void LongRoadWithFourVerticesIsInsideTheFrame()
        {
            AddTown();
            for (int x = 90; x < 5000; x += 995) _extent.Add(Rectangle(x, 40, x + 995, 52), FacingUp);

            Assert.Equal(new MapBounds(0, 0, 5100, 100), _extent.Find());
        }

        [Fact]
        public void SignsFarAwayDoNotStretchTheFrame()
        {
            AddTown();
            for (int i = 0; i < 30; i++) _extent.Add(Rectangle(-9000, -9000, -8998, -8999.9f), FacingUp);

            Assert.Equal(new MapBounds(0, 0, 100, 100), _extent.Find());
        }

        [Fact]
        public void LooseSlabFarAwayDoesNotStretchTheFrame()
        {
            AddTown();
            _extent.Add(Rectangle(-9000, -9000, -8988, -8988), FacingUp);

            Assert.Equal(new MapBounds(0, 0, 100, 100), _extent.Find());
        }

        [Fact]
        public void DistantNeighbourhoodStaysInTheFrame()
        {
            AddTown();
            _extent.Add(Rectangle(-3990, 10, -3910, 90), FacingUp);

            Assert.Equal(new MapBounds(-4000, 0, 100, 100), _extent.Find());
        }

        [Fact]
        public void GroundMadeOfLargeTilesCounts()
        {
            _extent.Add(Rectangle(0, 0, 200, 200), FacingUp);
            _extent.Add(Rectangle(200, 0, 400, 200), FacingUp);

            Assert.Equal(new MapBounds(0, 0, 400, 200), _extent.Find());
        }

        [Fact]
        public void HorizonCutAroundTheCityDoesNotStretchTheFrame()
        {
            AddTown();
            for (int x = 0; x < 100; x += 50)
                _extent.Add(new[] { x, 0f, 100f, x + 50f, 0f, 100f, 12000f, 0f, 12000f }, new[] { 0, 2, 1 });

            Assert.Equal(new MapBounds(0, 0, 100, 100), _extent.Find());
        }

        [Fact]
        public void WideBackgroundPlaneDoesNotStretchTheFrame()
        {
            AddTown();
            _extent.Add(Rectangle(-12000, -12000, 12000, 12000), FacingUp);

            Assert.Equal(new MapBounds(0, 0, 100, 100), _extent.Find());
        }

        [Fact]
        public void FacesLeftOutOfTheDrawingDoNotCount()
        {
            AddTown();
            _extent.Add(Rectangle(4000, 0, 4500, 60), FacingDown);
            _extent.Add(Rectangle(4000, 0, 4500, 10, height: 0, heightAtMaxZ: 400), FacingUp);

            Assert.Equal(new MapBounds(0, 0, 100, 100), _extent.Find());
        }

        [Fact]
        public void BrokenVerticesAreIgnored()
        {
            AddTown();
            _extent.Add(Rectangle(float.NaN, 0, 50, 50), FacingUp);
            _extent.Add(Rectangle(0, 0, 50, 5_000_000), FacingUp);
            _extent.Add(Rectangle(500, 500, 560, 560), new[] { 0, 1, 9 });

            Assert.Equal(new MapBounds(0, 0, 100, 100), _extent.Find());
        }

        [Fact]
        public void NothingToShowHasNoFrame() => Assert.Null(_extent.Find());

        [Theory]
        [InlineData(1000, 1000, 0.5f)]
        [InlineData(8192, 8192, 2f)]
        [InlineData(4096, 16384, 2f)]
        [InlineData(100, 32768, 4f)]
        public void SharpnessFollowsTheMapArea(float width, float depth, float metresPerPixel) =>
            Assert.Equal(metresPerPixel, MapImageBuilder.MetresPerPixel(new MapBounds(0, 0, width, depth)), 0.001f);
    }
}
