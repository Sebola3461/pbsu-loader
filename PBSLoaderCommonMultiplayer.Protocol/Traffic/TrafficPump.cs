using System;
using System.Collections.Generic;
using System.Numerics;
using PBSLoaderCommonMultiplayer.Protocol.Messages;

namespace PBSLoaderCommonMultiplayer.Protocol.Traffic
{
    /// <summary>Jogador na sessão, para o tráfego: destino do lote e ônibus na pista (null antes do primeiro snapshot).</summary>
    public readonly record struct TrafficPlayer(int PeerId, VehicleSnapshot? Snapshot, VehicleLayout? Layout);

    /// <summary>Ritmo do tráfego de uma sessão, igual no servidor dedicado e no host da sala P2P: simula a 20 Hz e envia a 4 Hz.</summary>
    public sealed class TrafficPump
    {
        const long StepIntervalMs = 50;
        const long BroadcastIntervalMs = 250;

        readonly TrafficSimulator _simulator;
        readonly List<PlayerFocus> _foci = new();
        long? _lastStepMs;
        long _nextBroadcastMs;

        public TrafficPump(TrafficSimulator simulator) => _simulator = simulator ?? throw new ArgumentNullException(nameof(simulator));

        public TrafficSimulator Simulator => _simulator;

        /// <summary>Já é hora de um passo ou de um envio; permite não montar a lista de jogadores à toa.</summary>
        public bool IsDue(long clockMs) =>
            _simulator.HasLanes && (_lastStepMs is not { } last || clockMs - last >= StepIntervalMs || clockMs >= _nextBroadcastMs);

        /// <param name="clockMs">Relógio da sessão, o mesmo que os clientes recebem no <see cref="ServerClock"/> e usam nos semáforos.</param>
        /// <param name="players">Quem já entrou na sessão.</param>
        /// <param name="send">Recebe o jogador e o lote codificado dele, para envio não confiável.</param>
        public void Tick(long clockMs, IReadOnlyList<TrafficPlayer> players, Action<int, byte[]> send)
        {
            if (!IsDue(clockMs)) return;
            long elapsedMs = clockMs - (_lastStepMs ??= clockMs);
            if (elapsedMs >= StepIntervalMs)
            {
                _lastStepMs = clockMs;
                _simulator.Step(elapsedMs / 1000.0, clockMs / 1000.0, FociOf(players));
            }

            if (clockMs < _nextBroadcastMs || players.Count == 0) return;
            _nextBroadcastMs = clockMs + BroadcastIntervalMs;
            foreach (TrafficPlayer player in players)
            {
                if (player.Snapshot is not { Sections.Count: > 0 } snapshot) continue;
                send(player.PeerId, _simulator.BatchFor(snapshot.Sections[0].Position, unchecked((uint)clockMs)).Encode());
            }
        }

        List<PlayerFocus> FociOf(IReadOnlyList<TrafficPlayer> players)
        {
            _foci.Clear();
            foreach (TrafficPlayer player in players)
            {
                if (player.Snapshot is not { Sections.Count: > 0 } snapshot) continue;
                var boxes = new List<FootprintBox>(snapshot.Sections.Count);
                VehicleFootprint.AddTo(snapshot.Sections, player.Layout, boxes);
                _foci.Add(new PlayerFocus(snapshot.Sections[0].Position, Vector3.UnitZ, boxes));
            }
            return _foci;
        }
    }
}
