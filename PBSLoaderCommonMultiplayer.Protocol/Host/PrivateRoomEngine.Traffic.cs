using System;
using System.Collections.Generic;
using PBSLoaderCommonMultiplayer.Protocol.Traffic;

namespace PBSLoaderCommonMultiplayer.Protocol.Host
{
    public enum RoomTrafficLevel : byte
    {
        /// <summary>Cada jogador fica com o tráfego do próprio jogo.</summary>
        Off,
        Light,
        Normal,
        Heavy,
    }

    public static class RoomTraffic
    {
        /// <summary>Configuração do nível, ou null com o tráfego sincronizado desligado.</summary>
        public static TrafficConfig? ConfigOf(RoomTrafficLevel level) => level switch
        {
            RoomTrafficLevel.Light => TrafficConfig.Default with { MaxVehicles = 20, MaxPerPlayer = 20 },
            RoomTrafficLevel.Normal => TrafficConfig.Default,
            RoomTrafficLevel.Heavy => TrafficConfig.Default with { MaxVehicles = 80, MaxPerPlayer = 40 },
            _ => null,
        };
    }

    public sealed partial class PrivateRoomEngine
    {
        TrafficPump? _traffic;

        /// <summary>
        /// Liga o tráfego depois que o mapa foi lido, com a sala já aberta. Até lá, e em mapa sem faixas, ninguém recebe
        /// lote nenhum e o tráfego nativo de cada jogador continua.
        /// </summary>
        public void StartTraffic(TrafficSimulator simulator) => _traffic = new TrafficPump(simulator);

        void TickTraffic(long clockMs)
        {
            if (_traffic == null || !_traffic.IsDue(clockMs)) return;
            var players = new List<TrafficPlayer>(_slots.Count);
            foreach (Slot slot in _slots.Values)
                if (slot.Joined) players.Add(new TrafficPlayer(slot.PeerId, slot.LatestSnapshot, _rides.LayoutOf(slot.PlayerId)));
            _traffic.Tick(clockMs, players, (peerId, batch) => _transport.Send(peerId, batch, reliable: false));
        }
    }
}
