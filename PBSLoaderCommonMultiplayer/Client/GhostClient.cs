using System;
using System.Linq;
using System.Net;
using PBSLoaderCommonMultiplayer.Protocol.Joining;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Security;
using PBSLoaderCommonMultiplayer.Protocol.Sync;
using PBSLoaderCommonMultiplayer.Protocol.Wire;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Segundo jogador dentro do próprio jogo, só para o autoteste: entra no mesmo servidor e repete o ônibus local deslocado
    /// em X, para conferir o caminho captura → servidor → outro cliente nos dois sentidos.
    /// </summary>
    internal sealed class GhostClient : IDisposable
    {
        internal const string PlayerName = "fantasma";
        internal const float DefaultOffsetMetres = 15f;

        readonly ServerConnection _connection;
        SnapshotPacer? _pacer;

        internal GhostClient(IPEndPoint server, byte[] catalogSha256, byte[] serverPublicKey, VehicleChoice vehicle, long nowMs, PlayerIdentity? identity = null) =>
            _connection = new ServerConnection(server, new JoinHandshake(PlayerName, catalogSha256, null, vehicle, nowMs, serverPublicKey, identity));

        internal RemoteRoster Roster { get; } = new();

        internal float OffsetMetres { get; set; } = DefaultOffsetMetres;

        internal byte Passengers { get; set; }

        // Com valor, o ônibus do fantasma fica parado nestas posições de mapa em vez de repetir o ônibus local.
        internal System.Collections.Generic.IReadOnlyList<SectionPose>? ParkedAt { get; set; }

        internal TrafficBatch? LastTraffic { get; private set; }

        // Com valor, o fantasma anda a pé nesta posição de mapa em vez de só dirigir.
        internal System.Numerics.Vector3? WalkingAt { get; set; }

        bool _sentWalking;

        internal bool Joined => _pacer != null && !_connection.Lost;

        /// <summary>Por que o servidor recusou ou tirou o fantasma.</summary>
        internal Rejected? Refusal => _connection.LostNotice ?? _connection.Handshake.Rejection;

        internal void Tick(long nowMs, LocalVehicleState? mirror)
        {
            _connection.Poll(nowMs);
            if (_pacer == null && _connection.Handshake.State == JoinState.Joined && Roster.Start(_connection.Handshake.Welcome!))
            {
                _pacer = new SnapshotPacer(Roster.SnapshotRateHz);
                _connection.SessionPacket = packet =>
                {
                    if (!ApplyRide(packet)) Roster.Apply(packet, JoinFlow.NowMs);
                };
            }
            if (!Joined || mirror == null || !_pacer!.IsDue(nowMs)) return;
            SendWalkerState();
            var offset = new System.Numerics.Vector3(OffsetMetres, 0, 0);
            LocalVehicleState shifted = mirror with
            {
                Sections = ParkedAt ?? mirror.Sections.Select(p => p with { Position = p.Position + offset }).ToArray(),
                Passengers = Passengers,
                DoorsOpenMask = DoorsOpen ? (byte)1 : mirror.DoorsOpenMask,
            };
            _connection.Send(_pacer.Build(shifted, nowMs).Encode(), reliable: false);
        }

        internal bool DoorsOpen { get; set; }

        internal RideRoster Rides { get; } = new();

        internal RideRefusal? LastRefusal { get; private set; }

        internal void RequestRide(ushort driverId, byte seat)
        {
            LastRefusal = null;
            _connection.Send(new RideRequest(driverId, seat).Encode(), reliable: true);
        }

        bool ApplyRide(ReadOnlySpan<byte> packet)
        {
            try
            {
                switch (MessageCodec.PeekType(packet))
                {
                    case MessageType.RideState: Rides.Apply(RideState.Decode(packet)); return true;
                    case MessageType.RideOptions: Rides.Apply(RideOptions.Decode(packet)); return true;
                    case MessageType.RideRefused: LastRefusal = RideRefused.Decode(packet).Reason; return true;
                    case MessageType.WalkerAboard: LastAboard = WalkerAboard.Decode(packet); return true;
                    case MessageType.RepairPart: AnswerRepair(RepairPart.Decode(packet)); return true;
                    case MessageType.RepairAnswer: LastRepairAnswer = RepairAnswer.Decode(packet); return true;
                    case MessageType.TrafficBatch: LastTraffic = TrafficBatch.Decode(packet); return true;
                    default: return false;
                }
            }
            catch (MalformedPacketException)
            {
                return true;
            }
        }

        /// <summary>Último conserto que outro jogador fez no ônibus do fantasma.</summary>
        internal RepairPart? LastRepair { get; private set; }

        internal RepairAnswer? LastRepairAnswer { get; private set; }

        internal BusSheet? Sheet { get; private set; }

        internal void AnnounceSheet(BusSheet sheet)
        {
            Sheet = sheet with { PlayerId = 0 };
            _connection.Send(Sheet.Encode(), reliable: true);
        }

        internal void RequestRepair(ushort ownerId, byte kind, byte index)
        {
            LastRepairAnswer = null;
            _connection.Send(new RepairPart(0, ownerId, kind, index).Encode(), reliable: true);
        }

        void AnswerRepair(RepairPart repair)
        {
            LastRepair = repair;
            _connection.Send(new RepairAnswer(repair.MechanicId, 0, repair.Kind, repair.Index, RepairOutcome.Done).Encode(), reliable: true);
        }

        internal void AnnounceSign(string sign) => _connection.Send(new SetSign(sign).Encode(), reliable: true);

        internal void AnnounceVisual(VisualOffer offer) => _connection.Send(offer.Encode(), reliable: true);

        internal void AnnounceInterior(VehicleInterior interior) => _connection.Send((interior with { PlayerId = 0 }).Encode(), reliable: true);

        /// <summary>Último aviso de que alguém está andando dentro de um ônibus.</summary>
        internal WalkerAboard? LastAboard { get; private set; }

        /// <summary>Com valor, o fantasma anda dentro do ônibus de outro jogador.</summary>
        internal WalkerAboard? AboardAt { get; set; }

        internal void AnnounceLayout(VehicleLayout layout) => _connection.Send((layout with { PlayerId = 0 }).Encode(), reliable: true);

        void SendWalkerState()
        {
            if (AboardAt is { } aboard)
            {
                _connection.Send(aboard.Encode(), reliable: false);
                _sentWalking = true;
            }
            else if (WalkingAt is { } position)
            {
                _connection.Send(new PlayerWalkerState(0, WalkerFlags.Active, position, 0f, 0f).Encode(), reliable: false);
                _sentWalking = true;
            }
            else if (_sentWalking)
            {
                _connection.Send(new PlayerWalkerState(0, WalkerFlags.None, System.Numerics.Vector3.Zero, 0f, 0f).Encode(), reliable: true);
                _sentWalking = false;
            }
        }

        public void Dispose() => _connection.Dispose();
    }
}
