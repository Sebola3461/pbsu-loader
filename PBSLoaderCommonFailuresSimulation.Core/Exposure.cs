using System;

namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>
    /// How much of a "typical hour" of wear each kind took in one sample. Each kind ages with its own use: the tire with
    /// km and impacts, the door with its cycles, the gearbox with shifts, the AC and the wipers only while on.
    /// </summary>
    public static class Exposure
    {
        public static double Of(FailureKind kind, in UsageSample s, FailureTuning tuning)
        {
            double hours = Math.Max(0, s.DeltaSeconds) / 3600.0;
            double revs = Clamp01(s.RpmRatio);
            double load = Clamp01(s.EngineLoad);
            switch (kind)
            {
                case FailureKind.Overheat:
                    if (!s.EngineRunning) return 0;
                    double heat = Math.Max(0, s.AmbientCelsius - 25) / 20;
                    return hours * (0.4 + 1.2 * load * revs + heat);
                case FailureKind.FlatTire:
                    return Math.Max(0, s.DistanceMeters) / 1000 / Math.Max(1, tuning.TypicalSpeedKmh) + 0.05 * Math.Max(0, s.SuspensionImpacts);
                case FailureKind.EngineFailure:
                    return s.EngineRunning ? hours * (0.6 + 0.8 * revs * revs) : 0;
                case FailureKind.AirLeak:
                    return (s.EngineRunning ? hours * 0.5 : 0)
                        + 0.3 * Math.Max(0, s.DoorCycles) / Math.Max(1, tuning.TypicalDoorCyclesPerHour)
                        + 0.01 * Math.Max(0, s.HardBrakes);
                case FailureKind.StuckDoor:
                    return Math.Max(0, s.DoorCycles) / Math.Max(1, tuning.TypicalDoorCyclesPerHour);
                case FailureKind.GearFault:
                    return Math.Max(0, s.GearShifts) / Math.Max(1, tuning.TypicalShiftsPerHour) + 0.03 * Math.Max(0, s.HarshShifts);
                case FailureKind.AirConditioning:
                    return s.AirConditioningLevel > 0 ? hours * (0.6 + 0.4 * Math.Min(3, s.AirConditioningLevel) / 3.0) : 0;
                case FailureKind.Wipers:
                    return s.WiperLevel > 0 ? hours * (s.WiperLevel >= 2 ? 1.6 : 1.0) : 0;
                default:
                    return 0;
            }
        }

        static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    }
}
