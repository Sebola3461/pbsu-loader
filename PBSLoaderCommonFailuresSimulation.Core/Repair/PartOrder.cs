using System.Collections.Generic;

namespace PBSLoaderCommonFailuresSimulation.Core.Repair
{
    /// <summary>Which wheel or door a numbered part is, from where the boxes are: the side and the position from the front.</summary>
    public readonly record struct PartOrder(bool IsLeft, int FromFront)
    {
        const float SameAxleMetres = 0.6f;

        /// <summary>1 is the first of its kind on that side. Dual wheels on the same axle count as one.</summary>
        public static PartOrder Of(VehiclePart part, IReadOnlyList<PartSpot> spots)
        {
            float? x = null, z = null;
            foreach (PartSpot spot in spots)
                if (spot.Part == part) (x, z) = (spot.Box.Center.X, spot.Box.Center.Z);
            bool left = x < 0;
            var ahead = new List<float>();
            foreach (PartSpot spot in spots)
            {
                bool sameSide = spot.Part.Kind == part.Kind && spot.Box.Center.X < 0 == left;
                if (sameSide && spot.Box.Center.Z > z + SameAxleMetres && !ahead.Exists(other => System.MathF.Abs(other - spot.Box.Center.Z) <= SameAxleMetres)) ahead.Add(spot.Box.Center.Z);
            }
            return new PartOrder(left, ahead.Count + 1);
        }
    }
}
