using System.Collections.Generic;

namespace PBSLoaderCommonFailuresSimulation.Core.Repair
{
    /// <summary>
    /// One "hold the key" step. <paramref name="TextKey"/> is the suffix of the translated text. <paramref name="Sound"/> repeats
    /// while the key is held, after <paramref name="Start"/>; <paramref name="End"/> plays when the step is done.
    /// </summary>
    public sealed record RepairStep(string TextKey, double Seconds, RepairSound Sound = RepairSound.Wrench,
        RepairSound Start = RepairSound.None, RepairSound End = RepairSound.None);

    public enum RepairSound { None, Wrench, ImpactWrench, Gas, Water, Piece, Cap }

    public static class RepairRecipe
    {
        static readonly IReadOnlyDictionary<PartKind, IReadOnlyList<RepairStep>> Steps = new Dictionary<PartKind, IReadOnlyList<RepairStep>>
        {
            [PartKind.Radiator] = new RepairStep[] { new("drain", 4, RepairSound.Water, Start: RepairSound.Cap), Swap(6, RepairSound.Wrench), new("fill", 4, RepairSound.Water, End: RepairSound.Cap) },
            [PartKind.Wheel] = new RepairStep[]
            {
                new("loosen", 4, RepairSound.ImpactWrench), new("jack", 5), Swap(6), new("lower", 3, RepairSound.Gas), new("tighten", 4, RepairSound.ImpactWrench),
            },
            [PartKind.Engine] = new RepairStep[] { new("open", 4), Swap(10, RepairSound.Wrench), new("close", 4) },
            [PartKind.AirSystem] = new RepairStep[] { new("bleed", 3, RepairSound.Gas), Swap(6, RepairSound.Wrench) },
            [PartKind.Door] = new RepairStep[] { new("open", 3), Swap(6) },
            [PartKind.Gearbox] = new RepairStep[] { new("open", 4), Swap(8, RepairSound.Wrench), new("close", 4) },
            [PartKind.AirConditioner] = new RepairStep[] { Swap(6, RepairSound.Wrench), new("fill", 4, RepairSound.Gas) },
            [PartKind.Wipers] = new RepairStep[] { new("open", 3), Swap(5) },
        };

        public static IReadOnlyList<RepairStep> Of(PartKind kind) => Steps[kind];

        public const string ReplaceKey = "replace";

        // Uma batida quando a peça velha sai, outra quando a nova encaixa.
        static RepairStep Swap(double seconds, RepairSound tool = RepairSound.None) => new(ReplaceKey, seconds, tool, RepairSound.Piece, RepairSound.Piece);

        public static int ReplaceStepOf(PartKind kind)
        {
            int step = 0;
            while (Steps[kind][step].TextKey != ReplaceKey) step++;
            return step;
        }

        /// <summary>Replacing it needs the bus stopped, with the engine off and the parking brake on. Measuring never does.</summary>
        public static bool NeedsSecuredBus(PartKind kind) =>
            kind is PartKind.Radiator or PartKind.Wheel or PartKind.Engine or PartKind.Gearbox or PartKind.AirSystem;
    }
}
