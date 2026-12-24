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
    /// How a unit leaves the body and comes back: <paramref name="Outward"/> and <paramref name="Sideways"/> are unit vectors in
    /// bus coordinates, <paramref name="Pull"/> is how far out it comes, and <paramref name="Drop"/> is how far below its place the ground is. Null when there is no ground to
    /// leave it on, and then the old one just fades away.
    /// </summary>
    public readonly record struct UnitPath(Vector3 Outward, Vector3 Sideways, float? Drop, float Pull = 0.55f);

    /// <summary>
    /// The jack: <paramref name="Outside"/> is 1 beside the bus and 0 under it, <paramref name="Extended"/> goes from closed to
    /// touching the chassis, and <paramref name="Raised"/> is how much of the lift the bus has taken.
    /// </summary>
    public readonly record struct JackPose(float Scale, float Outside, float Extended, float Raised, float LeverDegrees)
    {
        public static JackPose Away { get; } = new(0, 1, 0, 0, 0);
    }

    /// <summary>
    /// Movement of a part being replaced, as a function of how much of the recipe is done: 1.5 is the second step halfway.
    /// Having no clock of its own, the piece follows the key and can go back when it is released.
    /// </summary>
    public static class PartMotion
    {
        const float LooseWheelMetres = 0.015f;
        const float LeverRestDegrees = 12, LeverStrokeDegrees = 22, LeverStrokes = 5;
        const int JackStep = 1, WheelSwapStep = 2, LowerStep = 3, TightenStep = 4;
        const float WheelPullMetres = 0.75f, WheelRollMetres = 1.5f, LyingHeightMetres = 0.16f;
        const float UnitInsideMetres = 0.2f, UnitProudMetres = 0.05f, UnitAsideMetres = 0.9f;
        const float WiperLiftDegrees = 14, WiperPullMetres = 0.7f, WiperDropMetres = 1.1f;

        /// <summary>
        /// <paramref name="side"/> is +1 for a part on the right of the bus and -1 on the left; for wipers, +1 when they are held
        /// at the bottom and -1 when they hang from the top. <paramref name="raised"/> is how high the jack holds the bus, in metres:
        /// a wheel off the bus is on the ground.
        /// </summary>
        public static SwapScene At(PartKind kind, float stage, float side, float radius, float raised = 0) => kind switch
        {
            PartKind.Wheel => OnTheGround(Wheel(stage, side, Math.Max(0.1f, radius)), raised),
            PartKind.Wipers => Wipers(stage, side),
            _ => new SwapScene(PiecePose.Fitted, PiecePose.Hidden),
        };

        /// <summary>The jack under the bus while a wheel is replaced: in place and raised before the wheel comes off, away after the new one is on.</summary>
        public static JackPose JackAt(float stage)
        {
            if (stage <= JackStep || stage >= TightenStep) return JackPose.Away;
            float up = stage - JackStep, down = stage - LowerStep;
            float pumped = Math.Clamp((up - 0.25f) / 0.75f, 0, 1);
            float left = down > 0 ? 1 - Ease(down, 0, 0.7f) : 1;
            float stroke = pumped < 1 ? MathF.Abs(MathF.Sin(pumped * LeverStrokes * MathF.PI)) : 0;
            return new JackPose(
                Scale: Ease(up, 0, 0.1f) * (1 - Ease(down, 0.9f, 1)),
                Outside: 1 - Ease(up, 0, 0.25f) + Ease(down, 0.7f, 0.95f),
                Extended: Math.Min(1, Math.Min(pumped, left) / 0.4f),
                Raised: Math.Clamp((Math.Min(pumped, left) - 0.4f) / 0.6f, 0, 1),
                LeverDegrees: LeverRestDegrees + LeverStrokeDegrees * stroke);
        }

        /// <summary>The end held by the bus is the one that stays at the same height while the wiper sweeps.</summary>
        public static bool HangsFromTop(IReadOnlyList<(float Bottom, float Top)> sweep) =>
            sweep.Count > 1 && sweep.Max(f => f.Top) - sweep.Min(f => f.Top) < sweep.Max(f => f.Bottom) - sweep.Min(f => f.Bottom);

        /// <summary>
        /// A unit that sits inside the body, where the bus model shows nothing: it comes out through the wall during the first
        /// steps, is put aside, and the new one goes in from the other side.
        /// </summary>
        public static SwapScene UnitAt(PartKind kind, float stage, UnitPath path)
        {
            int replace = RepairRecipe.ReplaceStepOf(kind), steps = RepairRecipe.Of(kind).Count;
            float swap = stage - replace;
            float aside = Ease(swap, 0.3f, 0.55f);
            float pulled = (UnitInsideMetres + UnitProudMetres) * Ease(stage, 0, Math.Max(replace, 0.1f)) - UnitInsideMetres
                + (path.Pull - UnitProudMetres) * Ease(swap, 0.1f, 0.3f);
            PiecePose old = Unit(path, pulled, -aside, aside, path.Drop.HasValue ? 1 : 1 - Ease(swap, 0.4f, 0.55f));
            if (swap < 0.45f) return new SwapScene(old, PiecePose.Hidden);

            float away = 1 - Ease(swap, 0.55f, 0.75f);
            float closed = steps > replace + 1 ? Ease(stage, replace + 1, steps) : Ease(swap, 0.9f, 1);
            float outside = UnitProudMetres + (path.Pull - UnitProudMetres) * (1 - Ease(swap, 0.75f, 0.9f)) - (UnitInsideMetres + UnitProudMetres) * closed;
            return new SwapScene(old, Unit(path, outside, away, away, Ease(swap, 0.45f, 0.5f)));
        }

        static PiecePose Unit(UnitPath path, float outward, float sideways, float down, float scale) =>
            new(path.Outward * outward + path.Sideways * (sideways * UnitAsideMetres) - Vector3.UnitY * (down * (path.Drop ?? 0)), Quaternion.Identity, scale);

        static SwapScene OnTheGround(SwapScene wheels, float raised) => new(Lowered(wheels.Old, raised), Lowered(wheels.New, raised));

        static PiecePose Lowered(PiecePose wheel, float raised) =>
            wheel with { Offset = wheel.Offset - Vector3.UnitY * raised * Math.Min(1, Math.Abs(wheel.Offset.X) / WheelPullMetres) };

        static SwapScene Wheel(float stage, float side, float radius)
        {
            float swap = stage - WheelSwapStep;
            float pull = LooseWheelMetres * Ease(stage, 0, 1) + (WheelPullMetres - LooseWheelMetres) * Ease(swap, 0, 0.2f);
            float rolledAway = -WheelRollMetres * Ease(swap, 0.2f, 0.45f);
            float lying = Ease(swap, 0.45f, 0.6f);
            var old = new PiecePose(new Vector3(side * pull, -(radius - LyingHeightMetres) * lying, rolledAway),
                About(Vector3.UnitZ, side * lying * MathF.PI / 2) * About(Vector3.UnitX, rolledAway / radius), 1);
            if (swap < 0.4f) return new SwapScene(old, PiecePose.Hidden);

            float remaining = WheelRollMetres * (1 - Ease(swap, 0.4f, 0.75f));
            float outside = WheelPullMetres - (WheelPullMetres - LooseWheelMetres) * Ease(swap, 0.75f, 1) - LooseWheelMetres * Ease(stage, TightenStep, TightenStep + 1);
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

        internal static float Ease(float value, float from, float to)
        {
            float t = Math.Clamp((value - from) / (to - from), 0, 1);
            return t * t * (3 - 2 * t);
        }

        static float Radians(float degrees) => degrees * MathF.PI / 180;

        static Quaternion About(Vector3 axis, float radians) => Quaternion.CreateFromAxisAngle(axis, radians);
    }
}
