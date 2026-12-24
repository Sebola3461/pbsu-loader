using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace PBSLoaderCommonInterface.MapView
{
    internal enum MapImageState { Drawing, Ready, Unavailable }

    /// <summary>
    /// Prepara a imagem de um mapa em segundo plano: do disco quando já existe, ou desenhando e gravando. O registro é
    /// chamado da thread de trabalho.
    /// </summary>
    internal sealed class MapImageJob : IDisposable
    {
        // O jogo está carregando o mesmo mapa; mais threads que isso disputariam processador e disco com ele.
        const int TextureWorkers = 2;

        readonly CancellationTokenSource _cancellation = new();
        readonly Task<MapTileSet> _work;

        internal MapImageJob(string mapsFolder, string mapName, MapImageCache cache, Action<string> log)
        {
            MapName = mapName;
            _work = Task.Factory.StartNew(() => Prepare(mapsFolder, mapName, cache, log, _cancellation.Token),
                _cancellation.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        internal string MapName { get; }

        internal MapImageState State => !_work.IsCompleted ? MapImageState.Drawing : Tiles != null ? MapImageState.Ready : MapImageState.Unavailable;

        /// <summary>O mapa pronto; null enquanto trabalha, em mapa sem modelos de mod, ou se falhou.</summary>
        internal MapTileSet Tiles => _work.IsCompletedSuccessfully ? _work.Result : null;

        static MapTileSet Prepare(string mapsFolder, string mapName, MapImageCache cache, Action<string> log, CancellationToken cancellation)
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
            try
            {
                var clock = Stopwatch.StartNew();
                MapSource source = MapSource.Find(mapsFolder, mapName);
                if (source == null) return null;
                MapImage image = cache.Read(source) ?? Draw(source, cache, log, cancellation);
                if (image == null) return null;
                var tiles = MapTileSet.From(image, MapImageBuilder.Background, cancellation);
                log($"mapa \"{source.Name}\" pronto em {clock.Elapsed.TotalSeconds:0.0} s ({image.Width}x{image.Height})");
                return tiles;
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception e)
            {
                log($"mapa \"{mapName}\" não pôde ser desenhado: {e.Message}");
                return null;
            }
        }

        static MapImage Draw(MapSource source, MapImageCache cache, Action<string> log, CancellationToken cancellation)
        {
            log($"mapa \"{source.Name}\": desenhando pela primeira vez ou depois de uma mudança nos arquivos");
            MapImage image = MapImageBuilder.Build(source, TextureWorkers, log, cancellation);
            if (image != null && !cache.Write(source, image)) log($"mapa \"{source.Name}\": sem espaço ou permissão para gravar a imagem");
            return image;
        }

        public void Dispose() => _cancellation.Cancel();
    }
}
