using System;
using System.Collections.Generic;
using System.Numerics;

namespace PBSLoaderCommonFailuresSimulation.Core.Repair
{
    /// <summary>A box in bus coordinates: +x right, +y up, +z front, metres.</summary>
    public readonly record struct PartBox(Vector3 Center, Vector3 Size)
    {
        public Vector3 Closest(Vector3 point) => Vector3.Clamp(point, Center - Size / 2, Center + Size / 2);
    }

    public readonly record struct PartSpot(VehiclePart Part, PartBox Box);

    public readonly record struct WheelPlace(Vector3 Center, float Radius);

    /// <summary>
    /// What the layout needs to know about a bus, whoever owns it. A door with no known place is null. The aisle ends are the
    /// points on the saloon floor closest to the front and to the rear, null when nobody can walk inside.
    /// </summary>
    public sealed record VehicleGeometry(Vector3 BodyMin, Vector3 BodyMax, IReadOnlyList<WheelPlace> Wheels,
        IReadOnlyList<PartBox?> Doors, bool EngineInFront, Vector3? AisleFront = null, Vector3? AisleRear = null);

    /// <summary>
    /// Where each part is touched. The game has no engine, gearbox or compressor object, so they go where real buses have them.
    /// Engine in front: radiator on the front wall, then engine and gearbox in line behind it, reached from the saloon.
    /// Engine at the rear: engine on the rear wall, gearbox ahead of it under the saloon floor, radiator on the left side.
    /// With no way into the saloon, all of them go on the outside.
    /// </summary>
    public static class PartLayout
    {
        const float CompartmentHeight = 0.75f;
        const float ArmMetres = 1.2f, EngineBehindRadiatorMetres = 1.1f, GearboxBehindEngineMetres = 0.95f, GearboxAheadOfEngineMetres = 1.3f;
        // O capô ao lado do motorista cobre o motor dianteiro até mais ou menos esta altura acima do piso.
        const float EngineCoverMetres = 0.4f;
        static readonly Vector3 CompartmentSize = new(0.62f, 0.62f, 0.3f), HatchSize = new(0.62f, 0.4f, 0.7f);

        public static IReadOnlyList<PartSpot> Place(IEnumerable<VehiclePart> parts, VehicleGeometry bus)
        {
            var spots = new List<PartSpot>();
            foreach (VehiclePart part in parts)
                if (BoxOf(part, bus) is PartBox box) spots.Add(new PartSpot(part, box));
            return spots;
        }

        static PartBox? BoxOf(VehiclePart part, VehicleGeometry bus) => part.Kind switch
        {
            PartKind.Wheel => part.Index < bus.Wheels.Count ? Wheel(bus.Wheels[part.Index]) : null,
            PartKind.Door => part.Index < bus.Doors.Count ? bus.Doors[part.Index] : null,
            PartKind.Radiator => bus.EngineInFront ? Compartment(bus, 0) : RearLeftSide(bus),
            PartKind.Engine => Engine(bus),
            PartKind.Gearbox => Gearbox(bus),
            PartKind.AirSystem => AirTank(bus),
            PartKind.AirConditioner => new PartBox(new Vector3(MiddleX(bus), bus.BodyMax.Y - 0.5f, MiddleZ(bus)), new Vector3(0.8f, 0.2f, 1)),
            PartKind.Wipers => new PartBox(new Vector3(MiddleX(bus), bus.BodyMin.Y + 1.35f, bus.BodyMax.Z), new Vector3(0.9f, 0.25f, 0.2f)),
            _ => null,
        };

        static PartBox Engine(VehicleGeometry bus)
        {
            if (!bus.EngineInFront) return Compartment(bus, 0);
            return bus.AisleFront is Vector3 aisle ? Hatch(bus, aisle + Vector3.UnitY * EngineCoverMetres, FrontEngineZ(bus, aisle)) : Compartment(bus, -0.75f);
        }

        static PartBox Gearbox(VehicleGeometry bus)
        {
            if (bus.EngineInFront && bus.AisleFront is Vector3 front) return Hatch(bus, front, FrontEngineZ(bus, front) - GearboxBehindEngineMetres);
            if (!bus.EngineInFront && bus.AisleRear is Vector3 rear) return Hatch(bus, rear, Math.Max(bus.BodyMin.Z + GearboxAheadOfEngineMetres, rear.Z - ArmMetres));
            return Compartment(bus, 0.75f);
        }

