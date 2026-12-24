using System;

namespace PBSLoaderCommonFailuresSimulation.Core.Repair
{
    /// <summary>One line of the service history of a bus: who replaced which part, and when. Never edited afterwards.</summary>
    public sealed record ServiceRecord(DateTimeOffset At, string Author, PartKind Part, int Index, FailureKind? Fixed);
}
