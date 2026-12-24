using System;
using System.Collections.Generic;

namespace PBSLoaderCommonFailuresSimulation.Core.Repair
{
    /// <summary>Parts a mechanic can measure and replace. The numeric value is stable: it goes into saved files and the network.</summary>
    public enum PartKind : byte
    {
        Radiator = 0,
        Wheel = 1,
        Engine = 2,
        AirSystem = 3,
        Door = 4,
        Gearbox = 5,
        AirConditioner = 6,
        Wipers = 7,
    }

    /// <summary>One part of one bus. <paramref name="Index"/> is the wheel or door index, 0 for the parts that exist once.</summary>
    public readonly record struct VehiclePart(PartKind Kind, int Index)
    {
        /// <summary>The failure this part suffers when it breaks.</summary>
        public FailureKind Failure => Kind switch
        {
            PartKind.Radiator => FailureKind.Overheat,
            PartKind.Wheel => FailureKind.FlatTire,
            PartKind.Engine => FailureKind.EngineFailure,
            PartKind.AirSystem => FailureKind.AirLeak,
            PartKind.Door => FailureKind.StuckDoor,
            PartKind.Gearbox => FailureKind.GearFault,
            PartKind.AirConditioner => FailureKind.AirConditioning,
            PartKind.Wipers => FailureKind.Wipers,
            _ => throw new ArgumentOutOfRangeException(nameof(Kind), Kind, "unknown part"),
        };

        /// <summary>Several of this part exist, so the failure has to name which one broke.</summary>
        public bool IsNumbered => Kind is PartKind.Wheel or PartKind.Door;

        public bool IsBrokenBy(ActiveFailure failure) => failure.Kind == Failure && (!IsNumbered || failure.Detail == Index);

        /// <summary>Every part of the bus, healthy or not, in a fixed order.</summary>
        public static IReadOnlyList<VehiclePart> Of(VehicleProfile profile)
        {
            var parts = new List<VehiclePart>();
            foreach (PartKind kind in Enum.GetValues<PartKind>())
            {
                int count = kind switch
                {
                    PartKind.Wheel => profile.WheelCount,
                    PartKind.Door => profile.DoorCount,
                    _ => profile.Supports(new VehiclePart(kind, 0).Failure) ? 1 : 0,
                };
                for (int i = 0; i < count; i++) parts.Add(new VehiclePart(kind, i));
            }
            return parts;
        }
    }
}
