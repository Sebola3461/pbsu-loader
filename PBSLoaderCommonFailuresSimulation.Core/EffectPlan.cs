namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>
    /// What the game should look like right now. The mod compares it with the previous plan and applies or undoes only
    /// what changed; every effect must be undoable, because the game does not restore gearbox or engine state by itself.
    /// The air leak only says how much air escapes: the compressed air simulation that owns the reservoir decides when
    /// the doors stop and the spring brake applies.
    /// </summary>
    public sealed record EffectPlan(
        double ThrottleCap,
        double SmokeLevel,
        bool EngineDisabled,
        int? FlatWheel,
        int? LockedDoor,
        double AirLeakLitersPerSecond,
        bool GearStuck,
        int? BlockedGear,
        bool AirConditioningBroken,
        bool WipersBroken)
    {
        public static EffectPlan None { get; } = new(1, 0, false, null, null, 0, false, null, false, false);
    }
}
