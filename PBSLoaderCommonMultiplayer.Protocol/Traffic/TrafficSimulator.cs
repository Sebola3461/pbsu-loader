using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PBSLoaderCommonMultiplayer.Protocol.Messages;

namespace PBSLoaderCommonMultiplayer.Protocol.Traffic
{
    /// <summary>Configuração do tráfego AI simulado para a sessão.</summary>
    public sealed record TrafficConfig(bool Enabled, int MaxVehicles, float RadiusMetres, int MaxPerPlayer)
    {
        public static readonly TrafficConfig Default = new(Enabled: true, MaxVehicles: 40, RadiusMetres: 220f, MaxPerPlayer: 24);
    }

    /// <summary>
    /// Jogador ativo visto pelo simulador: <see cref="Position"/> serve ao spawn e ao raio de envio, e
    /// <see cref="Boxes"/> é a área do ônibus em que o tráfego não pode bater. Sem ela, vale um ônibus de 12 m centrado
    /// na posição.
    /// </summary>
    public readonly record struct PlayerFocus(Vector3 Position, Vector3 Forward, IReadOnlyList<FootprintBox>? Boxes = null);

    /// <summary>
    /// Simulador autoritativo de tráfego AI em trilhos 1D (sem Unity e sem motor de física). Mantém veículos apenas no
    /// entorno dos jogadores, não bate em ônibus de jogador (<see cref="VehicleAvoidance"/>), respeita distância segura para
    /// outros carros e para nos semáforos vermelhos pelo mesmo <see cref="Protocol.Sync.TrafficLightClock"/> dos clientes.
    /// </summary>
    public sealed class TrafficSimulator
    {
        const float CruiseSpeedMs = 12.2f; // ~44 km/h
        const float BusCruiseSpeedMs = 10.4f; // ~37 km/h
        const float AccelMs2 = 3.2f;
        const float BrakeMs2 = 7.5f;
        const float MinSpawnDistance = 60f;
        const float SpawnClearance = 20f;
        const float DespawnMargin = 75f;
        const float StopLightMinAheadMetres = 1.5f;
        const float StopLightDetectMetres = 12.0f;
        const float PeerDetectMetres = 16f;
        const float PeerLateralCorridorMetres = 2.1f;
        const float DeadlockLimitSeconds = 15f;
        const float JustifiedWaitLimitSeconds = 120f;
        const byte DistinctCarModels = 32;
        const byte DistinctBusModels = 12;

        sealed class Agent
        {
            public ushort Id;
            public TrafficLane Lane = null!;
            public float Distance;
            public float SpeedMs;
            public float DeadlockSeconds;
            public float JustifiedWaitSeconds;
            public bool WaitJustified;
            public byte Model;
            public bool IsBus;
            public Vector3 Position;
            public Vector3 Forward = Vector3.UnitZ;
            public float YawDegrees;
            public TrafficFlags Flags;
        }

        readonly MapTrafficGraph _graph;
        readonly TrafficConfig _config;
        readonly Random _rng;
        readonly List<Agent> _agents = new();
        readonly List<FootprintBox> _playerBoxes = new();
        ushort _nextId = 1;
        double _spawnCooldown;

        public TrafficSimulator(MapTrafficGraph graph, TrafficConfig config, int seed = 2026)
        {
            _graph = graph;
            _config = config;
            _rng = new Random(seed);
            if (_graph.Signals.Count > 0 && _graph.Lanes.All(l => l.Stops.Count == 0))
                MapTrafficLoader.BindSignalsToLanes(_graph.Lanes, _graph.Signals);
        }

        public bool HasLanes => _graph.Lanes.Count > 0;
        public int ActiveCount => _agents.Count;
        public int LaneCount => _graph.Lanes.Count;
        public int SignalCount => _graph.Signals.Count;

