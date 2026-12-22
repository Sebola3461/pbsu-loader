using System;
using System.Collections.Generic;

namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>
    /// Every number that sets how the failures feel. Kept out of the logic so it can be tuned in the game without a
    /// rebuild. Rates are expected failures per hour of typical city driving at <see cref="FailureFrequency.Normal"/>:
    /// the exposure of each kind is normalized so one typical hour counts about 1.
    /// </summary>
    public sealed record FailureTuning
    {
        public static FailureTuning Default { get; } = new();

        /// <summary>Base rate per typical hour; the sum is about one failure every hour and a half.</summary>
        public IReadOnlyDictionary<FailureKind, double> BaseRatePerHour { get; init; } = new Dictionary<FailureKind, double>
        {
            [FailureKind.Overheat] = 0.10,
            [FailureKind.FlatTire] = 0.10,
            [FailureKind.EngineFailure] = 0.03,
            [FailureKind.AirLeak] = 0.08,
            [FailureKind.StuckDoor] = 0.10,
            [FailureKind.GearFault] = 0.06,
            [FailureKind.AirConditioning] = 0.08,
            [FailureKind.Wipers] = 0.06,
        };

        /// <summary>Km since the last service that doubles the hazard of a kind.</summary>
        public double WearDoublingKm { get; init; } = 2000;

        /// <summary>Ceiling of the wear multiplier.</summary>
        public double MaxWearMultiplier { get; init; } = 3;

        /// <summary>Typical city speed that turns km into "typical hours" for the tire.</summary>
        public double TypicalSpeedKmh { get; init; } = 25;
        public double TypicalDoorCyclesPerHour { get; init; } = 60;
        public double TypicalShiftsPerHour { get; init; } = 150;

        public double ThermostatCelsius { get; init; } = 85;
        /// <summary>Extra degrees at full load and full revs, healthy cooling.</summary>
        public double LoadHeatCelsius { get; init; } = 12;
        /// <summary>Extra degrees with the cooling fault, at idle and at full load.</summary>
        public double FaultHeatIdleCelsius { get; init; } = 28;
        public double FaultHeatLoadCelsius { get; init; } = 22;
        public double HeatingSeconds { get; init; } = 70;
        public double CoolingSeconds { get; init; } = 240;
        public double WarningCelsius { get; init; } = 105;
        public double CriticalCelsius { get; init; } = 115;
        /// <summary>Throttle left at <see cref="SeizeCelsius"/>; it falls linearly from 1 at <see cref="WarningCelsius"/>.</summary>
        public double MinimumThrottleCap { get; init; } = 0.3;
        public double SeizeCelsius { get; init; } = 120;
        /// <summary>Seconds at or above <see cref="SeizeCelsius"/> before the engine fails.</summary>
        public double SeizeSeconds { get; init; } = 45;

        /// <summary>
        /// Free air lost by the leak. Above the compressor at idle (about 6 L/s), below it at high revs: the pressure
        /// falls while stopped and partly comes back when the driver revs.
        /// </summary>
        public double AirLeakLitersPerSecond { get; init; } = 9;

        public double BaseRate(FailureKind kind) => BaseRatePerHour.TryGetValue(kind, out double rate) ? Math.Max(0, rate) : 0;
    }
}
