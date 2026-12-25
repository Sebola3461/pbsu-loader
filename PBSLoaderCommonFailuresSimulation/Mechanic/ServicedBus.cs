using System;
using System.Collections.Generic;
using System.Linq;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonUtils.Partida;
using UnityEngine;
using Box = PBSLoaderCommonFailuresSimulation.Core.Repair.PartBox;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>
    /// Where the work happens on a bus: what follows from the box of each part and from the body. Whoever owns the bus tells
    /// the rest. Everything is in coordinates of <see cref="Root"/>.
    /// </summary>
    internal abstract class ServicedBus : IServicedBus
    {
        const float JackBehindWheelMetres = 0.8f, JackInsideFraction = 0.85f, JackIntoChassisMetres = 0.06f;
        const float DoorCylinderBelowTopMetres = 0.3f;
        const float DialAboveMetres = 0.3f, DialOutMetres = 0.06f, DialTowardsMechanicMetres = 0.28f, DialBelowCeilingMetres = 0.25f, CeilingPullMetres = 0.3f, BoltsWithinMetres = 0.25f, WiperBaseMetres = 0.05f;

        protected ServicedBus(Transform root, IReadOnlyList<PartSpot> spots) => (Root, Spots) = (root, spots);

        public Transform Root { get; }

        public IReadOnlyList<PartSpot> Spots { get; }

        public virtual bool Exists => Root != null && !Root.WasCollected;

        public abstract bool Secured { get; }

        protected abstract Bounds Body { get; }

        protected abstract float GroundHeight();

        protected abstract PartPieces? WheelPieces(int index);

        protected abstract PartPieces? WiperPieces();

        public abstract void Raise(VehiclePart wheel, float amount);

        public abstract PartReading Read(VehiclePart part);

        public abstract void Replace(VehiclePart part, Action<RepairVerdict> answered);

        public abstract string NameOf(VehiclePart part);

        /// <summary>Metres on the ground from <paramref name="world"/> to the body, 0 inside or under it.</summary>
        public float DistanceTo(Vector3 world)
        {
            Vector3 local = Root.InverseTransformPoint(world);
            local.y = Body.center.y;
            return Mathf.Sqrt(Body.SqrDistance(local));
        }

        public PartPieces? PiecesOf(VehiclePart part) => part.Kind switch
        {
            PartKind.Wheel => WheelPieces(part.Index) is { } wheel ? wheel with { Jack = JackAt(wheel.Pivot) } : null,
            PartKind.Wipers => WiperPieces(),
            _ => UnitPieces(part),
        };

        JackPlace JackAt(Vector3 hub)
        {
            float ground = GroundHeight();
            return new JackPlace(new Vector3(hub.x * JackInsideFraction, ground, hub.z - JackBehindWheelMetres), Body.min.y - ground + JackIntoChassisMetres, Mathf.Sign(hub.x));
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

        System.Numerics.Vector3 OutwardOf(Box box) => PartLayout.OutwardOf(box, Body.center.ToNumerics());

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
            if (path.Outward.Y > 0f) return Quaternion.LookRotation(center.z > Body.center.z ? Vector3.right : Vector3.left, Vector3.up);
            return Quaternion.LookRotation(path.Outward.ToUnity(), path.Outward.Y < 0f ? Vector3.forward : Vector3.up);
        }

        float DropFrom(Vector3 center, PartModel model) => Mathf.Max(0f, center.y - GroundHeight() - model.Height / 2f);

        protected static PartPieces? SidePieces(IEnumerable<MeshRenderer> renderers, Vector3 pivot, float radius = 0f)
        {
            List<MeshRenderer> drawn = Drawn(renderers);
            return drawn.Count > 0 ? new PartPieces(drawn, drawn, pivot, Mathf.Sign(pivot.x), radius) : null;
        }

        protected static List<MeshRenderer> Drawn(IEnumerable<MeshRenderer> renderers) => renderers.Where(r => r.enabled && r.gameObject.activeInHierarchy).ToList();
    }
}
