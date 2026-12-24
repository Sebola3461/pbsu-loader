using System.IO;
using PBSLoaderCommonInterface.MapView;
using PBSLoaderCommonInterface.Garagem;
using Xunit;

namespace PBSLoaderCommonInterface.Tests.MapView
{
    public sealed class MapTexturesTests
    {
        [Theory]
        [InlineData("qualquer", "RUA.png", "rua.png")]
        [InlineData("grama.001grama.png.001", null, "grama.png")]
        [InlineData("avenidas.002rua faixa dupla.png.004", null, "rua faixa dupla.png")]
        [InlineData("asfalto", null, "asfalto.png")]
        [InlineData("asfalto novo", null, null)]
        [InlineData("grama", "inexistente.png", "grama.png")]
        public void FindsTheFileOfAMaterial(string material, string texture, string expected)
        {
            using var map = new MapFixture();
            foreach (string name in new[] { "rua.png", "dupla.png", "rua faixa dupla.png", "grama.png", "asfalto.png", "asfalto.png.config.txt" })
                File.WriteAllBytes(Path.Combine(map.Textures, name), new byte[4]);

            string found = new MapTextures(map.Textures).FindFile(material, texture);

            Assert.Equal(expected, found == null ? null : Path.GetFileName(found));
        }

        [Fact]
        public void SharedFileIsReadInTheLargestSizeAnyMaterialNeeds()
        {
            using var map = new MapFixture();
            map.Texture("satelite.bmp", 1024, 1024, (_, _) => (90, 90, 90));
            map.Texture("grama.bmp", 1024, 1024, (_, _) => (0, 90, 0));
            Material3DS wide = new() { nome = "satelite" }, small = new() { nome = "satelite.bmp.001" }, grass = new() { nome = "grama" };
            var textures = new MapTextures(map.Textures);

            textures.Load(new[] { (small, 3f), (wide, 400f), (grass, 10f) }, 1, default);

            Assert.Equal(512, textures.PaintOf(wide).Texture.w);
            Assert.Same(textures.PaintOf(wide).Texture, textures.PaintOf(small).Texture);
            Assert.Equal(128, textures.PaintOf(grass).Texture.w);
        }

        [Fact]
        public void TexturesPastTheMemoryBudgetAreReadSmall()
        {
            using var map = new MapFixture();
            foreach (string name in new[] { "a.bmp", "b.bmp" }) map.Texture(name, 512, 512, (_, _) => (90, 90, 90));
            Material3DS first = new() { nome = "a" }, second = new() { nome = "b" };
            var textures = new MapTextures(map.Textures, memoryBudget: 1);

            textures.Load(new[] { (first, 512f), (second, 512f) }, 1, default);

            Assert.Equal(512, textures.PaintOf(first).Texture.w);
            Assert.Equal(128, textures.PaintOf(second).Texture.w);
        }

        [Fact]
        public void MissingFolderHasNoTextures()
        {
            Assert.Null(new MapTextures(null).FindFile("rua", "rua.png"));
            Assert.Null(new MapTextures("Z:/nao/existe").FindFile("rua", "rua.png"));
        }
    }
}
