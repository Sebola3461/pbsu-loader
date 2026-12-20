using PBSLoaderCommonInterface.Localization;
using Xunit;

namespace PBSLoaderCommonInterface.Tests.Localization
{
    public class ProducedTextIndexTests
    {
        [Fact]
        public void RememberedText_ResolvesToItsKey()
        {
            var index = new ProducedTextIndex();
            index.Remember("Sala privada", "mp.private_room");

            Assert.True(index.TryGetKey("Sala privada", out var key));
            Assert.Equal("mp.private_room", key);
        }

        [Fact]
        public void UnknownText_IsNotResolved()
        {
            var index = new ProducedTextIndex();
            index.Remember("Sala privada", "mp.private_room");

            Assert.False(index.TryGetKey("Sala da Ana", out _));
            Assert.False(index.TryGetKey("sala privada", out _));
        }

        [Theory]
        [InlineData(null, "k")]
        [InlineData("", "k")]
        [InlineData("texto", null)]
        [InlineData("texto", "")]
        public void EmptyTextOrKey_IsIgnored(string text, string key)
        {
            var index = new ProducedTextIndex();
            index.Remember(text, key);

            Assert.False(index.TryGetKey(text, out _));
            Assert.False(index.TryGetKey("texto", out _));
        }

        [Fact]
        public void SameTextFromTwoKeys_KeepsTheFirst()
        {
            var index = new ProducedTextIndex();
            index.Remember("Ajustes", "menu.settings_section");
            index.Remember("Ajustes", "other.adjustments");

            Assert.True(index.TryGetKey("Ajustes", out var key));
            Assert.Equal("menu.settings_section", key);
        }
    }
}
