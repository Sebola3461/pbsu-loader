using System;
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
    internal sealed class LocalBus : ServicedBus
    {
        const float StoppedKmh = 1f;

        readonly FailureSession _session;

        LocalBus(FailureSession session, Transform root, IReadOnlyList<PartSpot> spots) : base(root, spots) => _session = session;

        public override bool Exists => base.Exists && _session.Engine != null;

        protected override Bounds Body => AndarAPe.BodyBounds;

        public override bool Secured => !Veiculo.Motor.Ligado && Veiculo.Pedais.FreioDeMaoPuxado && Mathf.Abs(Veiculo.VelocidadeKmh) < StoppedKmh;

        public static LocalBus? Of(FailureSession session) =>
            session.Profile is { } profile && Veiculo.Raiz is { } root ? new LocalBus(session, root, PartLayout.Place(VehiclePart.Of(profile), Geometry(root))) : null;

        protected override PartPieces? WheelPieces(int index)
        {
            var wheels = Veiculo.Rodas.Todas;
            if (index >= wheels.Count || wheels[index].Jogo is not { wheelTransform: { } visual } collider) return null;
            return SidePieces(visual.GetComponentsInChildren<MeshRenderer>(), Root.InverseTransformPoint(visual.position), collider.radius);
        }

        protected override float GroundHeight() => Veiculo.Rodas.Todas.Where(w => w.Jogo != null && w.Jogo.wheelTransform != null)
            .Select(w => Root.InverseTransformPoint(w.Jogo.wheelTransform.position).y - w.Jogo.radius).DefaultIfEmpty(0f).Min();

        protected override PartPieces? WiperPieces()
        {
            var controls = Avancado.Controles;
            if (controls == null) return null;
            // Cada posição do limpador é uma malha, e só a da posição atual está ligada.
            var frames = new List<MeshRenderer>();
            foreach (var group in new[] { controls.limpadoresAWIP, controls.limpadoresAWIP2 })
                if (group != null) frames.AddRange(group.Where(f => f != null));
            List<MeshRenderer> drawn = Drawn(frames);
            if (drawn.Count == 0) return null;
            bool fromTop = PartMotion.HangsFromTop(frames.Select(f => (f.bounds.min.y, f.bounds.max.y)).ToList());
            Bounds shown = BoundsOf(drawn);
            var held = new Vector3(shown.center.x, fromTop ? shown.max.y : shown.min.y, shown.center.z);
            return new PartPieces(drawn, frames, Root.InverseTransformPoint(held), fromTop ? -1f : 1f);
        }

        static Bounds BoundsOf(IEnumerable<MeshRenderer> renderers)
        {
            Bounds? total = null;
            foreach (MeshRenderer renderer in renderers)
            {
                Bounds sum = total ?? renderer.bounds;
                sum.Encapsulate(renderer.bounds);
                total = sum;
            }
            return total ?? default;
        }

        public override void Raise(VehiclePart wheel, float amount) => _session.RaiseWheel(wheel.Index, amount);

        public override PartReading Read(VehiclePart part) => _session.Read(part);

        public override void Replace(VehiclePart part, Action<RepairVerdict> answered)
        {
            _session.Replace(part, FailureSession.LocalAuthor);
            answered(RepairVerdict.Done);
        }

        public override string NameOf(VehiclePart part) => FailureTexts.PartName(part);

        static VehicleGeometry Geometry(Transform root)
        {
            Bounds body = AndarAPe.BodyBounds;
            var wheels = Veiculo.Rodas.Todas.Select(w => new WheelPlace(w.PosicaoLocal.ToNumerics(), w.Jogo != null ? w.Jogo.radius : 0f)).ToList();
            var doors = Veiculo.Portas.Todas.Select(d => AndarAPe.DoorBounds(d) is Bounds b ? new Box(b.center.ToNumerics(), b.size.ToNumerics()) : (Box?)null).ToList();
            return new VehicleGeometry(body.min.ToNumerics(), body.max.ToNumerics(), wheels, doors, EngineInFront(root, body),
                AndarAPe.NearestAisle(new Vector3(0f, body.center.y, body.max.z))?.ToNumerics(), AndarAPe.NearestAisle(new Vector3(0f, body.center.y, body.min.z))?.ToNumerics());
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
