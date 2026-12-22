using System;

namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>
    /// What the bus did since the last sample. Counts (doors, shifts, impacts, hard brakes) are events in the interval,
    /// not totals; the mod resets them after each sample.
    /// </summary>
    public readonly record struct UsageSample(
        double DeltaSeconds,
        double DistanceMeters,
        bool EngineRunning,
        double RpmRatio,
        double EngineLoad,
        double AmbientCelsius,
        int DoorCycles,
        int GearShifts,
        int HarshShifts,
        int SuspensionImpacts,
        int HardBrakes,
        int AirConditioningLevel,
        int WiperLevel)
    {
        /// <summary>
        /// Same sample with nothing that can poison the models: NaN and infinities become 0 (25 °C for the weather),
        /// negative counts become 0. One bad frame from the game must not freeze a failure for the whole match.
        /// </summary>
        public UsageSample Sanitized() => new(
            Finite(DeltaSeconds), Finite(DistanceMeters), EngineRunning, Finite(RpmRatio), Finite(EngineLoad),
            double.IsFinite(AmbientCelsius) ? AmbientCelsius : 25,
            Math.Max(0, DoorCycles), Math.Max(0, GearShifts), Math.Max(0, HarshShifts), Math.Max(0, SuspensionImpacts),
            Math.Max(0, HardBrakes), Math.Max(0, AirConditioningLevel), Math.Max(0, WiperLevel));

        static double Finite(double v) => double.IsFinite(v) ? v : 0;

        /// <summary>Sample with only time passing and the engine idle, for tests and simple callers.</summary>
        public static UsageSample Idle(double seconds, double ambientCelsius = 25) =>
            new(seconds, 0, true, 0.25, 0.05, ambientCelsius, 0, 0, 0, 0, 0, 0, 0);
    }
}
