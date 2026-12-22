namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>
    /// What the game should look like right now. The mod compares it with the previous plan and applies or undoes only
    /// what changed; every effect must be undoable, because the game does not restore gearbox or engine state by itself.
    /// </summary>
    public sealed record EffectPlan(
        double ThrottleCap,
        double SmokeLevel,
        bool EngineDisabled,
        int? FlatWheel,
        int? LockedDoor,
        bool DoorsBlockedByAir,
        bool SpringBrake,
        bool GearStuck,
        int? BlockedGear,
        bool AirConditioningBroken,
        bool WipersBroken)
    {
        public static EffectPlan None { get; } = new(1, 0, false, null, null, false, false, false, null, false, false);
    }
}