        static float FrontEngineZ(VehicleGeometry bus, Vector3 aisle) => Math.Min(bus.BodyMax.Z - EngineBehindRadiatorMetres, aisle.Z + ArmMetres);

        static PartBox Hatch(VehicleGeometry bus, Vector3 aisle, float z) => new(new Vector3(MiddleX(bus), aisle.Y, z), HatchSize);

        /// <summary>
        /// The way out of the bus through the wall the part is on, which is the thin side of its box. From the ceiling it is
        /// down and from the floor it is up.
        /// </summary>
        public static Vector3 OutwardOf(PartBox box, Vector3 bodyCenter)
        {
            if (box.Size.Y < box.Size.X && box.Size.Y < box.Size.Z) return new Vector3(0, box.Center.Y < bodyCenter.Y ? 1 : -1, 0);
            return box.Size.X < box.Size.Z ? new Vector3(Math.Sign(box.Center.X - bodyCenter.X), 0, 0) : new Vector3(0, 0, Math.Sign(box.Center.Z - bodyCenter.Z));
        }

        static float MiddleX(VehicleGeometry bus) => (bus.BodyMin.X + bus.BodyMax.X) / 2;

        static PartBox Wheel(WheelPlace wheel)
        {
            float diameter = Math.Max(0.6f, wheel.Radius * 2);
            var center = wheel.Center + new Vector3(Math.Sign(wheel.Center.X) * 0.15f, 0, 0);
            return new PartBox(center, new Vector3(0.4f, diameter, diameter));
        }

        static PartBox Compartment(VehicleGeometry bus, float offsetX)
        {
            float wall = bus.EngineInFront ? bus.BodyMax.Z : bus.BodyMin.Z;
            return new PartBox(new Vector3(MiddleX(bus) + offsetX, bus.BodyMin.Y + CompartmentHeight, wall), CompartmentSize);
        }

        // A grade fica no terço de trás do espaço entre a última roda e a traseira.
        static PartBox RearLeftSide(VehicleGeometry bus)
        {
            float ahead = MiddleZ(bus);
            foreach (WheelPlace wheel in bus.Wheels) ahead = Math.Min(ahead, wheel.Center.Z - wheel.Radius);
            return new PartBox(new Vector3(bus.BodyMin.X, bus.BodyMin.Y + CompartmentHeight, bus.BodyMin.Z + (ahead - bus.BodyMin.Z) / 3),
                new Vector3(CompartmentSize.Z, CompartmentSize.Y, CompartmentSize.X));
        }

        static PartBox AirTank(VehicleGeometry bus)
        {
            float front = bus.BodyMax.Z, rear = bus.BodyMin.Z;
            foreach (WheelPlace wheel in bus.Wheels)
            {
                if (wheel.Center.Z > MiddleZ(bus)) front = Math.Min(front, wheel.Center.Z);
                else rear = Math.Max(rear, wheel.Center.Z);
            }
            return new PartBox(new Vector3(bus.BodyMin.X, bus.BodyMin.Y + 0.35f, (front + rear) / 2), new Vector3(0.3f, 0.4f, 0.9f));
        }

        static float MiddleZ(VehicleGeometry bus) => (bus.BodyMin.Z + bus.BodyMax.Z) / 2;
    }

    public static class PartAim
    {
        public const float ReachMetres = 2.4f;
        const float MaxDegrees = 35;

        /// <summary>The part the mechanic looks at from close by, or null. Everything in bus coordinates.</summary>
        public static PartSpot? Pick(IEnumerable<PartSpot> spots, Vector3 eye, Vector3 forward)
        {
            PartSpot? best = null;
            float bestScore = float.MaxValue;
            foreach (PartSpot spot in spots)
            {
                float distance = Vector3.Distance(eye, spot.Box.Closest(eye));
                if (distance > ReachMetres) continue;
                float degrees = Degrees(forward, spot.Box.Center - eye);
                if (degrees > MaxDegrees) continue;
                float score = distance + degrees / 15;
                if (score >= bestScore) continue;
                bestScore = score;
                best = spot;
            }
            return best;
        }

        static float Degrees(Vector3 a, Vector3 b)
        {
            float lengths = a.Length() * b.Length();
            if (lengths < 1e-6f) return 0;
            return MathF.Acos(Math.Clamp(Vector3.Dot(a, b) / lengths, -1, 1)) * 180 / MathF.PI;
        }
    }
}
