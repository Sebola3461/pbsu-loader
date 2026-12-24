using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace PBSLoaderCommonFailuresSimulation.Core.Repair
{
    /// <summary>Where a piece is, relative to its fitted place, in bus coordinates. Scale 0 hides it.</summary>
    public readonly record struct PiecePose(Vector3 Offset, Quaternion Rotation, float Scale)
    {
        public static PiecePose Fitted { get; } = new(Vector3.Zero, Quaternion.Identity, 1);
        public static PiecePose Hidden { get; } = new(Vector3.Zero, Quaternion.Identity, 0);
    }

    /// <summary>The piece coming out and the one going in.</summary>
    public readonly record struct SwapScene(PiecePose Old, PiecePose New);

    /// <summary>
    /// Movement of a part being replaced, as a function of how much of the recipe is done: 1.5 is the second step halfway.
    /// Having no clock of its own, the piece follows the key and can go back when it is released.
    /// </summary>
    public static class PartMotion
    {
        const float LooseMetres = 0.04f;
        const float WheelPullMetres = 0.75f, WheelRollMetres = 1.5f, LyingHeightMetres = 0.16f;
        const float DoorPullMetres = 0.6f, DoorSlideMetres = 1.6f;
        const float WiperLiftDegrees = 14, WiperPullMetres = 0.7f, WiperDropMetres = 1.1f;

        /// <summary>Parts that are a separate piece in the bus model.</summary>
        public static bool IsAnimated(PartKind kind) => kind is PartKind.Wheel or PartKind.Door or PartKind.Wipers;

        /// <summary>
        /// <paramref name="side"/> is +1 for a part on the right of the bus and -1 on the left; for wipers, +1 when they are held
        /// at the bottom and -1 when they hang from the top.
        /// </summary>
        public static SwapScene At(PartKind kind, float stage, float side, float radius) => kind switch
        {
            PartKind.Wheel => Wheel(stage, side, Math.Max(0.1f, radius)),
            PartKind.Door => Door(stage, side),
            PartKind.Wipers => Wipers(stage, side),
            _ => new SwapScene(PiecePose.Fitted, PiecePose.Hidden),
        };

        /// <summary>The end held by the bus is the one that stays at the same height while the wiper sweeps.</summary>
        public static bool HangsFromTop(IReadOnlyList<(float Bottom, float Top)> sweep) =>
            sweep.Count > 1 && sweep.Max(f => f.Top) - sweep.Min(f => f.Top) < sweep.Max(f => f.Bottom) - sweep.Min(f => f.Bottom);

        static SwapScene Door(float stage, float side)
        {
            float swap = stage - 1;
            float pull = LooseMetres * Ease(stage, 0, 1) + (DoorPullMetres - LooseMetres) * Ease(swap, 0, 0.2f);
            var old = new PiecePose(new Vector3(side * pull, 0, -DoorSlideMetres * Ease(swap, 0.2f, 0.45f)), Quaternion.Identity, 1);
            if (swap < 0.4f) return new SwapScene(old, PiecePose.Hidden);

            float outside = DoorPullMetres * (1 - Ease(swap, 0.75f, 1));
            float remaining = DoorSlideMetres * (1 - Ease(swap, 0.45f, 0.75f));
            return new SwapScene(old, new PiecePose(new Vector3(side * outside, 0, remaining), Quaternion.Identity, Ease(swap, 0.4f, 0.45f)));
        }

        static SwapScene Wheel(float stage, float side, float radius)
        {
            float swap = stage - 1;
            float pull = LooseMetres * Ease(stage, 0, 1) + (WheelPullMetres - LooseMetres) * Ease(swap, 0, 0.2f);
            float rolledAway = -WheelRollMetres * Ease(swap, 0.2f, 0.45f);
            float lying = Ease(swap, 0.45f, 0.6f);
            var old = new PiecePose(new Vector3(side * pull, -(radius - LyingHeightMetres) * lying, rolledAway),
                About(Vector3.UnitZ, side * lying * MathF.PI / 2) * About(Vector3.UnitX, rolledAway / radius), 1);
            if (swap < 0.4f) return new SwapScene(old, PiecePose.Hidden);

            float remaining = WheelRollMetres * (1 - Ease(swap, 0.4f, 0.75f));
            float outside = WheelPullMetres - (WheelPullMetres - LooseMetres) * Ease(swap, 0.75f, 1) - LooseMetres * Ease(stage, 2, 3);
            return new SwapScene(old, new PiecePose(new Vector3(side * outside, 0, remaining), About(Vector3.UnitX, remaining / radius), Ease(swap, 0.4f, 0.45f)));
        }

        static SwapScene Wipers(float stage, float side)
        {
            float swap = stage - 1;
            Quaternion lifted = About(Vector3.UnitX, Radians(side * WiperLiftDegrees * Ease(stage, 0, 1)));
            float drop = Ease(swap, 0.2f, 0.5f);
            var old = new PiecePose(new Vector3(0, -WiperDropMetres * drop, WiperPullMetres * Ease(swap, 0, 0.25f)), lifted, 1 - Ease(swap, 0.4f, 0.5f));
            if (swap < 0.45f) return new SwapScene(old, PiecePose.Hidden);

            float away = 1 - Ease(swap, 0.55f, 0.85f);
            Quaternion lowering = About(Vector3.UnitX, Radians(side * WiperLiftDegrees * (1 - Ease(swap, 0.85f, 1))));
            return new SwapScene(old, new PiecePose(new Vector3(0, 0, WiperPullMetres * away), lowering, Ease(swap, 0.45f, 0.55f)));
        }

        static float Ease(float value, float from, float to)
        {
            float t = Math.Clamp((value - from) / (to - from), 0, 1);
            return t * t * (3 - 2 * t);
        }

        static float Radians(float degrees) => degrees * MathF.PI / 180;

        static Quaternion About(Vector3 axis, float radians) => Quaternion.CreateFromAxisAngle(axis, radians);
    }
}