        public void Step(double dtSeconds, double serverTimeSeconds, IReadOnlyList<PlayerFocus> players)
        {
            if (!_config.Enabled || _graph.Lanes.Count == 0) return;
            float dt = (float)Math.Clamp(dtSeconds, 0.005, 0.25);

            if (players.Count == 0)
            {
                _agents.Clear();
                return;
            }

            CollectPlayerBoxes(players);
            float despawnSq = (_config.RadiusMetres + DespawnMargin) * (_config.RadiusMetres + DespawnMargin);

            // 1. Atualiza cinemática 1D de cada veículo ativo e remove os que saíram do raio ou terminaram a faixa.
            for (int i = _agents.Count - 1; i >= 0; i--)
            {
                Agent a = _agents[i];
                bool finishedLane = !a.Lane.Loop && a.Distance >= a.Lane.TotalLength - 1f;
                if (finishedLane || MinDistSqToPlayers(a.Position, players) > despawnSq || !Advance(a, dt, serverTimeSeconds))
                    _agents.RemoveAt(i);
            }

            // 2. Spawna novos veículos gradualmente em faixas próximas aos jogadores até o limite configurado.
            _spawnCooldown -= dt;
            if (_spawnCooldown <= 0.0 && _agents.Count < _config.MaxVehicles)
            {
                _spawnCooldown = 0.25;
                int attempts = Math.Min(6, _config.MaxVehicles - _agents.Count);
                for (int attempt = 0; attempt < attempts && _agents.Count < _config.MaxVehicles; attempt++)
                    TrySpawnNear(players);
            }
        }

        void CollectPlayerBoxes(IReadOnlyList<PlayerFocus> players)
        {
            _playerBoxes.Clear();
            foreach (PlayerFocus player in players)
            {
                if (player.Boxes != null) _playerBoxes.AddRange(player.Boxes);
                else _playerBoxes.Add(new FootprintBox(player.Position, player.Forward, VehicleAvoidance.BusHalfLength, VehicleAvoidance.BusHalfWidth, Vector3.Zero));
            }
        }

        /// <summary>Anda um passo; falso quando o veículo ficou preso tempo demais e deve sair.</summary>
        bool Advance(Agent a, float dt, double serverTimeSeconds)
        {
            (_, _, Vector3 fwd, float speedMult, _) = a.Lane.Sample(a.Distance);
            float desired = (a.IsBus ? BusCruiseSpeedMs : CruiseSpeedMs) * speedMult;

            bool redLight = IsRedLightAhead(a, serverTimeSeconds);
            ObstacleAhead? player = FindPlayerAhead(a, fwd);
            bool peerBlocks = IsPeerAhead(a, fwd, out float peerSpeed, out bool peerWaitJustified);
            float limit = peerBlocks ? peerSpeed : float.MaxValue;
            if (redLight) limit = 0f;
            if (player is { } obstacle) limit = Math.Min(limit, VehicleAvoidance.AllowedSpeedMs(obstacle));

            bool blocked = limit < desired;
            a.WaitJustified = redLight || player != null || peerWaitJustified;
            desired = Math.Min(desired, limit);

            bool braking = desired < a.SpeedMs - 0.6f || (blocked && a.SpeedMs < 1.5f);
            a.SpeedMs = desired > a.SpeedMs
                ? Math.Min(desired, a.SpeedMs + AccelMs2 * dt)
                : Math.Max(desired, a.SpeedMs - BrakeMs2 * dt);
            if (!KeepsWaiting(a, blocked, dt)) return false;

            Move(a, player, dt, braking);
            return true;
        }

        /// <summary>Conta o tempo parado; falso quando passou do limite, mais longo atrás de semáforo ou de ônibus de jogador.</summary>
        static bool KeepsWaiting(Agent a, bool blocked, float dt)
        {
            if (!blocked || a.SpeedMs >= 0.4f)
            {
                a.DeadlockSeconds = 0f;
                a.JustifiedWaitSeconds = 0f;
                return true;
            }
            if (a.WaitJustified)
            {
                a.DeadlockSeconds = 0f;
                a.JustifiedWaitSeconds += dt;
                return a.JustifiedWaitSeconds < JustifiedWaitLimitSeconds;
            }
            a.DeadlockSeconds += dt;
            return a.DeadlockSeconds < DeadlockLimitSeconds;
        }

