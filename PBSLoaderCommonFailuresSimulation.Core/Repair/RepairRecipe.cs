using System.Collections.Generic;

namespace PBSLoaderCommonFailuresSimulation.Core.Repair
{
    /// <summary>One "hold the key" step. <paramref name="TextKey"/> is the suffix of the translated text.</summary>
    public sealed record RepairStep(string TextKey, double Seconds);

    public static class RepairRecipe
    {
        static readonly IReadOnlyDictionary<PartKind, IReadOnlyList<RepairStep>> Steps = new Dictionary<PartKind, IReadOnlyList<RepairStep>>
        {
            [PartKind.Radiator] = new RepairStep[] { new("drain", 4), new("replace", 6), new("fill", 4) },
            [PartKind.Wheel] = new RepairStep[] { new("loosen", 5), new("replace", 6), new("tighten", 4) },
            [PartKind.Engine] = new RepairStep[] { new("open", 4), new("replace", 10), new("close", 4) },
            [PartKind.AirSystem] = new RepairStep[] { new("bleed", 3), new("replace", 6) },
            [PartKind.Door] = new RepairStep[] { new("open", 3), new("replace", 6) },
            [PartKind.Gearbox] = new RepairStep[] { new("open", 4), new("replace", 8), new("close", 4) },
            [PartKind.AirConditioner] = new RepairStep[] { new("replace", 6), new("fill", 4) },
            [PartKind.Wipers] = new RepairStep[] { new("open", 3), new("replace", 5) },
        };

        public static IReadOnlyList<RepairStep> Of(PartKind kind) => Steps[kind];

        /// <summary>Replacing it needs the bus stopped, with the engine off and the parking brake on. Measuring never does.</summary>
        public static bool NeedsSecuredBus(PartKind kind) =>
            kind is PartKind.Radiator or PartKind.Wheel or PartKind.Engine or PartKind.Gearbox or PartKind.AirSystem;
    }
}
