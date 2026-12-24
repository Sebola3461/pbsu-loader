using System.Collections.Generic;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>A bus a mechanic can work on, whoever drives it. Spots are in coordinates of <see cref="Root"/>.</summary>
    internal interface IServicedBus
    {
        Transform Root { get; }
        IReadOnlyList<PartSpot> Spots { get; }
        /// <summary>Stopped, engine off, parking brake on.</summary>
        bool Secured { get; }
        /// <summary>The pieces of the model that make up the part, or null when it has none of its own.</summary>
        PartPieces? PiecesOf(VehiclePart part);
        PartReading Read(VehiclePart part);
        void Replace(VehiclePart part);
    }
}
