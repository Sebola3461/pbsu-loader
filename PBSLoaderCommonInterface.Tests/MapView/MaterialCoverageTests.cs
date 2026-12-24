using PBSLoaderCommonInterface.Garagem;
using PBSLoaderCommonInterface.MapView;
using Xunit;

namespace PBSLoaderCommonInterface.Tests.MapView
{
    public sealed class MaterialCoverageTests
    {
        static Objeto3DS Square(string material, float metres, float repeats, bool facingUp = true, float height = 0f)
        {
            var part = new Objeto3DS
            {
                nome = "chao",
                pos = new[] { 0f, height, 0f, metres, height, 0f, metres, height, metres, 0f, height, metres },
                uv = new[] { 0f, 0f, repeats, 0f, repeats, repeats, 0f, repeats },
            };
            part.partes.Add((material, facingUp ? new[] { 0, 2, 1, 0, 3, 2 } : new[] { 0, 1, 2, 0, 2, 3 }));
            return part;
        }

        static float MetresOf(Objeto3DS part)
        {
            var coverage = new MaterialCoverage();
            coverage.Add(part);
            return coverage.MetresPerTexture("rua");
        }

        [Theory]
        [InlineData(1f, 800f)]
        [InlineData(100f, 8f)]
        [InlineData(0.1f, 8000f)]
        [InlineData(0f, 800f)]
        [InlineData(float.NaN, 800f)]
        public void RepeatedTextureCoversLessGround(float repeats, float expected) =>
            Assert.Equal(expected, MetresOf(Square("RUA", 800f, repeats)), 1);

        [Fact]
        public void HiddenBrokenOrUnknownSurfacesCoverNothing()
        {
            Objeto3DS broken = Square("rua", 800f, 1f);
            broken.partes[0] = ("rua", new[] { 0, 1, 90 });

            Assert.Equal(0f, MetresOf(Square("rua", 800f, 1f, facingUp: false)));
            Assert.Equal(0f, MetresOf(Square("rua", float.NaN, 1f)));
            Assert.Equal(0f, MetresOf(Square(null, 800f, 1f)));
            Assert.Equal(0f, MetresOf(broken));
        }

        [Fact]
        public void SurfaceWithoutTextureCoordinatesCountsAsOneRepetition()
        {
            Objeto3DS part = Square("rua", 800f, 1f);
            part.uv = null;

            Assert.Equal(800f, MetresOf(part), 1);
        }
    }
}
