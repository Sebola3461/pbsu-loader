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
        const float JackBehindWheelMetres = 0.8f, JackInsideFraction = 0.85f, JackIntoChassisMetres = 0.06f;
        const float DoorCylinderBelowTopMetres = 0.3f;
        const float DialAboveMetres = 0.3f, DialOutMetres = 0.06f, DialTowardsMechanicMetres = 0.28f, DialBelowCeilingMetres = 0.25f, CeilingPullMetres = 0.3f, BoltsWithinMetres = 0.25f, WiperBaseMetres = 0.05f;

        readonly FailureSession _session;

        LocalBus(FailureSession session, Transform root, IReadOnlyList<PartSpot> spots) => (_session, Root, Spots) = (session, root, spots);

        public Transform Root { get; }

        public IReadOnlyList<PartSpot> Spots { get; }

        public bool Secured => !Veiculo.Motor.Ligado && Veiculo.Pedais.FreioDeMaoPuxado && Mathf.Abs(Veiculo.VelocidadeKmh) < StoppedKmh;

        public static LocalBus? Of(FailureSession session) =>
            session.Profile is { } profile && Veiculo.Raiz is { } root ? new LocalBus(session, root, PartLayout.Place(VehiclePart.Of(profile), Geometry(root))) : null;

        public PartPieces? PiecesOf(VehiclePart part) => part.Kind switch
        {
            PartKind.Wheel => WheelPieces(part.Index),
            PartKind.Wipers => WiperPieces(),
            _ => UnitPieces(part),
        };

        PartPieces? WheelPieces(int index)
        {
            var wheels = Veiculo.Rodas.Todas;
            if (index >= wheels.Count || wheels[index].Jogo is not { wheelTransform: { } visual } collider) return null;
            Vector3 hub = Root.InverseTransformPoint(visual.position);
            float ground = GroundHeight();
            var jack = new JackPlace(new Vector3(hub.x * JackInsideFraction, ground, hub.z - JackBehindWheelMetres),
                AndarAPe.BodyBounds.min.y - ground + JackIntoChassisMetres, Mathf.Sign(hub.x));
            PartPieces? pieces = SidePieces(visual.GetComponentsInChildren<MeshRenderer>(), hub, collider.radius);
            return pieces == null ? null : pieces with { Jack = jack };
        }

        PartPieces? UnitPieces(VehiclePart part)
        {
            if (PartModels.Of(part.Kind) is not PartModel model) return null;
            Box box = Spots.First(s => s.Part == part).Box;
            Vector3 center = WorkCenter(part, box);
            var outward = OutwardOf(box);
            var sideways = outward.Z != 0f ? System.Numerics.Vector3.UnitX : System.Numerics.Vector3.UnitZ;
            var path = new UnitPath(outward, sideways, outward.Y != 0f ? null : DropFrom(center, model));
            // Do teto, a peça baixada até o fim passaria por baixo do olhar do mecânico.
            if (outward.Y < 0f) path = path with { Pull = CeilingPullMetres };
            return new PartPieces(System.Array.Empty<MeshRenderer>(), System.Array.Empty<MeshRenderer>(), center, 1f, Unit: new PartUnit(model, path, FacingOf(path, center)));
        }

        static Vector3 WorkCenter(VehiclePart part, Box box) =>
            box.Center.ToUnity() + (part.Kind == PartKind.Door ? Vector3.up * (box.Size.Y / 2f - DoorCylinderBelowTopMetres) : Vector3.zero);

        static System.Numerics.Vector3 OutwardOf(Box box) => PartLayout.OutwardOf(box, AndarAPe.BodyBounds.center.ToNumerics());

        public ToolPlace ToolPlaceOf(VehiclePart part)
        {
            Box box = Spots.First(s => s.Part == part).Box;
            Vector3 outward = OutwardOf(box).ToUnity(), size = box.Size.ToUnity(), center = WorkCenter(part, box);
            float halfDepth = Mathf.Abs(Vector3.Dot(size, outward)) / 2f, ground = center.y - GroundHeight();
            float width = Mathf.Abs(outward.x) > 0.5f ? size.z : size.x, height = Mathf.Abs(outward.y) > 0.5f ? size.z : size.y;
            var face = new ToolFace(width / 2f, height / 2f, DialAboveMetres, outward.y != 0f ? DialTowardsMechanicMetres : DialOutMetres, ground);
            return part.Kind switch
            {
                // As porcas ficam no fundo do aro, e o mostrador na frente do pneu.
                PartKind.Wheel => new ToolPlace(center, outward, face with { DialOut = halfDepth + DialOutMetres }),
                PartKind.Door => new ToolPlace(center + outward * halfDepth, outward, face with { HalfWidth = BoltsWithinMetres, HalfHeight = BoltsWithinMetres / 2f, DialHeight = -DialAboveMetres }),
                PartKind.Wipers when WiperPieces() is PartPieces wipers => new ToolPlace(wipers.Pivot, outward, face with { HalfHeight = WiperBaseMetres, DialHeight = wipers.Side * DialAboveMetres }),
                PartKind.AirConditioner => new ToolPlace(center + outward * halfDepth, outward, face with { DialHeight = -DialBelowCeilingMetres, DialOut = DialOutMetres }),
                _ => new ToolPlace(center + outward * halfDepth, outward, face),
            };
        }

        // Motor e câmbio debaixo do piso ficam ao comprido, com a capa seca do câmbio virada para o motor.
        Quaternion FacingOf(UnitPath path, Vector3 center)
        {
            if (path.Outward.Y > 0f) return Quaternion.LookRotation(center.z > AndarAPe.BodyBounds.center.z ? Vector3.right : Vector3.left, Vector3.up);
            return Quaternion.LookRotation(path.Outward.ToUnity(), path.Outward.Y < 0f ? Vector3.forward : Vector3.up);
        }

        float DropFrom(Vector3 center, PartModel model) => Mathf.Max(0f, center.y - GroundHeight() - model.Height / 2f);

        float GroundHeight() => Veiculo.Rodas.Todas.Where(w => w.Jogo != null && w.Jogo.wheelTransform != null)
            .Select(w => Root.InverseTransformPoint(w.Jogo.wheelTransform.position).y - w.Jogo.radius).DefaultIfEmpty(0f).Min();

        PartPieces? WiperPieces()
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

        static PartPieces? SidePieces(IEnumerable<MeshRenderer> renderers, Vector3 pivot, float radius = 0f)
        {
            List<MeshRenderer> drawn = Drawn(renderers);
            return drawn.Count > 0 ? new PartPieces(drawn, drawn, pivot, Mathf.Sign(pivot.x), radius) : null;
        }

        static List<MeshRenderer> Drawn(IEnumerable<MeshRenderer> renderers) => renderers.Where(r => r.enabled && r.gameObject.activeInHierarchy).ToList();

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

        public void Raise(VehiclePart wheel, float amount) => _session.RaiseWheel(wheel.Index, amount);

        public PartReading Read(VehiclePart part) => _session.Read(part);

        public void Replace(VehiclePart part) => _session.Replace(part, FailureSession.LocalAuthor);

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
