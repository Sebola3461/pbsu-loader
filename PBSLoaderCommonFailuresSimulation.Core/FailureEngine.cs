using System;
using System.Collections.Generic;
using System.Linq;

namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>
    /// Failures of one bus during one match. Each kind waits for an exposure threshold drawn from the seed
    /// (exponential, mean 1); usage fills the exposure and the failure happens when it reaches the threshold. Same seed
    /// and same samples give the same failures; with other sample sizes the point can move by up to one sample.
    /// </summary>
    public sealed class FailureEngine
    {
        readonly FailureTuning _tuning;
        readonly VehicleProfile _profile;
        readonly WearLedger _wear;
        readonly SeededRandom _random;
        readonly Dictionary<FailureKind, double> _threshold = new();
        readonly Dictionary<FailureKind, double> _exposure = new();
        readonly List<ActiveFailure> _active = new();

        public FailureEngine(ulong seed, FailureRules rules, FailureTuning tuning, VehicleProfile profile, WearLedger wear, double ambientCelsius)
        {
            _tuning = tuning;
            _profile = profile.Validated();
            _wear = wear;
            _random = new SeededRandom(seed);
            Rules = rules;
            Thermal = new ThermalModel(tuning, Math.Max(ambientCelsius, tuning.ThermostatCelsius));
            Air = new AirSystemModel(tuning);
            foreach (FailureKind kind in FailureKinds.All) _threshold[kind] = _random.NextExponential();
        }

        public FailureRules Rules { get; private set; }

        public ThermalModel Thermal { get; }

        public AirSystemModel Air { get; }

        public IReadOnlyList<ActiveFailure> Active => _active;

        /// <summary>Seconds of simulated time since the engine started.</summary>
        public double ElapsedSeconds { get; private set; }

        public bool IsActive(FailureKind kind) => _active.Any(f => f.Kind == kind);

        /// <summary>Advances the simulation; returns the failures that started in this sample.</summary>
        public IReadOnlyList<ActiveFailure> Step(in UsageSample rawSample)
        {
            UsageSample sample = rawSample.Sanitized();
            double dt = Math.Max(0, sample.DeltaSeconds);
            ElapsedSeconds += dt;
            Thermal.Step(sample, IsActive(FailureKind.Overheat));
            Air.Step(sample, IsActive(FailureKind.AirLeak));
            double km = Math.Max(0, sample.DistanceMeters) / 1000;
            if (!Rules.IsActive)
            {
                _wear.AddKm(km);
                return Array.Empty<ActiveFailure>();
            }

            var raised = new List<ActiveFailure>();
            foreach (FailureKind kind in FailureKinds.All)
            {
                if (IsActive(kind) || !Rules.Allows(kind) || !_profile.Supports(kind)) continue;
                double rate = _tuning.BaseRate(kind) * Rules.RateMultiplier * _wear.HazardMultiplier(kind, _tuning);
                _exposure[kind] = ExposureOf(kind) + Exposure.Of(kind, sample, _tuning) * rate;
                if (_exposure[kind] >= _threshold[kind]) raised.Add(Raise(kind, DrawDetail(kind)));
            }
            // O motor que ferve além do limite funde mesmo com "quebra de motor" desligada: é consequência do superaquecimento.
            if (!IsActive(FailureKind.EngineFailure) && Thermal.SecondsAtSeize >= _tuning.SeizeSeconds)
                raised.Add(Raise(FailureKind.EngineFailure, ActiveFailure.EngineFailureFromOverheat));
            // O desgaste do intervalo entra depois da taxa: amostras longas ou curtas cobram o mesmo multiplicador.
            _wear.AddKm(km);
            return raised;
        }

        /// <summary>New rules (player option or the server's). Returns the failures they removed.</summary>
        public IReadOnlyList<ActiveFailure> ApplyRules(FailureRules rules)
        {
            Rules = rules;
            var removed = _active.Where(f => !rules.Allows(f.Kind) && !IsConsequence(f)).ToList();
            if (!rules.IsActive) removed = _active.ToList();
            foreach (ActiveFailure failure in removed) _active.Remove(failure);
            return removed;
        }

        /// <summary>Fixes a failure: resets the wear of that system and draws a new threshold. False if it was not active.</summary>
        public bool Repair(FailureKind kind)
        {
            ActiveFailure? failure = _active.FirstOrDefault(f => f.Kind == kind);
            if (failure == null) return false;
            _active.Remove(failure);
            _wear.Reset(kind);
            _exposure[kind] = 0;
            _threshold[kind] = _random.NextExponential();
            if (kind == FailureKind.EngineFailure) Thermal.ResetSeize();
            return true;
        }

        /// <summary>Starts a failure now (test and debug); a detail out of range is drawn instead.</summary>
        public ActiveFailure? Force(FailureKind kind, int? detail = null)
        {
            if (IsActive(kind) || !_profile.Supports(kind)) return null;
            int chosen = detail is int d && IsValidDetail(kind, d) ? d : DrawDetail(kind);
            return Raise(kind, chosen);
        }

        /// <summary>The game state the active failures and the two models ask for.</summary>
        public EffectPlan Effects()
        {
            ActiveFailure? tire = Find(FailureKind.FlatTire);
            ActiveFailure? door = Find(FailureKind.StuckDoor);
            ActiveFailure? gear = Find(FailureKind.GearFault);
            return new EffectPlan(
                ThrottleCap: Thermal.ThrottleCap(),
                SmokeLevel: Thermal.SmokeLevel(),
                EngineDisabled: IsActive(FailureKind.EngineFailure),
                FlatWheel: tire?.Detail,
                LockedDoor: door?.Detail,
                DoorsBlockedByAir: Air.DoorsBlocked,
                SpringBrake: Air.SpringBrakeApplied,
                GearStuck: gear != null && gear.Detail == ActiveFailure.GearStuckInCurrent,
                BlockedGear: gear != null && gear.Detail != ActiveFailure.GearStuckInCurrent ? gear.Detail : null,
                AirConditioningBroken: IsActive(FailureKind.AirConditioning),
                WipersBroken: IsActive(FailureKind.Wipers));
        }

        double ExposureOf(FailureKind kind) => _exposure.TryGetValue(kind, out double e) ? e : 0;

        ActiveFailure? Find(FailureKind kind) => _active.FirstOrDefault(f => f.Kind == kind);

        static bool IsConsequence(ActiveFailure failure) =>
            failure.Kind == FailureKind.EngineFailure && failure.Detail == ActiveFailure.EngineFailureFromOverheat;

        ActiveFailure Raise(FailureKind kind, int detail)
        {
            var failure = new ActiveFailure(kind, detail, ElapsedSeconds);
            _active.Add(failure);
            _exposure[kind] = 0;
            return failure;
        }

        int DrawDetail(FailureKind kind) => kind switch
        {
            FailureKind.FlatTire => _random.NextInt(_profile.WheelCount),
            FailureKind.StuckDoor => _random.NextInt(_profile.DoorCount),
            FailureKind.GearFault => _profile.ManualGearbox ? 1 + _random.NextInt(_profile.ForwardGears) : ActiveFailure.GearStuckInCurrent,
            _ => 0,
        };

        bool IsValidDetail(FailureKind kind, int detail) => kind switch
        {
            FailureKind.FlatTire => detail >= 0 && detail < _profile.WheelCount,
            FailureKind.StuckDoor => detail >= 0 && detail < _profile.DoorCount,
            FailureKind.GearFault => _profile.ManualGearbox ? detail >= 1 && detail <= _profile.ForwardGears : detail == ActiveFailure.GearStuckInCurrent,
            FailureKind.EngineFailure => detail == 0 || detail == ActiveFailure.EngineFailureFromOverheat,
            _ => detail == 0,
        };
    }
}
