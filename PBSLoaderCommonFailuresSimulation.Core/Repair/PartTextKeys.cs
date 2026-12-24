namespace PBSLoaderCommonFailuresSimulation.Core.Repair
{
    /// <summary>Keys of the translated texts, here so a test can check that every part has all of them.</summary>
    public static class PartTextKeys
    {
        public static string Name(PartKind kind) => "failures.part." + Suffix(kind);

        /// <summary>{0} is the value read, {1} the normal one.</summary>
        public static string Measure(PartKind kind) => "failures.measure." + Suffix(kind);

        public static string Step(PartKind kind, RepairStep step) => $"failures.step.{Suffix(kind)}.{step.TextKey}";

        static string Suffix(PartKind kind) => kind switch
        {
            PartKind.Radiator => "radiator",
            PartKind.Wheel => "wheel",
            PartKind.Engine => "engine",
            PartKind.AirSystem => "air",
            PartKind.Door => "door",
            PartKind.Gearbox => "gearbox",
            PartKind.AirConditioner => "air_conditioner",
            _ => "wipers",
        };
    }
}
