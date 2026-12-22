namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>How often failures happen. The numeric value is stable (preferences and, later, the network).</summary>
    public enum FailureFrequency : byte
    {
        Off = 0,
        Rare = 1,
        Normal = 2,
        Frequent = 3,
    }

    /// <summary>
    /// What the player, or the dedicated server for the whole session, allows. <see cref="Enabled"/> false or
    /// <see cref="FailureFrequency.Off"/> turns everything off and clears active failures.
    /// </summary>
    public sealed record FailureRules(bool Enabled, FailureFrequency Frequency, FailureKindMask Allowed)
    {
        public static FailureRules Default { get; } = new(true, FailureFrequency.Normal, FailureKindMask.All);

        public static FailureRules Disabled { get; } = new(false, FailureFrequency.Off, FailureKindMask.None);

        public bool IsActive => Enabled && Frequency != FailureFrequency.Off && Allowed != FailureKindMask.None;

        public bool Allows(FailureKind kind) => IsActive && Allowed.Contains(kind);

        /// <summary>Multiplier on every base rate.</summary>
        public double RateMultiplier => Frequency switch
        {
            FailureFrequency.Rare => 0.35,
            FailureFrequency.Normal => 1.0,
            FailureFrequency.Frequent => 3.0,
            _ => 0.0,
        };
    }
}
