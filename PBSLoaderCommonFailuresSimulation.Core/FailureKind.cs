using System;
using System.Collections.Generic;

namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>Kinds of vehicle failure. The numeric value is stable: it goes into saved files and, later, the network.</summary>
    public enum FailureKind : byte
    {
        /// <summary>Cooling system fault: the engine temperature climbs until power is cut.</summary>
        Overheat = 0,
        FlatTire = 1,
        /// <summary>Engine dies and does not start again until repaired.</summary>
        EngineFailure = 2,
        /// <summary>Air system leak: pressure drops, doors stop and the spring brake locks.</summary>
        AirLeak = 3,
        StuckDoor = 4,
        /// <summary>Automatic gearbox stuck in the current gear, or a manual gear that does not engage.</summary>
        GearFault = 5,
        AirConditioning = 6,
        Wipers = 7,
    }

    /// <summary>Set of failure kinds, one bit per <see cref="FailureKind"/>.</summary>
    [Flags]
    public enum FailureKindMask : ushort
    {
        None = 0,
        Overheat = 1 << FailureKind.Overheat,
        FlatTire = 1 << FailureKind.FlatTire,
        EngineFailure = 1 << FailureKind.EngineFailure,
        AirLeak = 1 << FailureKind.AirLeak,
        StuckDoor = 1 << FailureKind.StuckDoor,
        GearFault = 1 << FailureKind.GearFault,
        AirConditioning = 1 << FailureKind.AirConditioning,
        Wipers = 1 << FailureKind.Wipers,
        All = Overheat | FlatTire | EngineFailure | AirLeak | StuckDoor | GearFault | AirConditioning | Wipers,
    }

    public static class FailureKinds
    {
        /// <summary>Every kind, in numeric order.</summary>
        public static IReadOnlyList<FailureKind> All { get; } = (FailureKind[])Enum.GetValues(typeof(FailureKind));

        public static FailureKindMask ToMask(this FailureKind kind) => (FailureKindMask)(1 << (int)kind);

        public static bool Contains(this FailureKindMask mask, FailureKind kind) => (mask & kind.ToMask()) != 0;
    }
}
