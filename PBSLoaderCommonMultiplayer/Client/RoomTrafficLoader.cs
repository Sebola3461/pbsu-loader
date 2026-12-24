using System;
using System.Diagnostics;
using System.Threading.Tasks;
using MelonLoader;
using PBSLoaderCommonInterface.Localization;
using PBSLoaderCommonMultiplayer.Protocol.Host;
using PBSLoaderCommonMultiplayer.Protocol.Traffic;
using PBSLoaderCommonUtils.Interface;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Lê as faixas de tráfego do mapa da sala fora da thread principal (mapas grandes passam de 10 s) e entrega o simulador
    /// na thread do jogo, em <see cref="TakeReady"/>.
    /// </summary>
    internal sealed class RoomTrafficLoader
    {
        readonly TrafficConfig _config;
        readonly string _mapName;
        readonly Stopwatch _elapsed = Stopwatch.StartNew();
        Task<MapTrafficGraph>? _reading;

        RoomTrafficLoader(TrafficConfig config, string mapsFolder, string mapName)
        {
            _config = config;
            _mapName = mapName;
            _reading = Task.Run(() => MapTrafficLoader.Load(mapsFolder, mapName));
        }

        /// <summary>Começa a leitura, ou devolve null se a sala não sincroniza o tráfego.</summary>
        internal static RoomTrafficLoader? Start(PrivateRoomConfig room, string? mapsFolder)
        {
            if (mapsFolder == null || RoomTraffic.ConfigOf(room.Traffic) is not { } config) return null;
            return new RoomTrafficLoader(config, mapsFolder, room.MapName);
        }

        /// <summary>O simulador, uma única vez, quando a leitura termina; null antes disso e se o mapa não tem faixas.</summary>
        internal TrafficSimulator? TakeReady()
        {
            if (_reading is not { IsCompleted: true } finished) return null;
            _reading = null;
            if (finished.IsFaulted)
            {
                MelonLogger.Warning($"[Multiplayer] tráfego da sala: leitura do mapa \"{_mapName}\" falhou: {finished.Exception!.GetBaseException()}");
                WarnUnavailable();
                return null;
            }
            MapTrafficGraph graph = finished.Result;
            if (graph.Lanes.Count == 0)
            {
                MelonLogger.Warning($"[Multiplayer] tráfego da sala: nenhuma faixa em \"{_mapName}\"; cada jogador fica com o próprio tráfego");
                WarnUnavailable();
                return null;
            }
            MelonLogger.Msg($"[Multiplayer] tráfego da sala ligado: {graph.Lanes.Count} faixa(s), {graph.Signals.Count} gatilho(s) de semáforo, "
                + $"até {_config.MaxVehicles} veículos (mapa lido em {_elapsed.ElapsedMilliseconds} ms)");
            return new TrafficSimulator(graph, _config, Environment.TickCount);
        }

        static void WarnUnavailable() => Avisos.Notificar(PBSLoaderCommonMultiplayerMod.ModName, "trafego", Gravidade.Aviso,
            UiText.Get("mp.room.traffic"), UiText.Get("mp.room.traffic_unavailable"));
    }
}
