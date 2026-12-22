namespace PBSLoaderCommonFailuresSimulation.Core
{
    /// <summary>
    /// A failure happening now. <see cref="Detail"/> depends on the kind: the wheel index for
    /// <see cref="FailureKind.FlatTire"/>, the door index for <see cref="FailureKind.StuckDoor"/>, the gear that does not
    /// engage for <see cref="FailureKind.GearFault"/> on a manual gearbox (0 means stuck in the current gear, the
    /// automatic case), and for <see cref="FailureKind.EngineFailure"/> 1 when the overheating caused it. Otherwise 0.
    /// </summary>
    public sealed record ActiveFailure(FailureKind Kind, int Detail, double SinceSeconds)
    {
        public const int EngineFailureFromOverheat = 1;
        public const int GearStuckInCurrent = 0;
    }
}
