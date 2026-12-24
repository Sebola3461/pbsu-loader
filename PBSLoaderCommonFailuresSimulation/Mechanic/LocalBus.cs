using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;
using Box = PBSLoaderCommonFailuresSimulation.Core.Repair.PartBox;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    internal sealed class LocalBus : IServicedBus
    {
        const float StoppedKmh = 1f;

        readonly FailureSession _session;

        LocalBus(FailureSession session, Transform root, IReadOnlyList<PartSpot> spots) => (_session, Root, Spots) = (session, root, spots);

        public Transform Root { get; }

        public IReadOnlyList<PartSpot> Spots { get; }

        public bool Secured => !Veiculo.Motor.Ligado && Veiculo.Pedais.FreioDeMaoPuxado && Mathf.Abs(Veiculo.VelocidadeKmh) < StoppedKmh;

        public static LocalBus? Of(FailureSession session) =>
            session.Profile is { } profile && Veiculo.Raiz is { } root ? new LocalBus(session, root, PartLayout.Place(VehiclePart.Of(profile), Geometry(root))) : null;

        public PartReading Read(VehiclePart part) => _session.Read(part);

        public void Replace(VehiclePart part) => _session.Replace(part, FailureSession.LocalAuthor);

        static VehicleGeometry Geometry(Transform root)
        {
            Bounds body = AndarAPe.BodyBounds;
            var wheels = Veiculo.Rodas.Todas.Select(w => new WheelPlace(w.PosicaoLocal.ToNumerics(), w.Jogo != null ? w.Jogo.radius : 0f)).ToList();
            var doors = Veiculo.Portas.Todas.Select(d => AndarAPe.DoorBounds(d) is Bounds b ? new Box(b.center.ToNumerics(), b.size.ToNumerics()) : (Box?)null).ToList();
            return new VehicleGeometry(body.min.ToNumerics(), body.max.ToNumerics(), wheels, doors, EngineInFront(root, body));
        }

        // O jogo não tem um campo com o lugar do motor, mas o autor do ônibus põe o som onde o motor está. O escapamento só
        // serve na falta do som: com motor dianteiro, ele costuma sair na traseira do mesmo jeito.
        static bool EngineInFront(Transform root, Bounds body)
        {
            var controls = Avancado.Controles;
            var sounds = root.GetComponentsInChildren<MepSomMotor>(true);
            Transform? hint = sounds.Length > 0 ? sounds[0].transform : controls != null && controls.fumacaEscapamento != null ? controls.fumacaEscapamento.transform : null;
            return hint != null && root.InverseTransformPoint(hint.position).z > body.center.z;
        }
    }

    internal static class VectorConversions
    {
        public static System.Numerics.Vector3 ToNumerics(this Vector3 v) => new(v.x, v.y, v.z);

        public static Vector3 ToUnity(this System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
    }
}
