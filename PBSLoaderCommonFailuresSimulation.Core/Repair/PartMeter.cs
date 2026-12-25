using System;

namespace PBSLoaderCommonFailuresSimulation.Core.Repair
{
    /// <summary>What the instrument shows. It never says whether the part is broken: the mechanic compares with the normal.</summary>
    public readonly record struct PartReading(double Value, double Normal);

    public static class PartMeter
    {
        const double SeizedEngineCompression = 0;

        readonly record struct Scale(double Normal, double HealthyLow, double HealthyHigh, double BrokenLow, double BrokenHigh);

        /// <summary>
        /// Reads a part. The same part in the same condition always gives the same number, on any machine, so measuring
        /// twice does not reveal more than measuring once.
        /// </summary>
        public static PartReading Read(VehiclePart part, ActiveFailure? failure, ulong seed)
        {
            bool broken = failure != null && part.IsBrokenBy(failure);
            Scale scale = ScaleOf(part.Kind);
            if (broken && part.Kind == PartKind.Engine && failure!.Detail == ActiveFailure.EngineFailureFromOverheat)
                return new PartReading(SeizedEngineCompression, scale.Normal);
            double low = broken ? scale.BrokenLow : scale.HealthyLow;
            double high = broken ? scale.BrokenHigh : scale.HealthyHigh;
            var random = new SeededRandom(SeededRandom.Mix(seed, (uint)part.Index, $"{part.Kind}:{broken}"));
            return new PartReading(low + (high - low) * random.NextDouble(), scale.Normal);
        }

        public static double NormalOf(PartKind kind) => ScaleOf(kind).Normal;

        static Scale ScaleOf(PartKind kind) => kind switch
        {
            // Vazão do radiador, L/min.
            PartKind.Radiator => new Scale(120, 108, 126, 18, 38),
            // Pressão do pneu, bar.
            PartKind.Wheel => new Scale(8, 7.5, 8.3, 1.2, 2.6),
            // Compressão dos cilindros, bar.
            PartKind.Engine => new Scale(28, 25.5, 29.5, 7, 13),
            // Queda de pressão com o circuito fechado, bar/min.
            PartKind.AirSystem => new Scale(0.2, 0.05, 0.16, 1.8, 3.4),
            // Curso do cilindro da porta, %.
            PartKind.Door => new Scale(100, 95, 100, 8, 24),
            // Folga do engate, mm.
            PartKind.Gearbox => new Scale(0.8, 0.6, 1, 3.1, 4.6),
            // Pressão do gás, bar.
            PartKind.AirConditioner => new Scale(12, 11, 13, 0.4, 2),
            // Corrente do motor do limpador, A.
            PartKind.Wipers => new Scale(4, 3.6, 4.4, 0, 0.3),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown part"),
        };
    }
}
