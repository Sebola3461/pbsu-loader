using System;

namespace PBSLoaderCommonFailuresSimulation.Core.Repair
{
    /// <summary>How loud an air leak is. An empty tank makes no sound.</summary>
    public static class LeakHiss
    {
        const float SilentBar = 0.3f;

        /// <summary>0 to 1, for a tank at <paramref name="bar"/> that is full at <paramref name="fullBar"/>.</summary>
        public static float Volume(float bar, float fullBar) =>
            fullBar <= SilentBar ? 0 : MathF.Sqrt(Math.Clamp((bar - SilentBar) / (fullBar - SilentBar), 0, 1));
    }
}
