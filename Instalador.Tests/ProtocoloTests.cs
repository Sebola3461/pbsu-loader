using Xunit;

namespace PbsuLoader.Testes
{
    public class ProtocoloTests
    {
        [Theory]
        [InlineData("pbsloader://mod/MeuMod", "MeuMod")]
        [InlineData("pbsloader://mod/freewalk-caminhar-a-pe/", "freewalk-caminhar-a-pe")]
        [InlineData("PBSLOADER://MOD/Outro", "Outro")]
        [InlineData("pbsloader://Outro", "Outro")]
        [InlineData("pbsloader://mod/Um%20Nome", null)]
        [InlineData("pbsloader://mod/", null)]
        [InlineData("https://exemplo.com/mod/Um", null)]
        [InlineData(null, null)]
        public void IdDoArgumento_Parseia(string arg, string esperado)
            => Assert.Equal(esperado, Protocolo.IdDoArgumento(arg));

        [Fact]
        public void LinkComOpcoesJunto_FicaSoOLink()
        {
            Assert.Equal(new[] { "pbsloader://mod/x" }, Protocolo.OnlyLink(new[] { "pbsloader://mod/x", "--jogar", @"\\servidor\pasta" }));
            Assert.Equal(new[] { "--atualizado", "PBSLOADER:x" }, Protocolo.OnlyLink(new[] { "--atualizado", "PBSLOADER:x", "--silencioso" }));
            var shortcut = new[] { "--jogar", @"C:\Jogo" };
            Assert.Same(shortcut, Protocolo.OnlyLink(shortcut));
        }
    }
}
