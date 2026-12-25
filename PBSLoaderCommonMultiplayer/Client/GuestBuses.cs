using System;
using System.Collections.Generic;
using System.Linq;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Sync;
using PBSLoaderCommonUtils.Partida;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>Abre os ônibus dos outros jogadores para quem anda a pé, enquanto o fantoche deles está na cena.</summary>
    internal sealed class GuestBuses : IDisposable
    {
        /// <summary>Folga da carroceria anunciada sobre as malhas do ônibus: o interior vem do outro jogador, e as malhas não.</summary>
        const float BodyMarginMetres = 1.5f;

        sealed record OpenBus(WalkableBus Bus, RemotePuppet Puppet, VehicleInterior Interior);

        readonly RemoteRoster _roster;
        readonly PuppetDirector _puppets;
        readonly Dictionary<ushort, (VehicleChoice Vehicle, VehicleInterior Interior)> _interiors = new();
        readonly Dictionary<ushort, OpenBus> _open = new();

        internal GuestBuses(RemoteRoster roster, PuppetDirector puppets) => (_roster, _puppets) = (roster, puppets);

        internal int Count => _open.Count;

        internal void Apply(VehicleInterior interior)
        {
            if (_roster.TryGet(interior.PlayerId, out RemotePlayer owner)) _interiors[owner.Id] = (owner.Vehicle, interior);
        }

        /// <summary>De quem é o ônibus em que o jogador está andando, ou null.</summary>
        internal ushort? OwnerOf(WalkableBus? bus)
        {
            foreach (var (owner, open) in _open)
                if (open.Bus == bus) return owner;
            return null;
        }

        internal WalkableBus? BusOf(ushort owner) => _open.TryGetValue(owner, out OpenBus? open) ? open.Bus : null;

        internal void Tick()
        {
            foreach (ushort owner in _open.Keys.ToList())
                if (Wanted(owner) is not var (puppet, interior) || puppet != _open[owner].Puppet || interior != _open[owner].Interior) Close(owner);
            foreach (ushort owner in _interiors.Keys)
                if (!_open.ContainsKey(owner) && Wanted(owner) is var (puppet, interior)) Open(owner, puppet, interior);
        }

        (RemotePuppet Puppet, VehicleInterior Interior)? Wanted(ushort owner)
        {
            if (!_interiors.TryGetValue(owner, out var known) || !_roster.TryGet(owner, out RemotePlayer player) || player.Vehicle != known.Vehicle) return null;
            if (!_puppets.TryGet(owner, out RemotePuppet puppet) || puppet.Root == null) return null;
            VehicleInterior interior = known.Interior;
            var body = new ColliderBox(0, (interior.BodyMin + interior.BodyMax) / 2f, interior.BodyMax - interior.BodyMin);
            return puppet.Fits(body, BodyMarginMetres) ? (puppet, interior) : null;
        }

        void Open(ushort owner, RemotePuppet puppet, VehicleInterior interior)
        {
            var doors = interior.Doors.Select(d => new InteriorDoorway(d.MaskBit, d.IsLeft ? -1f : 1f, d.MinZ, d.MaxZ, "porta " + (d.MaskBit + 1))).ToArray();
            var bus = new WalkableBus(puppet.Root!, new InteriorMap(interior.BodyMin, interior.BodyMax, interior.Paths, doors), puppet.IsDoorOpen);
            _open[owner] = new OpenBus(bus, puppet, interior);
            AndarAPe.AddGuestBus(bus);
        }

        void Close(ushort owner)
        {
            if (_open.Remove(owner, out OpenBus? open)) AndarAPe.RemoveGuestBus(open.Bus);
        }

        internal void ResetScene()
        {
            foreach (ushort owner in _open.Keys.ToList()) Close(owner);
        }

        public void Dispose()
        {
            ResetScene();
            _interiors.Clear();
        }
    }
}
