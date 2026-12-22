using System;

namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>
    /// Engine coolant temperature. The game has none: this is a first-order lag towards a target that depends on load,
    /// revs, the weather and whether the cooling system is faulty.
    /// </summary>
    public sealed class ThermalModel
    {
        readonly FailureTuning _tuning;

        public ThermalModel(FailureTuning tuning, double startCelsius)
        {
            _tuning = tuning;
            Celsius = startCelsius;
        }

        public double Celsius { get; private set; }

        /// <summary>Seconds spent in a row at or above the seize temperature.</summary>
        public double SecondsAtSeize { get; private set; }

        public void Step(in UsageSample sample, bool coolingFault)
        {
            double dt = Math.Max(0, sample.DeltaSeconds);
            if (dt == 0) return;
            double target;
            double tau;
            if (sample.EngineRunning)
            {
                double stress = Clamp01(sample.EngineLoad) * Clamp01(sample.RpmRatio);
                target = Math.Max(sample.AmbientCelsius, _tuning.ThermostatCelsius) + _tuning.LoadHeatCelsius * stress;
                if (coolingFault) target += _tuning.FaultHeatIdleCelsius + _tuning.FaultHeatLoadCelsius * stress;
                tau = target > Celsius ? _tuning.HeatingSeconds : _tuning.CoolingSeconds;
            }
            else
            {
                target = sample.AmbientCelsius;
                tau = _tuning.CoolingSeconds * 2.5;
            }
            Celsius += (target - Celsius) * (1 - Math.Exp(-dt / tau));
            // Só conta tempo de fusão com o motor girando: parado, ele esfria e não pode fundir de novo.
            SecondsAtSeize = sample.EngineRunning && Celsius >= _tuning.SeizeCelsius ? SecondsAtSeize + dt : 0;
        }

        /// <summary>Called when the engine is repaired: the seize countdown starts over.</summary>
        public void ResetSeize() => SecondsAtSeize = 0;

        /// <summary>Throttle limit for the current temperature, 1 below the warning.</summary>
        public double ThrottleCap()
        {
            if (Celsius <= _tuning.WarningCelsius) return 1;
            double span = Math.Max(1e-6, _tuning.SeizeCelsius - _tuning.WarningCelsius);
            double t = Clamp01((Celsius - _tuning.WarningCelsius) / span);
            return 1 - t * (1 - _tuning.MinimumThrottleCap);
        }

        /// <summary>Steam/smoke strength, 0 below critical and 1 at the seize temperature.</summary>
        public double SmokeLevel()
        {
            double span = Math.Max(1e-6, _tuning.SeizeCelsius - _tuning.CriticalCelsius);
            return Clamp01((Celsius - _tuning.CriticalCelsius) / span);
        }

        static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    }
}
