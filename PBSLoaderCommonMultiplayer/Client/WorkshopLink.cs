using System;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Sync;
using PBSLoaderCommonMultiplayer.Protocol.Wire;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;
using static PBSLoaderCommonMultiplayer.Client.LocalVehicleCapture;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Leva o <see cref="BusWorkshop"/> pela rede: manda a ficha do ônibus do jogador, publica a dos outros e passa adiante os
    /// consertos. O que é uma peça e o que quebra, só o mod de falhas sabe.
    /// </summary>
    internal sealed class WorkshopLink : IDisposable
    {
        const float CheckIntervalSeconds = 0.5f;

        /// <summary>Folga da carroceria anunciada sobre as malhas do ônibus: a ficha vem do outro jogador, e as malhas não.</summary>
        const float BodyMarginMetres = 1.5f;

        sealed record Published(GuestWorkshop Workshop, RemotePuppet Puppet);

        readonly ServerConnection _connection;
        readonly RemoteRoster _roster;
        readonly PuppetDirector _puppets;
        readonly Dictionary<ushort, (VehicleChoice Vehicle, BusSheet Sheet)> _sheets = new();
        readonly Dictionary<ushort, Published> _published = new();
        byte[] _sent = Array.Empty<byte>();
        float _nextCheckAt;

        internal WorkshopLink(ServerConnection connection, RemoteRoster roster, PuppetDirector puppets) => (_connection, _roster, _puppets) = (connection, roster, puppets);

        internal bool Supported { get; set; }

        /// <summary>Última ficha enviada, ou null antes da primeira.</summary>
        internal BusSheet? Current { get; private set; }

        internal bool NeedsMechanic(ushort playerId) => _sheets.TryGetValue(playerId, out var known) && known.Sheet is { HasFault: true, AcceptsMechanic: true };

        /// <summary>O <see cref="ChangeVehicle"/> apaga a ficha no servidor; a próxima verificação manda de novo.</summary>
        internal void VehicleAnnounced() => _sent = Array.Empty<byte>();

        internal void Send(float timeSeconds, bool announced, IReadOnlyList<Transform> sections)
        {
            if (!Supported || !announced || sections.Count == 0 || timeSeconds < _nextCheckAt) return;
            _nextCheckAt = timeSeconds + CheckIntervalSeconds;
            if (Veiculo.Raiz is not { } bus || BusWorkshop.OwnSheet?.Invoke() is not { } own) return;
            BusSheet sheet = Read(own, bus, sections[0]);
            if (!sheet.HasValidBody) return;
            byte[] packet = sheet.Encode();
            if (packet.AsSpan().SequenceEqual(_sent)) return;
            if (_sent.Length == 0) MelonLogger.Msg($"[Multiplayer] ficha do ônibus anunciada: {sheet.Parts.Count} peça(s), {packet.Length} bytes");
            (_sent, Current) = (packet, sheet);
            _connection.Send(packet, reliable: true);
        }

        static BusSheet Read(WorkshopSheet own, Transform bus, Transform front)
        {
            BusSheetFlags flags = (own.AcceptsMechanic ? BusSheetFlags.AcceptsMechanic : 0) | (own.HasFault ? BusSheetFlags.HasFault : 0)
                | (own.IsSecured ? BusSheetFlags.IsSecured : 0);
            ColliderBox body = InteriorPublisher.InSection(bus, front, ToNumerics(own.Body.center), ToNumerics(own.Body.size));
            return BusSheet.Create(flags, own.LeakLoudness, body.Center - body.Size / 2f, body.Center + body.Size / 2f, own.Parts.Select(p =>
            {
                ColliderBox box = InteriorPublisher.InSection(bus, front, ToNumerics(p.Center), ToNumerics(p.Size));
                return new SheetPart(p.Kind, p.Index, box.Center, box.Size, p.Reading);
            }));
        }

        /// <summary>Falso para mensagem que não é daqui.</summary>
        internal bool Receive(MessageType? type, ReadOnlySpan<byte> packet)
        {
            try
            {
                switch (type)
                {
                    case MessageType.FailureRules: Apply(FailureRules.Decode(packet)); return true;
                    case MessageType.BusSheet: Apply(BusSheet.Decode(packet)); return true;
                    case MessageType.RepairPart: Repair(RepairPart.Decode(packet)); return true;
                    case MessageType.RepairAnswer: Apply(RepairAnswer.Decode(packet)); return true;
                    default: return false;
                }
            }
            catch (MalformedPacketException)
            {
                return true;
            }
        }

        void Apply(FailureRules rules)
        {
            if (_roster.OwnId is not ushort own) return;
            BusWorkshop.SessionRules = new WorkshopRules(rules.Seed, own, rules.Enabled, rules.Frequency, rules.Allowed, rules.RepairTimePercent / 100f);
        }

        void Apply(BusSheet sheet)
        {
            if (!_roster.TryGet(sheet.PlayerId, out RemotePlayer owner)) return;
            _sheets[owner.Id] = (owner.Vehicle, sheet);
            if (_published.TryGetValue(owner.Id, out Published? open)) open.Workshop.Sheet = ToWorkshop(sheet);
        }

        void Repair(RepairPart repair)
        {
            if (!_roster.TryGet(repair.MechanicId, out RemotePlayer mechanic)) return;
            RepairVerdict verdict = BusWorkshop.RepairOwn?.Invoke(repair.Kind, repair.Index, mechanic.Name) ?? RepairVerdict.NotAccepted;
            _connection.Send(new RepairAnswer(repair.MechanicId, 0, repair.Kind, repair.Index, ToOutcome(verdict)).Encode(), reliable: true);
            _nextCheckAt = 0f;
        }

        void Apply(RepairAnswer answer)
        {
            if (_published.TryGetValue(answer.OwnerId, out Published? open)) open.Workshop.Answer(answer.Kind, answer.Index, ToVerdict(answer.Outcome));
        }

        static RepairOutcome ToOutcome(RepairVerdict verdict) => verdict switch
        {
            RepairVerdict.Done => RepairOutcome.Done,
            RepairVerdict.TooFar => RepairOutcome.TooFar,
            RepairVerdict.NotSecured => RepairOutcome.NotSecured,
            RepairVerdict.TooSoon => RepairOutcome.TooSoon,
            _ => RepairOutcome.NotAccepted,
        };

        static RepairVerdict ToVerdict(RepairOutcome outcome) => outcome switch
        {
            RepairOutcome.Done => RepairVerdict.Done,
            RepairOutcome.TooFar => RepairVerdict.TooFar,
            RepairOutcome.NotSecured => RepairVerdict.NotSecured,
            RepairOutcome.TooSoon => RepairVerdict.TooSoon,
            _ => RepairVerdict.NotAccepted,
        };

        static WorkshopSheet ToWorkshop(BusSheet sheet)
        {
            var body = new Bounds(ToUnity((sheet.BodyMin + sheet.BodyMax) / 2f), ToUnity(sheet.BodyMax - sheet.BodyMin));
            return new WorkshopSheet(sheet.AcceptsMechanic, sheet.HasFault, sheet.IsSecured, sheet.LeakLoudness, body,
                sheet.Parts.Select(p => new WorkshopPart(p.Kind, p.Index, ToUnity(p.Center), ToUnity(p.Size), p.Reading)).ToArray());
        }

        /// <summary>Publica a oficina de quem tem o ônibus na cena e tira a de quem não tem mais.</summary>
        internal void Tick()
        {
            foreach (ushort owner in _published.Keys.ToList())
                if (Wanted(owner) is not { } puppet || puppet != _published[owner].Puppet) Withdraw(owner);
            foreach (ushort owner in _sheets.Keys)
                if (!_published.ContainsKey(owner) && Wanted(owner) is { } puppet) Publish(owner, puppet);
        }

        RemotePuppet? Wanted(ushort owner)
        {
            if (!_roster.TryGet(owner, out RemotePlayer player) || player.Vehicle != _sheets[owner].Vehicle) return null;
            if (!_puppets.TryGet(owner, out RemotePuppet puppet) || puppet.Root == null) return null;
            BusSheet sheet = _sheets[owner].Sheet;
            return puppet.Fits(new ColliderBox(0, (sheet.BodyMin + sheet.BodyMax) / 2f, sheet.BodyMax - sheet.BodyMin), BodyMarginMetres) ? puppet : null;
        }

        void Publish(ushort owner, RemotePuppet puppet)
        {
            var workshop = new GuestWorkshop(puppet.Player.Name, puppet.Root, ToWorkshop(_sheets[owner].Sheet),
                (kind, index) => _connection.Send(new RepairPart(0, owner, kind, index).Encode(), reliable: true));
            _published[owner] = new Published(workshop, puppet);
            BusWorkshop.Add(workshop);
        }

        void Withdraw(ushort owner)
        {
            if (_published.Remove(owner, out Published? open)) BusWorkshop.Remove(open.Workshop);
        }

        internal void ResetScene()
        {
            foreach (ushort owner in _published.Keys.ToList()) Withdraw(owner);
        }

        public void Dispose()
        {
            ResetScene();
            _sheets.Clear();
            BusWorkshop.SessionRules = null;
        }
    }
}
