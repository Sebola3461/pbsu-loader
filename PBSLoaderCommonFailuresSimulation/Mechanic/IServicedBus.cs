using System;
using System.Collections.Generic;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonUtils.Partida;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>A bus a mechanic can work on, whoever drives it. Spots are in coordinates of <see cref="Root"/>.</summary>
    internal interface IServicedBus
    {
        /// <summary>False when the bus left the scene or its failures stopped being simulated.</summary>
        bool Exists { get; }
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
        /// <summary>The answer comes later when the bus belongs to someone else, or never if they left.</summary>
        void Replace(VehiclePart part, Action<RepairVerdict> answered);
        string NameOf(VehiclePart part);
        float DistanceTo(Vector3 world);
    }
}
