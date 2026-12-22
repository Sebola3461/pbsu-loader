using System;

namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>
    /// What the bus has, read once when it loads. Failures that need a part the bus lacks are never drawn.
    /// <paramref name="HasAirSystem"/> is false when the compressed air is not simulated: then there is no air to leak.
    /// </summary>
    public sealed record VehicleProfile(string VehicleId, int WheelCount, int DoorCount, bool HasAirConditioning, bool ManualGearbox, int ForwardGears, bool HasAirSystem = true)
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
            FailureKind.AirLeak => HasAirSystem,
            FailureKind.GearFault => !ManualGearbox || ForwardGears > 0,
            _ => true,
        };
    }
}
