using System;

namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>What the bus has, read once when it loads. Failures that need a part the bus lacks are never drawn.</summary>
    public sealed record VehicleProfile(string VehicleId, int WheelCount, int DoorCount, bool HasAirConditioning, bool ManualGearbox, int ForwardGears)
    {
        public VehicleProfile Validated()
        {
            if (string.IsNullOrWhiteSpace(VehicleId)) throw new ArgumentException("vehicle id is empty", nameof(VehicleId));
            if (WheelCount < 0 || DoorCount < 0 || ForwardGears < 0) throw new ArgumentOutOfRangeException(nameof(WheelCount), "counts cannot be negative");
            return this;
        }

        /// <summary>The bus has the part this failure breaks.</summary>
        public bool Supports(FailureKind kind) => kind switch
        {
            FailureKind.FlatTire => WheelCount > 0,
            FailureKind.StuckDoor => DoorCount > 0,
            FailureKind.AirConditioning => HasAirConditioning,
            FailureKind.GearFault => !ManualGearbox || ForwardGears > 0,
            _ => true,
        };
    }
}
