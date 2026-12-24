using PBSLoaderCommonFailuresSimulation.Core.Repair;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>Where a tool works on a part, in coordinates of the bus: the middle of the face and the way out of it.</summary>
    internal readonly record struct ToolPlace(Vector3 Middle, Vector3 Outward, ToolFace Face);

    /// <summary>Shows the tool of the step being held, working on the part. After a measurement it stays a moment, to be read.</summary>
    internal sealed class ToolView
    {
        const float ShrinkSeconds = 0.2f, ReadingSeconds = 1.2f;

        GameObject? _tool;
        Transform? _needle;
        ToolPlace _place;
        ToolUse _use;
        VehiclePart _part;
        Quaternion _facing;
        float _scale, _staySeconds;

        public RepairTool Showing => _tool != null && !_tool.WasCollected ? _use.Tool : RepairTool.None;

        /// <summary><paramref name="use"/> is null when nothing is being held.</summary>
        public void Frame(IServicedBus bus, VehiclePart? part, ToolUse? use, float progress, bool measured, float deltaSeconds)
        {
            if (use is ToolUse held && held.Tool != RepairTool.None && part is VehiclePart target)
            {
                if (Showing != held.Tool || _part != target) Take(bus, target, held);
                _use = held;
                _staySeconds = 0f;
                Pose(ToolMotion.At(held, progress, _place.Face));
                return;
            }
            if (Showing == RepairTool.None) return;
            if (measured)
            {
                _staySeconds = ReadingSeconds;
                Pose(ToolMotion.At(_use, 1f, _place.Face));
            }
            _staySeconds -= deltaSeconds;
            if (_staySeconds > 0f && part == _part && use == null) return;
            _scale -= deltaSeconds / ShrinkSeconds;
            if (_scale <= 0f) Clear();
            else _tool!.transform.localScale = Vector3.one * _scale;
        }

        public void Clear()
        {
            if (_tool != null && !_tool.WasCollected) Object.Destroy(_tool);
            _tool = null;
            _needle = null;
        }

        void Take(IServicedBus bus, VehiclePart part, ToolUse use)
        {
            Clear();
            if (FileOf(use.Tool) is not string file || PartModels.Get(file) is not PartModel model) return;
            (_part, _place) = (part, bus.ToolPlaceOf(part));
            _facing = FacingOf(bus.Root, _place, ToolMotion.HasDial(use.Tool));
            _tool = Copy(model, bus.Root);
            _needle = ToolMotion.HasDial(use.Tool) && PartModels.Get("needle.3ds") is PartModel needle ? Copy(needle, _tool.transform).transform : null;
        }

        // No piso e no teto não há "para cima" próprio: vale o de quem olha. O mostrador ali fica virado para o mecânico, porque
        // deitado não daria para ler.
        static Quaternion FacingOf(Transform root, ToolPlace place, bool dial)
        {
            if (Mathf.Abs(place.Outward.y) < 0.5f || Camera.main == null) return Quaternion.LookRotation(place.Outward, Vector3.up);
            Transform camera = Camera.main.transform;
            Vector3 up = root.InverseTransformDirection(camera.up);
            return dial
                ? Quaternion.LookRotation(root.InverseTransformPoint(camera.position) - place.Middle, up)
                : Quaternion.LookRotation(place.Outward, Vector3.ProjectOnPlane(up, Vector3.up));
        }

        void Pose(ToolPose pose)
        {
            if (_tool == null || _tool.WasCollected) return;
            _scale = pose.Scale;
            Transform tool = _tool.transform;
            tool.localPosition = _place.Middle + _facing * pose.Offset.ToUnity();
            tool.localRotation = _facing * Quaternion.Euler(0f, 0f, pose.TurnDegrees);
            tool.localScale = Vector3.one * _scale;
            if (_needle != null) _needle.localRotation = Quaternion.Euler(0f, 0f, pose.NeedleDegrees);
        }

        static GameObject Copy(PartModel model, Transform parent)
        {
            GameObject copy = Object.Instantiate(model.Template, parent);
            copy.transform.localPosition = Vector3.zero;
            copy.transform.localRotation = Quaternion.identity;
            copy.transform.localScale = Vector3.one;
            copy.SetActive(true);
            return copy;
        }

        static string? FileOf(RepairTool tool) => tool switch
        {
            RepairTool.PressureGauge => "pressure_gauge.3ds",
            RepairTool.Multimeter => "multimeter.3ds",
            RepairTool.Caliper => "caliper.3ds",
            RepairTool.ImpactWrench => "impact_wrench.3ds",
            RepairTool.Ratchet => "ratchet.3ds",
            RepairTool.Jug => "jug.3ds",
            RepairTool.Bucket => "bucket.3ds",
            _ => null,
        };
    }
}
