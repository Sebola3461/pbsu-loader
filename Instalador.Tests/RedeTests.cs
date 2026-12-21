using System;
using System.Net;
using Xunit;

namespace PbsuLoader.Testes
{
    public class RedeTests
    {
        [Theory]
        [InlineData(WebExceptionStatus.TrustFailure, "certificado")]
        [InlineData(WebExceptionStatus.SecureChannelFailure, "TLS 1.2")]
        public void ErroDeCertificado_GanhaMensagemQueDizOQueFazer(WebExceptionStatus status, string trecho)
        {
            var original = new WebException("A conexão subjacente estava fechada", status);

            var e = Assert.Throws<WebException>(() => Rede.ComMensagemClara<string>(() => throw original));

            Assert.Contains(trecho, e.Message);
            Assert.Contains(original.Message, e.Message);
            Assert.Same(original, e.InnerException);
            Assert.Equal(status, e.Status);
        }

        [Fact]
        public void OutroErroDeRede_PassaSemMudar()
        {
            var original = new WebException("tempo esgotado", WebExceptionStatus.Timeout);

            var e = Assert.Throws<WebException>(() => Rede.ComMensagemClara<string>(() => throw original));

            Assert.Same(original, e);
        }

        [Fact]
        public void ChamadaSemErro_DevolveOResultado()
        {
            Assert.Equal("ok", Rede.ComMensagemClara(() => "ok"));
        }
    }
}
