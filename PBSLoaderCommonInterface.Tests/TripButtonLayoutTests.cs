using Xunit;

namespace PBSLoaderCommonInterface.Tests
{
    public class TripButtonLayoutTests
    {
        [Fact]
        public void SemBotoes_OConteudoFicaLogoAbaixoDaSeta() => Assert.Equal(84f, TripButtonLayout.ContentTop(0));

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(5)]
        public void ConteudoComecaAbaixoDoUltimoBotao(int visibleButtons)
        {
            float lastButtonBottom = TripButtonLayout.FirstButtonTop
                + visibleButtons * TripButtonLayout.ButtonSize + (visibleButtons - 1) * TripButtonLayout.Gap;
            Assert.True(TripButtonLayout.ContentTop(visibleButtons) > lastButtonBottom);
        }
    }
}
