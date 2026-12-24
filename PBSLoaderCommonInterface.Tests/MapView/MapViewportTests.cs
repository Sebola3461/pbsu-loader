using PBSLoaderCommonInterface.MapView;
using Xunit;

namespace PBSLoaderCommonInterface.Tests.MapView
{
    public sealed class MapViewportTests
    {
        static MapViewport Viewport(float width = 1000, float height = 500)
        {
            var viewport = new MapViewport(new MapBounds(-1000, 0, 3000, 1000), metresPerPixel: 1f);
            viewport.Resize(width, height);
            return viewport;
        }

        [Fact]
        public void OpensWithTheWholeMapInTheMiddle()
        {
            MapViewport viewport = Viewport();

            Assert.True(viewport.ShowsWholeMap);
            Assert.Equal((-500f, -125f), viewport.ToView(-1000, 0));
            Assert.Equal((500f, 125f), viewport.ToView(3000, 1000));
        }

        [Fact]
        public void ZoomKeepsThePointUnderTheMouse()
        {
            MapViewport viewport = Viewport();
            viewport.ZoomBy(8f, 0, 0);
            (float x, float y) = viewport.ToView(1100, 520);

            viewport.ZoomBy(1.25f, x, y);

            (float afterX, float afterY) = viewport.ToView(1100, 520);
            Assert.Equal(x, afterX, 2);
            Assert.Equal(y, afterY, 2);
            Assert.False(viewport.ShowsWholeMap);
        }

        [Fact]
        public void ZoomStopsAtTheWholeMapAndAtTheClosestView()
        {
            MapViewport viewport = Viewport();

            viewport.ZoomBy(1000f, 0, 0);
            Assert.Equal(3f, viewport.Scale, 3);

            viewport.ZoomBy(0.0001f, 0, 0);
            Assert.True(viewport.ShowsWholeMap);
            Assert.Equal(1000f, viewport.CenterX, 2);
        }

        [Fact]
        public void DraggingFollowsTheMouseAndStopsAtTheEdge()
        {
            MapViewport viewport = Viewport();
            viewport.ZoomBy(8f, 0, 0);

            viewport.Pan(200, 0);
            Assert.Equal(900f, viewport.CenterX, 2);

            viewport.Pan(1_000_000, 1_000_000);
            Assert.Equal((-500f, -250f), viewport.ToView(-1000, 0));
        }

        [Fact]
        public void ShowingStreetsCentersThePointWithoutZoomingOut()
        {
            MapViewport viewport = Viewport();

            viewport.ShowStreetsAt(200, 500);
            Assert.Equal((0f, 0f), viewport.ToView(200, 500));
            Assert.Equal(1.5f, viewport.Scale, 3);

            viewport.ZoomBy(2f, 0, 0);
            viewport.ShowStreetsAt(300, 500);
            Assert.Equal(3f, viewport.Scale, 3);

            viewport.CenterOn(400, 500);
            Assert.Equal((0f, 0f), viewport.ToView(400, 500));
        }

        [Fact]
        public void ResizingKeepsTheWholeMapOrTheCurrentPoint()
        {
            MapViewport viewport = Viewport();
            viewport.Resize(2000, 1000);
            Assert.Equal(0.5f, viewport.Scale, 3);

            viewport.ShowStreetsAt(1000, 500);
            viewport.Resize(1200, 600);
            viewport.Resize(0, 0);
            Assert.Equal(1.5f, viewport.Scale, 3);
            Assert.Equal((0f, 0f), viewport.ToView(1000, 500));
        }

        [Fact]
        public void SmallMapStillFitsInsideALargeScreen()
        {
            var viewport = new MapViewport(new MapBounds(0, 0, 10, 10), metresPerPixel: 1f);
            viewport.Resize(1000, 1000);

            Assert.Equal(100f, viewport.Scale, 3);
            viewport.ZoomBy(2f, 0, 0);
            Assert.True(viewport.ShowsWholeMap);
        }
    }
}