        static void Move(Agent a, ObstacleAhead? player, float dt, bool braking)
        {
            float advance = a.SpeedMs * dt;
            // Ônibus que entra em cima da hora não dá espaço nem para a freada máxima: o carro para onde está.
            if (player is { } obstacle && advance > obstacle.GapMetres + obstacle.SpeedAlongMs * dt)
            {
                advance = 0f;
                a.SpeedMs = 0f;
            }
            a.Distance += advance;
            if (a.Lane.Loop && a.Lane.TotalLength > 0.1f) a.Distance %= a.Lane.TotalLength;

            (a.Position, a.YawDegrees, a.Forward, _, TrafficFlags blinkers) = a.Lane.Sample(a.Distance);
            a.Flags = (a.IsBus ? TrafficFlags.IsBus : TrafficFlags.None)
                | (braking ? TrafficFlags.Braking : TrafficFlags.None)
                | blinkers;
        }

        /// <summary>Seleciona os veículos mais próximos dentro do raio de interesse do jogador.</summary>
        public TrafficBatch BatchFor(Vector3 playerPos, uint serverTimeMs)
        {
            if (_agents.Count == 0 || !_config.Enabled)
                return new TrafficBatch(serverTimeMs, Array.Empty<TrafficVehicleState>());

            float radiusSq = _config.RadiusMetres * _config.RadiusMetres;
            var candidates = new List<(float DistSq, Agent Agent)>();
            foreach (Agent a in _agents)
            {
                float d2 = DistSqXZ(playerPos, a.Position);
                if (d2 <= radiusSq) candidates.Add((d2, a));
            }
            if (candidates.Count == 0)
                return new TrafficBatch(serverTimeMs, Array.Empty<TrafficVehicleState>());

            candidates.Sort((x, y) => x.DistSq.CompareTo(y.DistSq));
            int count = Math.Min(candidates.Count, Math.Min(_config.MaxPerPlayer, TrafficBatch.MaxVehiclesPerPacket));
            var states = new TrafficVehicleState[count];
            for (int i = 0; i < count; i++)
            {
                Agent a = candidates[i].Agent;
                states[i] = new TrafficVehicleState(a.Id, a.Model, a.Flags, a.Position, a.YawDegrees, a.SpeedMs * 3.6f);
            }
            return new TrafficBatch(serverTimeMs, states);
        }

        // Só os semáforos vinculados à própria faixa: a via transversal do cruzamento não segura este veículo.
        static bool IsRedLightAhead(Agent self, double serverTimeSeconds)
        {
            float detect = StopLightDetectMetres + (self.IsBus ? 13f : 5.5f) * 0.35f;
            foreach (LaneStop stop in self.Lane.Stops)
            {
                float ahead = stop.DistanceOnLane - self.Distance;
                if (self.Lane.Loop && ahead < -self.Lane.TotalLength * 0.5f) ahead += self.Lane.TotalLength;
                if (ahead < StopLightMinAheadMetres || ahead > detect) continue;
                if (stop.Signal.IsStoppedAt(serverTimeSeconds)) return true;
            }
            return false;
        }

        ObstacleAhead? FindPlayerAhead(Agent self, Vector3 fwd)
        {
            var probe = new TrafficProbe(self.Position, fwd, self.SpeedMs,
                self.IsBus ? VehicleAvoidance.BusHalfLength : VehicleAvoidance.CarHalfLength,
                self.IsBus ? VehicleAvoidance.BusHalfWidth : VehicleAvoidance.CarHalfWidth);
            return VehicleAvoidance.FindAhead(_playerBoxes, probe, ahead => self.Lane.Sample(self.Distance + ahead).Position);
        }

        bool IsPeerAhead(Agent self, Vector3 fwd, out float matchSpeed, out bool waitJustified)
        {
            matchSpeed = float.MaxValue;
            waitJustified = false;
            bool blocked = false;
            foreach (Agent other in _agents)
            {
                if (other == self || !IsInPeerCorridor(self, other, fwd, out float along)) continue;
                blocked = true;
                float stopGap = 9.5f + (other.IsBus ? 4f : 0f) + (self.IsBus ? 3.5f : 0f);
                matchSpeed = Math.Min(matchSpeed, along <= stopGap ? 0f : other.SpeedMs * 0.85f);
                if (other.WaitJustified && along <= stopGap + 4f) waitJustified = true;
            }
            return blocked;
        }

