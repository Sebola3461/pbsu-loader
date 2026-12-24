using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using PBSLoaderCommonInterface;
using PBSLoaderCommonMultiplayer.Protocol.Sync;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Os outros jogadores no mapa de tela inteira da PBSLoaderCommonInterface, no ônibus ou a pé. Quem está de carona tem o
    /// nome no ônibus em que viaja, porque o dele fica parado onde ele o deixou.
    /// </summary>
    internal sealed class MapPlayers : IDisposable
    {
        // A Interface instalada pode ser anterior ao mapa. Só os métodos que não rodam nesse caso citam os tipos dele.
        static readonly bool _interfaceHasMap = typeof(Telas).Assembly.GetType("PBSLoaderCommonInterface.TripMap") != null;

        readonly PuppetDirector _puppets;
        readonly RemoteWalkerManager _walkers;
        readonly RemoteRoster _roster;
        readonly RideRoster _rides;

        internal MapPlayers(PuppetDirector puppets, RemoteWalkerManager walkers, RemoteRoster roster, RideRoster rides)
        {
            _roster = roster;
            _rides = rides;
            _puppets = puppets;
            _walkers = walkers;
            if (_interfaceHasMap) Register();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        void Register() => TripMap.RegisterMarkers(PBSLoaderCommonMultiplayerMod.ModName, Collect);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Unregister() => TripMap.RemoveMarkers(PBSLoaderCommonMultiplayerMod.ModName);

        void Collect(ICollection<TripMapMarker> markers)
        {
            foreach (RemotePuppet puppet in _puppets.Puppets)
            {
                ushort id = puppet.Player.Id;
                if (_rides.IsRiding(id)) continue;
                Transform? body = _walkers.TryGetHeadAnchor(id, out Transform? walker, out _) ? walker : puppet.Root;
                // Antes da primeira posição recebida o fantoche fica desligado na origem do mapa.
                if (body == null || !body.gameObject.activeSelf) continue;
                Add(markers, id, body, PassengerNames(id).Prepend(puppet.Player.Name));
            }
            if (_roster.OwnId is ushort own && Veiculo.Existe && _rides.HasPassengers(own)) Add(markers, own, Veiculo.Raiz, PassengerNames(own));
        }

        IEnumerable<string> PassengerNames(ushort driverId) =>
            _rides.PassengersOf(driverId).Select(ride => _roster.TryGet(ride.PassengerId, out RemotePlayer passenger) ? passenger.Name : "").Where(name => name.Length > 0);

        static void Add(ICollection<TripMapMarker> markers, ushort id, Transform body, IEnumerable<string> names) =>
            markers.Add(new TripMapMarker(id, string.Join(", ", names), RemotePuppet.ColorOf(id), body.position, body.eulerAngles.y));

        public void Dispose()
        {
            if (_interfaceHasMap) Unregister();
        }
    }
}
