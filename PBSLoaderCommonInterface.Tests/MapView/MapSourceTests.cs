using System.IO;
using PBSLoaderCommonInterface.MapView;
using Xunit;

namespace PBSLoaderCommonInterface.Tests.MapView
{
    public sealed class MapSourceTests
    {
        static void SaveModel(string path) => MapFixture.Ground(new ThreeDsWriter(), null).Save(path);

        [Theory]
        [InlineData("Cidade")]
        [InlineData("Cidade.map.txt")]
        public void FindsModelsOfEveryTileWithEitherName(string name)
        {
            using var map = new MapFixture();
            SaveModel(map.Model);
            SaveModel(Path.Combine(map.Maps, "Cidade", "tiles", "bairro", "bairro.3ds"));

            MapSource source = MapSource.Find(map.Maps, name);

            Assert.Equal("Cidade", source.Name);
            Assert.Equal(2, source.Models.Count);
            Assert.Equal(Path.GetFullPath(map.Textures), source.TexturesFolder);
        }

        [Fact]
        public void BaseFolderDefaultsToTheMapName()
        {
            using var map = new MapFixture("[map]\nbaseDir=\n=solto\n");
            SaveModel(map.Model);

            Assert.Single(MapSource.Find(map.Maps, "Cidade").Models);
        }

        [Theory]
        [InlineData("baseDir=../fora")]
        [InlineData("baseDir=C:/Windows")]
        [InlineData("baseDir=nao existe")]
        [InlineData("baseDir=a\0b")]
        public void DescriptorCannotPointOutsideTheMapsFolder(string line)
        {
            using var map = new MapFixture("[map]\n" + line + "\n");
            SaveModel(Path.Combine(map.Root, "fora", "tiles", "x", "x.3ds"));

            Assert.Null(MapSource.Find(map.Maps, "Cidade"));
        }

        [Theory]
        [InlineData("Mapa do jogo")]
        [InlineData("../Cidade")]
        [InlineData("Cidade")]
        public void MapWithoutModFilesHasNoSource(string name)
        {
            using var map = new MapFixture();
            Directory.CreateDirectory(Path.Combine(map.Maps, "Cidade", "tiles", "centro"));

            Assert.Null(MapSource.Find(map.Maps, name));
        }
    }
}
