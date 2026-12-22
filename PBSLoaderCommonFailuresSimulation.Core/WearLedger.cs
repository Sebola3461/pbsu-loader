using System;
using System.Collections.Generic;

namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>Km since the last service of each system of one bus. Saved between matches; active failures are not.</summary>
    public sealed class WearLedger
    {
        readonly Dictionary<FailureKind, double> _km = new();

        public double KmSinceService(FailureKind kind) => _km.TryGetValue(kind, out double km) ? km : 0;

        public void AddKm(double km)
        {
            if (!(km > 0) || double.IsInfinity(km)) return;
            foreach (FailureKind kind in FailureKinds.All) _km[kind] = KmSinceService(kind) + km;
        }

        public void Reset(FailureKind kind) => _km[kind] = 0;

        /// <summary>
        /// Hazard multiplier: 1 when fresh, 2 at <see cref="FailureTuning.WearDoublingKm"/>, up to
        /// <see cref="FailureTuning.MaxWearMultiplier"/>: an old bus fails more, never one failure after another.
        /// </summary>
        public double HazardMultiplier(FailureKind kind, FailureTuning tuning) =>
            Math.Min(Math.Max(1, tuning.MaxWearMultiplier), 1 + KmSinceService(kind) / Math.Max(1, tuning.WearDoublingKm));

        /// <summary>Km of each kind, indexed by the kind's number, to save.</summary>
        public double[] ToArray()
        {
            var values = new double[FailureKinds.All.Count];
            foreach (FailureKind kind in FailureKinds.All) values[(int)kind] = Math.Round(KmSinceService(kind), 3);
            return values;
        }

        /// <summary>Ledger from a saved array; the file is user data, so missing, negative or invalid values count as 0.</summary>
        public static WearLedger FromArray(IReadOnlyList<double>? values)
        {
            var ledger = new WearLedger();
            if (values == null) return ledger;
            foreach (FailureKind kind in FailureKinds.All)
            {
                int i = (int)kind;
                if (i < values.Count && values[i] > 0 && !double.IsInfinity(values[i])) ledger._km[kind] = values[i];
            }
            return ledger;
        }
    }
}
