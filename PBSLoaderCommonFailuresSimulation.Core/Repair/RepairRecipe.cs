using System.Collections.Generic;

namespace PBSLoaderCommonFailuresSimulation.Core.Repair
{
    /// <summary>One "hold the key" step. <paramref name="TextKey"/> is the suffix of the translated text.</summary>
    public sealed record RepairStep(string TextKey, double Seconds, RepairSound Sound = RepairSound.Wrench);

    public enum RepairSound { None, Wrench, ImpactWrench, Gas, Water }

    public static class RepairRecipe
    {
        static readonly IReadOnlyDictionary<PartKind, IReadOnlyList<RepairStep>> Steps = new Dictionary<PartKind, IReadOnlyList<RepairStep>>
        {
            [PartKind.Radiator] = new RepairStep[] { new("drain", 4, RepairSound.Water), new("replace", 6), new("fill", 4, RepairSound.Water) },
            [PartKind.Wheel] = new RepairStep[] { new("loosen", 5, RepairSound.ImpactWrench), new("replace", 6, RepairSound.None), new("tighten", 4, RepairSound.ImpactWrench) },
            [PartKind.Engine] = new RepairStep[] { new("open", 4), new("replace", 10), new("close", 4) },
            [PartKind.AirSystem] = new RepairStep[] { new("bleed", 3, RepairSound.Gas), new("replace", 6) },
            [PartKind.Door] = new RepairStep[] { new("open", 3), new("replace", 6, RepairSound.None) },
            [PartKind.Gearbox] = new RepairStep[] { new("open", 4), new("replace", 8), new("close", 4) },
            [PartKind.AirConditioner] = new RepairStep[] { new("replace", 6), new("fill", 4, RepairSound.Gas) },
            [PartKind.Wipers] = new RepairStep[] { new("open", 3), new("replace", 5, RepairSound.None) },
        };

        public static IReadOnlyList<RepairStep> Of(PartKind kind) => Steps[kind];

        /// <summary>Replacing it needs the bus stopped, with the engine off and the parking brake on. Measuring never does.</summary>
        public static bool NeedsSecuredBus(PartKind kind) =>
            kind is PartKind.Radiator or PartKind.Wheel or PartKind.Engine or PartKind.Gearbox or PartKind.AirSystem;
    }
}
