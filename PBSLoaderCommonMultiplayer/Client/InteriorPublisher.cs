using System.Collections.Generic;
using System.Linq;
using MelonLoader;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Sync;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;
using static PBSLoaderCommonMultiplayer.Client.LocalVehicleCapture;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Manda aos outros jogadores por onde dá para andar no ônibus do jogador, só se a sessão aceitar
    /// (<see cref="SessionFeatures.HasInteriors"/>).
    /// </summary>
    internal sealed class InteriorPublisher
    {
        const float CheckIntervalSeconds = 2f;

        readonly ServerConnection _connection;
        InteriorMap? _sent;
        float _nextCheckAt;

        internal InteriorPublisher(ServerConnection connection) => _connection = connection;

        internal bool Supported { get; set; }

        internal VehicleInterior? Current { get; private set; }

        /// <param name="announced">O ônibus atual já foi anunciado com <see cref="ChangeVehicle"/>, que apaga o interior anterior.</param>
        internal void Tick(float timeSeconds, bool announced, IReadOnlyList<Transform> sections)
        {
            if (!Supported || !announced || sections.Count == 0 || timeSeconds < _nextCheckAt) return;
            _nextCheckAt = timeSeconds + CheckIntervalSeconds;
            if (AndarAPe.OwnInterior is not { HasPaths: true } map || map == _sent) return;
            _sent = map;
            VehicleInterior interior = Read(map, Veiculo.Raiz, sections[0]);
            if (!interior.HasValidBody) return;
            Current = interior;
            byte[] packet = interior.Encode();
            _connection.Send(packet, reliable: true);
            MelonLogger.Msg($"[Multiplayer] interior do ônibus anunciado: {interior.Paths.Count} caminho(s), {interior.Doors.Count} porta(s), {packet.Length} bytes");
        }

        /// <summary>Uma caixa em coordenadas do ônibus, passada para as da seção da frente.</summary>
        internal static ColliderBox InSection(Transform bus, Transform front, System.Numerics.Vector3 center, System.Numerics.Vector3 size) =>
            SectionSpace.Box(0, SectionSpace.Corners(center, size).Select(c => ToNumerics(bus.TransformPoint(ToUnity(c)))).ToArray(), ToNumerics(front.position), ToNumerics(front.rotation));

        // O fantoche monta a seção com escala 1: os pontos vão em metros da seção da frente, e não na escala do ônibus em jogo.
        static VehicleInterior Read(InteriorMap map, Transform bus, Transform front)
        {
            System.Numerics.Vector3 position = ToNumerics(front.position);
            System.Numerics.Quaternion rotation = ToNumerics(front.rotation);
            System.Numerics.Vector3 PointInSection(System.Numerics.Vector3 local) => SectionSpace.ToLocal(ToNumerics(bus.TransformPoint(ToUnity(local))), position, rotation);
            float InSectionZ(float z) => PointInSection(new System.Numerics.Vector3(0f, 0f, z)).Z;

            ColliderBox body = InSection(bus, front, map.Center, map.Max - map.Min);
            return VehicleInterior.Create(body.Center - body.Size / 2f, body.Center + body.Size / 2f,
                map.Paths.Select(path => (IReadOnlyList<System.Numerics.Vector3>)path.Select(PointInSection).ToArray()),
                map.Doors.Where(d => d.Index < VehicleInterior.MaxDoors).Select(d => new InteriorDoor((byte)d.Index, d.Side < 0f, InSectionZ(d.MinZ), InSectionZ(d.MaxZ))));
        }
    }
}
