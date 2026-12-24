using PBSLoaderCommonInterface.MapView;
using Xunit;

namespace PBSLoaderCommonInterface.Tests.MapView
{
    public sealed class MarkerShapeTests
    {
        [Fact]
        public void ArrowPointsNorthAndIsSymmetric()
        {
            const int side = 32;
            byte[] pixels = MarkerShape.Arrow(side);
            int Alpha(int x, int y) => pixels[(y * side + x) * 4 + 3];

            Assert.Equal(255, Alpha(16, 16));
            Assert.True(Alpha(16, 30) > 0);
            Assert.Equal(0, Alpha(16, 3));
            Assert.True(Alpha(6, 4) > 0);
            Assert.Equal(0, Alpha(2, 28));
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                    Assert.InRange(Alpha(x, y) - Alpha(side - 1 - x, y), -16, 16);
        }
    }
}