        static bool IsInPeerCorridor(Agent self, Agent other, Vector3 fwd, out float along)
        {
            Vector3 d = other.Position - self.Position;
            along = d.X * fwd.X + d.Z * fwd.Z;
            if (MathF.Abs(d.Y) > VehicleFootprint.MaxHeightGapMetres) return false;
            float detect = PeerDetectMetres + (other.IsBus ? 6f : 0f) + (self.IsBus ? 4f : 0f);
            if (along <= 0.5f || along > detect) return false;
            float lateral = MathF.Abs(d.X * -fwd.Z + d.Z * fwd.X);
            return lateral <= PeerLateralCorridorMetres && fwd.X * other.Forward.X + fwd.Z * other.Forward.Z >= 0.65f;
        }

        void TrySpawnNear(IReadOnlyList<PlayerFocus> players)
        {
            PlayerFocus anchor = players[_rng.Next(players.Count)];
            float minSq = MinSpawnDistance * MinSpawnDistance;
            float maxSq = _config.RadiusMetres * _config.RadiusMetres;
            float clearSq = SpawnClearance * SpawnClearance;

            for (int tries = 0; tries < 10; tries++)
            {
                TrafficLane lane = _graph.Lanes[_rng.Next(_graph.Lanes.Count)];
                if (!LaneBoundsNear(lane, anchor.Position, _config.RadiusMetres)) continue;

                // Escolhe um ponto aleatório na faixa que esteja no anel [MinSpawnDistance..RadiusMetres].
                int ptIdx = _rng.Next(Math.Max(1, lane.Points.Count - 2));
                LanePoint pt = lane.Points[ptIdx];
                float d2 = DistSqXZ(anchor.Position, pt.Position);
                if (d2 < minSq || d2 > maxSq) continue;

                // Nunca spawna colado em outro jogador nem em outro veículo AI.
                if (MinDistSqToPlayers(pt.Position, players) < minSq) continue;
                bool overlap = false;
                foreach (Agent existing in _agents)
                {
                    if (DistSqXZ(existing.Position, pt.Position) < clearSq) { overlap = true; break; }
                }
                if (overlap) continue;

                bool isBus = lane.AllowsBuses && _rng.Next(6) == 0;
                (Vector3 pos, float yaw, Vector3 fwd, float speedMult, TrafficFlags blinkers) = lane.Sample(pt.Distance);
                ushort id = _nextId++;
                if (_nextId == 0) _nextId = 1;

                _agents.Add(new Agent
                {
                    Id = id,
                    Lane = lane,
                    Distance = pt.Distance,
                    SpeedMs = (isBus ? BusCruiseSpeedMs : CruiseSpeedMs) * speedMult * 0.7f,
                    Model = (byte)_rng.Next(isBus ? DistinctBusModels : DistinctCarModels),
                    IsBus = isBus,
                    Position = pos,
                    YawDegrees = yaw,
                    Forward = fwd,
                    Flags = (isBus ? TrafficFlags.IsBus : TrafficFlags.None) | blinkers,
                });
                return;
            }
        }

        static bool LaneBoundsNear(TrafficLane lane, Vector3 pos, float radius) =>
            pos.X >= lane.BoundsMin.X - radius && pos.X <= lane.BoundsMax.X + radius
            && pos.Z >= lane.BoundsMin.Z - radius && pos.Z <= lane.BoundsMax.Z + radius;

        static float MinDistSqToPlayers(Vector3 pos, IReadOnlyList<PlayerFocus> players)
        {
            float best = float.MaxValue;
            for (int i = 0; i < players.Count; i++)
            {
                float d2 = DistSqXZ(pos, players[i].Position);
                if (d2 < best) best = d2;
            }
            return best;
        }

        static float DistSqXZ(Vector3 a, Vector3 b)
        {
            float dx = a.X - b.X, dz = a.Z - b.Z;
            return dx * dx + dz * dz;
        }
    }
}
