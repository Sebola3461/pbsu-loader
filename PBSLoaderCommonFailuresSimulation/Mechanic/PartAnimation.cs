using System;
using System.Collections.Generic;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>
    /// The pieces of a part in the bus model: the ones drawn now, copied for the animation, and all that must not be drawn
    /// meanwhile. <paramref name="Pivot"/> is in coordinates of the bus; <paramref name="Side"/> is the one of <see cref="PartMotion.At"/>.
    /// </summary>
    internal sealed record PartPieces(IReadOnlyList<MeshRenderer> Drawn, IReadOnlyList<MeshRenderer> All, Vector3 Pivot, float Side, float Radius = 0f, JackPlace? Jack = null,
        PartUnit? Unit = null);

    /// <summary>A part the bus model does not have, shown with a model of ours.</summary>
    internal sealed record PartUnit(PartModel Model, UnitPath Path, Quaternion Facing);

    /// <summary>
    /// Shows one part coming out and another going in. Only copies move: the game writes the position of the real pieces
    /// every frame, so they stay where they are, not drawn, until the end.
    /// </summary>
    internal sealed class PartAnimation : IDisposable
    {
        const float RewindStagesPerSecond = 2.5f, VanishSeconds = 0.5f;

        readonly IServicedBus _bus;
        readonly VehiclePart _part;
        readonly Jack? _jack;
        readonly PartPieces _pieces;
        readonly GameObject _old, _new;
        readonly int _steps;
        readonly float _heightOnTheGround;
        float _shownStage, _vanished;
        bool _finishing;

        public PartAnimation(IServicedBus bus, VehiclePart part, PartPieces pieces)
        {
            (_bus, _part, _pieces, _steps) = (bus, part, pieces, RepairRecipe.Of(part.Kind).Count);
            if (pieces.Jack is JackPlace place) _jack = new Jack(bus.Root, place);
            _heightOnTheGround = PivotHeight();
            _old = Copy(bus.Root, "Old");
            _new = Copy(bus.Root, "New");
            foreach (MeshRenderer renderer in pieces.All) renderer.forceRenderingOff = true;
            Pose();
        }

        /// <summary>The replacement was completed: the old piece is cleared away and the real one shows again.</summary>
        public void Finish() => _finishing = true;

        /// <summary>False when it is over and can be disposed.</summary>
        public bool Frame(float stage, float deltaSeconds)
        {
            if (_old == null || _old.WasCollected) return false;
            if (_finishing)
            {
                _shownStage = _steps;
                _vanished += deltaSeconds / VanishSeconds;
                Pose();
                return _vanished < 1f;
            }
            _shownStage = stage >= _shownStage ? stage : Mathf.MoveTowards(_shownStage, stage, RewindStagesPerSecond * deltaSeconds);
            Pose();
            return _shownStage > 0f;
        }

        public void Dispose()
        {
            if (_jack != null)
            {
                _jack.Dispose();
                _bus.Raise(_part, 0f);
            }
            foreach (MeshRenderer renderer in _pieces.All)
                if (renderer != null && !renderer.WasCollected) renderer.forceRenderingOff = false;
            foreach (GameObject copy in new[] { _old, _new })
                if (copy != null && !copy.WasCollected) Object.Destroy(copy);
        }

        void Pose()
        {
            SwapScene scene = _pieces.Unit is PartUnit unit ? PartMotion.UnitAt(_part.Kind, _shownStage, unit.Path) : PartMotion.At(_part.Kind, _shownStage, _pieces.Side, _pieces.Radius, _jack == null ? 0f : PivotHeight() - _heightOnTheGround);
            Place(_old, scene.Old, 1f - Mathf.Clamp01(_vanished));
            Place(_new, scene.New, 1f);
            if (_jack == null) return;
            JackPose jack = PartMotion.JackAt(_shownStage);
            _jack.Pose(jack);
            _bus.Raise(_part, jack.Raised);
        }

        float PivotHeight() => _bus.Root.TransformPoint(_pieces.Pivot).y;

        void Place(GameObject copy, PiecePose pose, float extraScale)
        {
            float scale = pose.Scale * extraScale;
            bool visible = scale > 0.001f;
            if (copy.activeSelf != visible) copy.SetActive(visible);
            if (!visible) return;
            copy.transform.localPosition = _pieces.Pivot + pose.Offset.ToUnity();
            copy.transform.localRotation = new Quaternion(pose.Rotation.X, pose.Rotation.Y, pose.Rotation.Z, pose.Rotation.W);
            copy.transform.localScale = Vector3.one * scale;
        }

        static void AddModel(PartUnit unit, Transform pivot)
        {
            GameObject model = Object.Instantiate(unit.Model.Template, pivot);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = unit.Facing;
            model.SetActive(true);
        }

        GameObject Copy(Transform root, string name)
        {
            var pivot = new GameObject($"PBSLoaderCommonFailuresSimulation_{name}{_part.Kind}{_part.Index}");
            pivot.transform.SetParent(root, false);
            pivot.transform.localPosition = _pieces.Pivot;
            if (_pieces.Unit is PartUnit unit) AddModel(unit, pivot.transform);
            var properties = new MaterialPropertyBlock();
            foreach (MeshRenderer source in _pieces.Drawn)
            {
                MeshFilter filter = source.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                var piece = new GameObject(source.name) { layer = source.gameObject.layer };
                piece.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
                piece.transform.localScale = source.transform.lossyScale;
                piece.transform.SetParent(pivot.transform, true);
                piece.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                var renderer = piece.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = source.sharedMaterials;
                renderer.shadowCastingMode = source.shadowCastingMode;
                source.GetPropertyBlock(properties);
                renderer.SetPropertyBlock(properties);
            }
            return pivot;
        }
    }

    /// <summary>Runs the animations of the parts being replaced on one bus.</summary>
    internal sealed class PartAnimator
    {
        readonly Dictionary<VehiclePart, PartAnimation> _running = new();
        readonly List<VehiclePart> _over = new();

        public int RunningCount => _running.Count;

        public void Frame(IServicedBus bus, MechanicBench bench, float deltaSeconds)
        {
            foreach (PartSpot spot in bus.Spots)
            {
                float stage = (float)bench.Stage(spot.Part);
                if (!_running.TryGetValue(spot.Part, out PartAnimation? animation))
                {
                    if (stage <= 0f || bus.PiecesOf(spot.Part) is not PartPieces pieces) continue;
                    _running[spot.Part] = animation = new PartAnimation(bus, spot.Part, pieces);
                }
                if (!animation.Frame(stage, deltaSeconds)) _over.Add(spot.Part);
            }
            foreach (VehiclePart part in _over) Stop(part);
            _over.Clear();
        }

        public void Finish(VehiclePart part)
        {
            if (_running.TryGetValue(part, out PartAnimation? animation)) animation.Finish();
        }

        public void Clear()
        {
            foreach (PartAnimation animation in _running.Values) animation.Dispose();
            _running.Clear();
        }

        void Stop(VehiclePart part)
        {
            _running[part].Dispose();
            _running.Remove(part);
        }
    }
}
