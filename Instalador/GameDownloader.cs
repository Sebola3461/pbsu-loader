using System;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

namespace PbsuLoader
{
    /// <summary>
    /// Baixa o zip do jogo para um arquivo parcial e continua de onde ele parou, na mesma execução ou em outra.
    /// Não confere o SHA-256: isso é do <see cref="GameInstaller"/>, que também recebe zip de outras origens.
    /// </summary>
    sealed class GameDownloader
    {
        const int MaxFailuresWithoutProgress = 6;
        const int MaxIgnoredResumes = 3;
        const int BufferSize = 1 << 20;
        const int ConnectTimeoutMs = 30_000;
        const int StalledReadTimeoutMs = 60_000;
        const int HttpTooManyRequests = 429;
        static readonly Regex ContentRange = new Regex(@"^bytes (\d+)-\d+/(\d+)$", RegexOptions.IgnoreCase);

        readonly GamePackage _package;
        readonly Action<string> _log;
        readonly Action<long> _onReceived;
        readonly CancellationToken _cancel;
        int _ignoredResumes;

        /// <summary>Espera antes de tentar de novo, pelo número de falhas seguidas.</summary>
        internal Func<int, TimeSpan> RetryDelay = failures => TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, failures)));

        /// <param name="onReceived">Recebe o total de bytes já no arquivo parcial.</param>
        public GameDownloader(GamePackage package, Action<string> log, Action<long> onReceived, CancellationToken cancel)
        {
            _package = package;
            _log = log;
            _onReceived = onReceived;
            _cancel = cancel;
        }

        /// <exception cref="GameInstallException">O endereço não entregou o arquivo inteiro. O parcial fica no disco.</exception>
        /// <exception cref="OperationCanceledException">Cancelado. O parcial fica no disco.</exception>
        public void Download(string url, string partialPath)
        {
            int failures = 0;
            _ignoredResumes = 0;
            while (true)
            {
                long before = LengthOf(partialPath);
                try
                {
                    Receive(url, partialPath);
                    return;
                }
                catch (Exception e) when (e is WebException || e is IOException)
                {
                    _cancel.ThrowIfCancellationRequested();
                    ThrowIfNotTransient(e);
                    failures = LengthOf(partialPath) > before ? 1 : failures + 1;
                    if (failures >= MaxFailuresWithoutProgress)
                        throw new GameInstallException(GameInstallError.NetworkFailure, "a conexão caiu várias vezes seguidas (" + e.Message + ")", e);
                    var delay = RetryDelay(failures);
                    _log("  A conexão caiu (" + e.Message + "). Continuando em " + delay.TotalSeconds.ToString("0") + " s.");
                    _cancel.WaitHandle.WaitOne(delay);
                    _cancel.ThrowIfCancellationRequested();
                }
            }
        }

        static long LengthOf(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;

        static void ThrowIfNotTransient(Exception e)
        {
            if (!((e as WebException)?.Response is HttpWebResponse response)) return;
            using (response)
            {
                int status = (int)response.StatusCode;
                bool refused = status >= 400 && status < 500 && response.StatusCode != HttpStatusCode.RequestTimeout;
                if (!refused) return;
                string reason = status == HttpTooManyRequests ? "pedidos demais" : "o servidor recusou o download";
                throw new GameInstallException(GameInstallError.SourceBlocked, reason + " (HTTP " + status + ")", e);
            }
        }

        void Receive(string url, string partialPath)
        {
            using (var file = OpenPartial(partialPath))
            {
                if (file.Length > _package.Size) file.SetLength(0);
                _onReceived(file.Length);
                if (file.Length == _package.Size) return;

                var request = CreateRequest(url, file.Length);
                using (_cancel.Register(request.Abort))
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    long start = StartOffset(response, file.Length);
                    file.SetLength(start);
                    file.Position = start;
                    using (var body = response.GetResponseStream()) Copy(body, file);
                }
            }
        }

        static FileStream OpenPartial(string partialPath)
        {
            try { return new FileStream(partialPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, BufferSize); }
            catch (IOException e) { throw LocalFailure(e); }
        }

        // Falha do disco não é queda de conexão: tentar de novo pela rede não resolve.
        static GameInstallException LocalFailure(IOException e) => DiskSpace.IsDiskFull(e)
            ? new GameInstallException(GameInstallError.NotEnoughSpace, "o disco encheu durante o download", e)
            : new GameInstallException(GameInstallError.FileUnavailable, "não consegui gravar o download no disco (" + e.Message + ")", e);

        static HttpWebRequest CreateRequest(string url, long alreadyReceived)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "pbsu-loader/" + Programa.Versao;
            request.Timeout = ConnectTimeoutMs;
            request.ReadWriteTimeout = StalledReadTimeoutMs;
            if (alreadyReceived > 0) request.AddRange(alreadyReceived);
            return request;
        }

        /// <summary>De que byte a resposta começa; recusa resposta que não é o zip do catálogo.</summary>
        long StartOffset(HttpWebResponse response, long requested)
        {
            if (!IsTrustedAddress(response.ResponseUri))
                throw new GameInstallException(GameInstallError.SourceBlocked, "o endereço redirecionou para uma conexão sem segurança");
            // O Drive responde 200 com uma página HTML quando o arquivo passa do limite de downloads.
            if ((response.ContentType ?? "").StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
                throw new GameInstallException(GameInstallError.SourceBlocked, "veio uma página de aviso no lugar do arquivo (limite de downloads)");

            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                var range = ContentRange.Match(response.Headers[HttpResponseHeader.ContentRange] ?? "");
                bool matches = range.Success && range.Groups[1].Value == requested.ToString() && range.Groups[2].Value == _package.Size.ToString();
                if (matches)
                {
                    _ignoredResumes = 0;
                    return requested;
                }
            }
            else if (response.ContentLength == _package.Size)
            {
                // Um CDN pode mandar o arquivo inteiro num pedido e aceitar a retomada no seguinte: insistir poupa o que já baixou.
                if (requested > 0 && ++_ignoredResumes < MaxIgnoredResumes) throw new IOException("o servidor não continuou de onde o download parou");
                _ignoredResumes = 0;
                return 0;
            }
            throw new GameInstallException(GameInstallError.SourceChanged, "o arquivo do servidor não é o do catálogo");
        }

        // http só na própria máquina, para os testes; o catálogo já recusa endereço sem https.
        static bool IsTrustedAddress(Uri uri) => uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback;

        void Copy(Stream body, FileStream file)
        {
            var buffer = new byte[BufferSize];
            int read;
            while ((read = body.Read(buffer, 0, buffer.Length)) > 0)
            {
                _cancel.ThrowIfCancellationRequested();
                if (file.Position + read > _package.Size)
                    throw new GameInstallException(GameInstallError.SourceChanged, "o servidor mandou mais dados que o esperado");
                Write(file, buffer, read);
                _onReceived(file.Position);
            }
            if (file.Position < _package.Size) throw new IOException("o servidor encerrou antes do fim");
        }

        static void Write(FileStream file, byte[] buffer, int count)
        {
            try { file.Write(buffer, 0, count); }
            catch (IOException e) { throw LocalFailure(e); }
        }
    }
}
