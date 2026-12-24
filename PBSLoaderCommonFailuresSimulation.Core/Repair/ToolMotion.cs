using System;
using System.Numerics;

namespace PBSLoaderCommonFailuresSimulation.Core.Repair
{
    public enum RepairTool { None, PressureGauge, Multimeter, Caliper, ImpactWrench, Ratchet, Jug, Bucket }

    /// <summary>The tool of a step. For one with a dial, the needle goes from <paramref name="From"/> to <paramref name="To"/>, both 0 to 1.</summary>
    public readonly record struct ToolUse(RepairTool Tool, float From = 0, float To = 0);

    /// <summary>
    /// The face of the part being worked on, in metres: half its size, how high above its middle and how far out of it a dial
    /// fits, and how far below the middle the ground is.
    /// </summary>
    public readonly record struct ToolFace(float HalfWidth, float HalfHeight, float DialHeight, float DialOut, float GroundBelow);

    /// <summary>
    /// Where the tool is on the face of the part, seen by the mechanic: x to the left, y up and z towards them, in metres.
    /// <paramref name="TurnDegrees"/> and <paramref name="NeedleDegrees"/> are clockwise.
    /// </summary>
    public readonly record struct ToolPose(Vector3 Offset, float TurnDegrees, float Scale, float NeedleDegrees);

    /// <summary>Movement of the tool during a step, as a function of how much of the step is done.</summary>
    public static class ToolMotion
    {
        /// <summary>The place of the "normal" mark on every dial.</summary>
        public const float NormalOnDial = 0.6f;

        public static bool HasDial(RepairTool tool) => tool is RepairTool.PressureGauge or RepairTool.Multimeter or RepairTool.Caliper;

        const float NeedleSweepDegrees = 240, NeedleShake = 0.05f;
        const int WheelNuts = 8, NutsSkipped = 3;
        const float NutCircle = 0.32f, NutClearanceMetres = 0.07f;
        const int CoverBolts = 4;
        const float BoltInset = 0.7f, RatchetSwingDegrees = 35, RatchetStrokes = 2;
        static readonly Vector3 RadiatorCap = new(0.29f, 0.36f, 0.05f), RadiatorDrain = new(-0.2f, 0, 0.2f);
        const float PouringDegrees = 70;

        public static ToolUse MeterOf(PartKind kind, PartReading reading) => new(kind switch
        {
            PartKind.Wipers => RepairTool.Multimeter,
            PartKind.Gearbox or PartKind.Door => RepairTool.Caliper,
            _ => RepairTool.PressureGauge,
        }, 0, OnDial(reading));

        /// <summary>0 to 1 on a dial whose <see cref="NormalOnDial"/> mark is the normal value. Too much stops at the end.</summary>
        public static float OnDial(PartReading reading) => (float)Math.Clamp(NormalOnDial * reading.Value / reading.Normal, 0, 1);

        public static ToolPose At(ToolUse use, float progress, ToolFace face)
        {
            float scale = Ease(progress, 0, 0.08f);
            return use.Tool switch
            {
                RepairTool.PressureGauge or RepairTool.Multimeter or RepairTool.Caliper =>
                    new ToolPose(new Vector3(0, face.DialHeight, face.DialOut), 0, scale, NeedleDegrees(use, progress)),
                RepairTool.ImpactWrench => ImpactWrench(progress, face) with { Scale = scale },
                RepairTool.Ratchet => Ratchet(progress, face) with { Scale = scale },
                RepairTool.Jug => new ToolPose(RadiatorCap, PouringDegrees * Ease(progress, 0.05f, 0.25f) * (1 - Ease(progress, 0.85f, 1)), scale, 0),
                RepairTool.Bucket => new ToolPose(RadiatorDrain with { Y = -face.GroundBelow }, 0, scale, 0),
                _ => default,
            };
        }

        // O ponteiro passa um pouco do valor e treme antes de parar.
        static float NeedleDegrees(ToolUse use, float progress)
        {
            float rise = Ease(progress, 0.15f, 0.6f);
            float shake = NeedleShake * MathF.Sin(progress * 40) * rise * (1 - Ease(progress, 0.55f, 0.9f)) * Math.Abs(use.To - use.From);
            return (Math.Clamp(use.From + (use.To - use.From) * rise + shake, 0, 1) - 0.5f) * NeedleSweepDegrees;
        }

        // As porcas são apertadas em cruz, pulando de uma para outra quase oposta.
        static ToolPose ImpactWrench(float progress, ToolFace face)
        {
            (int nut, float part) = Turn(progress, WheelNuts);
            Vector3 Place(int index)
            {
                float angle = index * NutsSkipped * 2 * MathF.PI / WheelNuts;
                return new Vector3(MathF.Sin(angle), MathF.Cos(angle), 0) * (NutCircle * face.HalfHeight);
            }
            float engaged = Ease(part, 0.2f, 0.35f) * (1 - Ease(part, 0.85f, 1));
            Vector3 at = Vector3.Lerp(Place(Math.Max(0, nut - 1)), Place(nut), Ease(part, 0, 0.2f));
            return new ToolPose(at + Vector3.UnitZ * (NutClearanceMetres * (1 - engaged)), engaged * 2 * MathF.Sin(part * 90), 1, 0);
        }

        static ToolPose Ratchet(float progress, ToolFace face)
        {
            (int bolt, float part) = Turn(progress, CoverBolts);
            Vector3 Place(int index) => new((index is 0 or 3 ? 1 : -1) * BoltInset * face.HalfWidth, (index is 0 or 2 ? 1 : -1) * BoltInset * face.HalfHeight, 0);
            Vector3 at = Vector3.Lerp(Place(Math.Max(0, bolt - 1)), Place(bolt), Ease(part, 0, 0.2f));
            float stroke = Math.Clamp((part - 0.2f) / 0.8f, 0, 1);
            return new ToolPose(at, RatchetSwingDegrees * MathF.Sin(stroke * RatchetStrokes * 2 * MathF.PI), 1, 0);
        }

        static (int Index, float Part) Turn(float progress, int count)
        {
            float along = Math.Clamp(progress, 0, 1) * count;
            int index = Math.Min(count - 1, (int)along);
            return (index, along - index);
        }

        static float Ease(float value, float from, float to) => PartMotion.Ease(value, from, to);
    }
}
