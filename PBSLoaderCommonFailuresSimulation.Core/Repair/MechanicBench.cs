using System;
using System.Collections.Generic;

namespace PBSLoaderCommonFailuresSimulation.Core.Repair
{
    public enum BenchOutcome { None, Measured, StepDone, Replaced }

    /// <summary>
    /// The work of one mechanic on one bus: measure first, then the steps of the recipe, one key press each. Letting go or
    /// looking away loses the current step but keeps the finished ones.
    /// </summary>
    public sealed class MechanicBench
    {
        public const double MeasureSeconds = 2.5;

        readonly HashSet<VehiclePart> _measured = new();
        readonly Dictionary<VehiclePart, int> _stepsDone = new();
        VehiclePart? _target;
        double _heldSeconds;
        bool _waitingRelease;

        /// <summary>0 to 1, of the step being held.</summary>
        public double Progress { get; private set; }

        public bool IsMeasured(VehiclePart part) => _measured.Contains(part);

        public int StepsDone(VehiclePart part) => _stepsDone.TryGetValue(part, out int done) ? done : 0;

        /// <summary>Steps finished plus the part of the current one already held. 0 while measuring.</summary>
        public double Stage(VehiclePart part) => StepsDone(part) + (part == _target && IsMeasured(part) ? Progress : 0);

        /// <summary>The replacement step to do now, or null while the part has not been measured.</summary>
        public RepairStep? NextStep(VehiclePart part) => IsMeasured(part) ? RepairRecipe.Of(part.Kind)[StepsDone(part)] : null;

        /// <summary>
        /// One frame. <paramref name="timeMultiplier"/> stretches every step (server rule). The key must be let go
        /// between steps, so that measuring never slides into replacing.
        /// </summary>
        public BenchOutcome Work(VehiclePart? target, bool held, double deltaSeconds, double timeMultiplier = 1)
        {
            if (target != _target || !held)
            {
                _target = target;
                _heldSeconds = 0;
                Progress = 0;
            }
            if (!held) _waitingRelease = false;
            if (target is not VehiclePart part || !held || _waitingRelease) return BenchOutcome.None;

            RepairStep? step = NextStep(part);
            double needed = Math.Max(0.1, (step?.Seconds ?? MeasureSeconds) * Math.Max(0, timeMultiplier));
            _heldSeconds += Math.Max(0, deltaSeconds);
            Progress = Math.Min(1, _heldSeconds / needed);
            if (_heldSeconds < needed) return BenchOutcome.None;

            _heldSeconds = 0;
            Progress = 0;
            _waitingRelease = true;
            return Finish(part, step);
        }

        /// <summary>Forgets readings and half-done work: the bus was driven, or it is another bus.</summary>
        public void Clear()
        {
            _measured.Clear();
            _stepsDone.Clear();
            _target = null;
            _heldSeconds = 0;
            Progress = 0;
        }

        BenchOutcome Finish(VehiclePart part, RepairStep? step)
        {
            if (step == null)
            {
                _measured.Add(part);
                return BenchOutcome.Measured;
            }
            int done = StepsDone(part) + 1;
            if (done < RepairRecipe.Of(part.Kind).Count)
            {
                _stepsDone[part] = done;
                return BenchOutcome.StepDone;
            }
            _stepsDone.Remove(part);
            _measured.Remove(part);
            return BenchOutcome.Replaced;
        }
    }
}
