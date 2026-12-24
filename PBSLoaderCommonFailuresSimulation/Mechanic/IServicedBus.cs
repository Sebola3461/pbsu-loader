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
        ToolPlace ToolPlaceOf(VehiclePart part);
        /// <summary>Raises the corner of a wheel with the jack, from 0 (on the ground) to 1.</summary>
        void Raise(VehiclePart wheel, float amount);
        PartReading Read(VehiclePart part);
        void Replace(VehiclePart part);
    }
}
