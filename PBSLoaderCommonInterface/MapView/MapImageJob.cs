using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace PBSLoaderCommonInterface.MapView
{
    /// <summary>
    /// Prepara a imagem de um mapa em segundo plano: do disco quando já existe, ou desenhando e gravando. O registro é
    /// chamado da thread de trabalho.
    /// </summary>
    internal sealed class MapImageJob : IDisposable
    {
        // O jogo está carregando o mesmo mapa; mais threads que isso disputariam processador e disco com ele.
        const int TextureWorkers = 2;

        readonly CancellationTokenSource _cancellation = new();
        readonly Task<MapImage> _work;

        internal MapImageJob(string mapsFolder, string mapName, MapImageCache cache, Action<string> log)
        {
            MapName = mapName;
            _work = Task.Factory.StartNew(() => Prepare(mapsFolder, mapName, cache, log, _cancellation.Token),
                _cancellation.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        internal string MapName { get; }

        internal bool Finished => _work.IsCompleted;

        /// <summary>A imagem pronta; null enquanto trabalha, em mapa sem modelos de mod, ou se falhou.</summary>
        internal MapImage Image => _work.IsCompletedSuccessfully ? _work.Result : null;

        static MapImage Prepare(string mapsFolder, string mapName, MapImageCache cache, Action<string> log, CancellationToken cancellation)
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            try
            {
                var clock = Stopwatch.StartNew();
                MapSource source = MapSource.Find(mapsFolder, mapName);
                if (source == null) return null;
                MapImage image = cache.Read(source);
                if (image != null)
                {
                    log($"mapa \"{source.Name}\" lido do disco em {clock.ElapsedMilliseconds} ms");
                    return image;
                }
                image = MapImageBuilder.Build(source, TextureWorkers, log, cancellation);
                if (image == null) return null;
                bool saved = cache.Write(source, image);
                log($"mapa \"{source.Name}\" desenhado em {clock.Elapsed.TotalSeconds:0.0} s ({image.Width}x{image.Height}){(saved ? "" : ", sem espaço ou permissão para gravar")}");
                return image;
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception e)
            {
                log($"mapa \"{mapName}\" não pôde ser desenhado: {e.Message}");
                return null;
            }
        }

        public void Dispose() => _cancellation.Cancel();
    }
}
