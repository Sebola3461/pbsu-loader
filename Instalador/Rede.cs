using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace PbsuLoader
{
    /// <summary>Um asset de um Release do GitHub.</summary>
    class Lancamento
    {
        public string Tag, Versao, Url, Sha256, Pagina;
        public bool PreLancamento;
        public long Tamanho;
    }

    static class Rede
    {
        static Rede()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        /// <summary>WebClient com prazo: sem ele, uma rede que não responde seguraria a abertura do jogo por minutos.</summary>
        sealed class TimedWebClient : WebClient
        {
            public TimeSpan Timeout = TimeSpan.FromSeconds(60);

            protected override WebRequest GetWebRequest(Uri address)
            {
                var request = base.GetWebRequest(address);
                request.Timeout = (int)Timeout.TotalMilliseconds;
                if (request is HttpWebRequest http) http.ReadWriteTimeout = request.Timeout;
                return request;
            }
        }

        internal static TimeSpan TextTimeout = TimeSpan.FromSeconds(15);

        static TimedWebClient Cliente()
        {
            var w = new TimedWebClient { Encoding = Encoding.UTF8 };
            w.Headers[HttpRequestHeader.UserAgent] = "pbsu-loader/" + Programa.Versao;
            return w;
        }

        public static string BaixarTexto(string url)
        {
            return ComMensagemClara(() =>
            {
                using (var w = Cliente())
                {
                    w.Timeout = TextTimeout;
                    if (url.StartsWith("https://api.github.com/")) w.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                    return w.DownloadString(url);
                }
            });
        }

        // As telas mostram só a mensagem da exceção, e a do .NET para certificado ("relação de confiança para o canal
        // seguro") não diz ao jogador o que fazer. A validação continua a mesma: só o texto muda.
        internal static T ComMensagemClara<T>(Func<T> chamada)
        {
            try { return chamada(); }
            catch (WebException e) when (MensagemDeConexao(e.Status) != null)
            {
                throw new WebException(MensagemDeConexao(e.Status) + " (" + e.Message + ")", e, e.Status, e.Response);
            }
        }

        internal static string MensagemDeConexao(WebExceptionStatus status)
        {
            switch (status)
            {
                case WebExceptionStatus.TrustFailure:
                    return "O Windows não confiou no certificado de segurança do GitHub. Confira se a data e a hora do PC estão certas "
                        + "e se o antivírus não está inspecionando conexões HTTPS. Se continuar, atualize os certificados raiz do Windows "
                        + "pelo Windows Update ou peça ajuda no grupo de suporte";
                case WebExceptionStatus.SecureChannelFailure:
                    return "Não deu para abrir uma conexão segura (TLS 1.2) com o GitHub. Atualize o Windows e confira se o antivírus "
                        + "ou o firewall não está bloqueando o instalador";
                default:
                    return null;
            }
        }

        /// <summary>Baixa para um arquivo temporário e confere o SHA-256 quando ele é conhecido.</summary>
        public static string Baixar(string url, string sha256Esperado)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "pbsu-loader-" + Guid.NewGuid().ToString("N"));
            ComMensagemClara(() => { using (var w = Cliente()) w.DownloadFile(url, tmp); return true; });
            if (!string.IsNullOrEmpty(sha256Esperado))
            {
                string obtido = Sha256(tmp);
                if (!string.Equals(obtido, sha256Esperado, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(tmp);
                    throw new InvalidDataException("o arquivo baixado de " + url + " não confere (SHA-256 " + obtido + ", esperado " + sha256Esperado + ")");
                }
            }
            return tmp;
        }

        public static string Sha256(string caminho)
        {
            using (var s = File.OpenRead(caminho)) return Sha256(s);
        }

        public static string Sha256(Stream s)
        {
            using (var h = SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
        }

        // Uma consulta por repositório: o limite da API sem login é de 60 por hora.
        static readonly Dictionary<string, List<object>> _releases = new Dictionary<string, List<object>>(StringComparer.OrdinalIgnoreCase);

        // Sem rede, cada mod do mesmo repositório esperaria o prazo inteiro de novo.
        static readonly Dictionary<string, Exception> _releaseFailures = new Dictionary<string, Exception>(StringComparer.OrdinalIgnoreCase);

        public static void EsquecerReleases()
        {
            lock (_releases) { _releases.Clear(); _releaseFailures.Clear(); }
        }

        /// <summary>A internet pode ter voltado: a próxima consulta tenta de novo.</summary>
        public static void ForgetFailures() { lock (_releases) _releaseFailures.Clear(); }

        const int ReleasesPerPage = 50, MaxPages = 10;

        /// <summary>Alguma versão publicada do mod, mesmo antiga, tem este SHA-256? Falso também quando não deu para ver todas.</summary>
        public static bool WasPublished(Origem origin, string sha256)
        {
            try
            {
                for (int page = 1; page <= MaxPages; page++)
                {
                    var releases = Releases(origin.Repo, page);
                    if (releases.SelectMany(r => Json.Lista(r, "assets")).Any(a => HasDigest(a, sha256))) return true;
                    if (releases.Count < ReleasesPerPage) return false;
                }
            }
            catch (WebException) { }
            return false;
        }

        static bool HasDigest(object asset, string sha256)
            => string.Equals(Json.Texto(asset, "digest", ""), "sha256:" + sha256, StringComparison.OrdinalIgnoreCase);

        internal static Func<string, int, string> ReadReleases = (repo, page)
            => BaixarTexto("https://api.github.com/repos/" + repo + "/releases?per_page=" + ReleasesPerPage + "&page=" + page);

        static List<object> Releases(string repo, int page = 1)
        {
            string key = repo + "#" + page;
            lock (_releases)
            {
                if (_releases.TryGetValue(key, out var l)) return l;
                if (_releaseFailures.TryGetValue(key, out var failure)) throw new WebException(failure.Message, failure);
                try { l = Json.Ler(ReadReleases(repo, page)) as List<object> ?? new List<object>(); }
                catch (Exception e)
                {
                    _releaseFailures[key] = e;
                    throw;
                }
                _releases[key] = l;
                return l;
            }
        }

        /// <summary>O release mais novo do repositório com a tag no prefixo e o asset pedido, ou null.</summary>
        public static Lancamento UltimoLancamento(Origem o, bool aceitarPre)
        {
            Lancamento melhor = null;
            Version vMelhor = null;
            foreach (var r in Releases(o.Repo))
            {
                if (Json.Bool(r, "draft")) continue;
                bool pre = Json.Bool(r, "prerelease");
                if (pre && !aceitarPre) continue;
                string tag = Json.Texto(r, "tag_name", "");
                if (!tag.StartsWith(o.Tag, StringComparison.OrdinalIgnoreCase)) continue;
                var asset = Json.Lista(r, "assets").FirstOrDefault(a => string.Equals(Json.Texto(a, "name"), o.Arquivo, StringComparison.OrdinalIgnoreCase));
                if (asset == null) continue;

                string versao = tag.Substring(o.Tag.Length);
                var v = Versoes.Ler(versao);
                if (melhor != null && (v == null || vMelhor != null && v <= vMelhor)) continue;

                string digest = Json.Texto(asset, "digest", "");
                melhor = new Lancamento
                {
                    Tag = tag,
                    Versao = versao,
                    Url = Json.Texto(asset, "browser_download_url"),
                    Sha256 = digest.StartsWith("sha256:") ? digest.Substring(7) : null,
                    Pagina = Json.Texto(r, "html_url"),
                    PreLancamento = pre,
                    Tamanho = Json.LongValue(asset, "size"),
                };
                vMelhor = v;
            }
            return melhor;
        }
    }

    static class Versoes
    {
        /// <summary>"1.2", "1.2.0-beta" ou "v1.2.0" viram Version; texto sem número vira null.</summary>
        public static Version Ler(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            s = s.TrimStart('v', 'V');
            int fim = 0;
            while (fim < s.Length && (char.IsDigit(s[fim]) || s[fim] == '.')) fim++;
            s = s.Substring(0, fim).Trim('.');
            if (s.Length == 0) return null;
            if (!s.Contains('.')) s += ".0";
            return Version.TryParse(s, out var v) ? v : null;
        }
    }
}
