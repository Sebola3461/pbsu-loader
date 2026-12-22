using System;

namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>
    /// Air reservoir pressure. The game has none: the compressor fills while the engine runs, doors and hard brakes spend
    /// air, and the leak fault drains it faster than the compressor at idle can keep up.
    /// </summary>
    public sealed class AirSystemModel
    {
        readonly FailureTuning _tuning;

        public AirSystemModel(FailureTuning tuning)
        {
            _tuning = tuning;
            Bar = tuning.FullPressureBar;
        }

        public double Bar { get; private set; }

        public bool DoorsBlocked => Bar < _tuning.DoorsBlockedBelowBar;

        public bool SpringBrakeApplied => Bar < _tuning.SpringBrakeBelowBar;

        public void Step(in UsageSample sample, bool leaking)
        {
            double dt = Math.Max(0, sample.DeltaSeconds);
            double bar = Bar;
            if (sample.EngineRunning)
            {
                double revs = sample.RpmRatio < 0 ? 0 : sample.RpmRatio > 1 ? 1 : sample.RpmRatio;
                bar += (_tuning.CompressorIdleBarPerSecond + _tuning.CompressorRevsBarPerSecond * revs) * dt;
            }
            if (leaking) bar -= _tuning.LeakBarPerSecond * dt;
            bar -= Math.Max(0, sample.DoorCycles) * _tuning.DoorCycleBar;
            bar -= Math.Max(0, sample.HardBrakes) * _tuning.HardBrakeBar;
            Bar = Math.Clamp(bar, 0, _tuning.FullPressureBar);
        }
    }
}
