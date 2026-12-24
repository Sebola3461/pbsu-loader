using System;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonInterface.Localization;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Entrada;
using PBSLoaderCommonUtils.Interface;
using PBSLoaderCommonUtils.Partida;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>
    /// On foot, shows every part of the bus and lets the mechanic measure and replace them by holding the interact key.
    /// Nothing here tells which part is broken; the readings do.
    /// </summary>
    internal sealed class MechanicView : IDisposable
    {
        const string NoticeId = "mechanic";
        const float NoticeSeconds = 8f;

        readonly FailureSession _session;
        readonly Atalho _toggleKey;
        readonly MechanicBench _bench = new();
        readonly PartAnimator _animator = new();
        readonly RepairSounds _sounds = new();
        readonly ToolView _tools = new();
        readonly LeakSound _leak = new();
        IServicedBus? _bus, _leakingBus;
        PartMarkers? _markers;
        bool _walking;

        public MechanicView(FailureSession session)
        {
            _session = session;
            _toggleKey = Atalhos.Registrar(FailureSettings.Category, "MechanicView", UiText.Get("failures.mechanic.key"), "V",
                descricao: UiText.Get("failures.mechanic.key_hint"), soComPainel: true);
            Sdk.Quadro += Frame;
        }

        /// <summary>Stretches every step; the dedicated server will set it (D7).</summary>
        public double TimeMultiplier { get; set; } = 1;

        internal Func<bool> HoldingKey { get; set; } = () => AndarAPe.InteractHeld;

        public bool IsOpen => _markers != null;

        internal IServicedBus? Bus => _bus;

        internal VehiclePart? Aimed { get; private set; }

        internal int AnimationsRunning => _animator.RunningCount;

        internal RepairTool ToolShowing => _tools.Showing;

        internal bool LeakPlaying => _leak.IsPlaying;

        internal bool SoundPlaying => _sounds.IsPlaying;

        public void Dispose()
        {
            Sdk.Quadro -= Frame;
            Close();
            _leak.Stop();
        }

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        void Open()
        {
            _bus = AndarAPe.Andando ? LocalBus.Of(_session) : null;
            if (_bus == null) return;
            _markers = new PartMarkers(_bus);
        }

        void Close()
        {
            _animator.Clear();
            _sounds.Stop();
            _tools.Clear();
            _markers?.Destroy();
            _markers = null;
            _bus = null;
            Aimed = null;
        }

        void Frame()
        {
            if (AndarAPe.Andando != _walking) WalkingChanged(AndarAPe.Andando);
            HissWhileLeaking();
            if (!_walking) return;
            if (_toggleKey.Apertou) Toggle();
            if (_bus == null) return;
            if (_session.Engine == null || _bus.Root == null || _bus.Root.WasCollected) Close();
            else Work(_bus);
        }

        // Só para quem está a pé: do banco, o chiado contaria ao motorista qual é o defeito.
        void HissWhileLeaking()
        {
            bool leaking = _walking && _session.IsLeakingAir && _bench.Stage(new VehiclePart(PartKind.AirSystem, 0)) == 0;
            if (leaking) _leakingBus ??= LocalBus.Of(_session);
            else _leakingBus = null;
            if (_leakingBus != null) _leak.Play(_leakingBus);
            else _leak.Stop();
        }

        void WalkingChanged(bool walking)
        {
            _walking = walking;
            if (!walking)
            {
                Close();
                _bench.Clear();
            }
            else if (_session.Engine != null)
                Avisos.Notificar(FailureSettings.Category, NoticeId, Gravidade.Info, UiText.Get("failures.mechanic.title"),
                    UiText.Format("failures.mechanic.open_hint", _toggleKey.Combinacao), NoticeSeconds);
        }

        void Work(IServicedBus bus)
        {
            Camera camera = Camera.main;
            if (camera == null) return;
            PartSpot? aimed = PartAim.Pick(bus.Spots, bus.Root.InverseTransformPoint(camera.transform.position).ToNumerics(),
                bus.Root.InverseTransformDirection(camera.transform.forward).ToNumerics());
            Aimed = aimed?.Part;
            _markers!.ShowNear(camera.transform.position);
            _markers.Highlight(Aimed);

            bool allowed = Aimed is not VehiclePart part || CanWorkOn(bus, part);
            RepairStep? step = Aimed is VehiclePart target ? _bench.NextStep(target) : null;
            BenchOutcome outcome = _bench.Work(Aimed, allowed && HoldingKey(), Time.deltaTime, TimeMultiplier);
            if (outcome == BenchOutcome.Replaced) _animator.Finish(Aimed!.Value);
            _animator.Frame(bus, _bench, Time.deltaTime);
            _sounds.Frame(bus.Root, aimed, _bench.Progress > 0 ? step : null, outcome is BenchOutcome.StepDone or BenchOutcome.Replaced ? step : null, Time.deltaTime);
            _tools.Frame(bus, Aimed, _bench.Progress > 0 ? ToolFor(bus, Aimed!.Value, step) : null, (float)_bench.Progress, outcome == BenchOutcome.Measured, Time.deltaTime);
            if (aimed is not PartSpot spot) return;
            if (outcome == BenchOutcome.Replaced)
            {
                bus.Replace(spot.Part);
                Avisos.Notificar(FailureSettings.Category, NoticeId, Gravidade.Info, UiText.Format("failures.mechanic.replaced", FailureTexts.PartName(spot.Part)),
                    UiText.Get("failures.mechanic.replaced_hint"), NoticeSeconds);
            }
            AndarAPe.Offer(Prompt(bus, spot, allowed));
        }

        static ToolUse ToolFor(IServicedBus bus, VehiclePart part, RepairStep? step) => step?.Tool ?? ToolMotion.MeterOf(part.Kind, bus.Read(part));

        bool CanWorkOn(IServicedBus bus, VehiclePart part) => !_bench.IsMeasured(part) || !RepairRecipe.NeedsSecuredBus(part.Kind) || bus.Secured;

        WalkPrompt Prompt(IServicedBus bus, PartSpot spot, bool allowed)
        {
            Vector3 anchor = bus.Root.TransformPoint(spot.Box.Center.ToUnity());
            string name = FailureTexts.PartName(spot.Part);
            RepairStep? step = _bench.NextStep(spot.Part);
            if (step == null) return new WalkPrompt(anchor, UiText.Format("failures.mechanic.measure", name), null, (float)_bench.Progress);

            string reading = $"{name}. {FailureTexts.Measure(spot.Part.Kind, bus.Read(spot.Part))}";
            if (!allowed) return new WalkPrompt(anchor, UiText.Get("failures.mechanic.secure_bus"), reading, ShowKey: false);
            string text = UiText.Format("failures.mechanic.step", FailureTexts.StepName(spot.Part.Kind, step), _bench.StepsDone(spot.Part) + 1,
                RepairRecipe.Of(spot.Part.Kind).Count);
            return new WalkPrompt(anchor, text, reading, (float)_bench.Progress);
        }
    }
}
