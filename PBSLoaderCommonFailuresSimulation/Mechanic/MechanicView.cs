using System;
using System.Collections.Generic;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonInterface.Localization;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Entrada;
using PBSLoaderCommonUtils.Interface;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>
    /// On foot, shows every part of the bus and lets the mechanic measure and replace them by holding the interact key.
    /// Nothing here tells which part is broken; the readings do.
    /// </summary>
    internal sealed class MechanicView : IDisposable
    {
        static readonly VehiclePart AirSystem = new(PartKind.AirSystem, 0);
        const string NoticeId = "mechanic";
        const float NoticeSeconds = 8f;
        const float OpenMetres = 8f, CloseMetres = 14f;

        readonly FailureSession _session;
        readonly Atalho _toggleKey;
        readonly MechanicBench _bench = new();
        readonly PartAnimator _animator = new();
        readonly RepairSounds _sounds = new();
        readonly ToolView _tools = new();
        readonly LeakSounds _leaks = new();
        IServicedBus? _bus;
        Transform? _lastWorkedOn;
        Vector3? _ownTank;
        PartMarkers? _markers;
        readonly List<(Transform Root, Vector3 Tank, float Loudness)> _leakingNow = new();
        bool _walking;

        public MechanicView(FailureSession session)
        {
            _session = session;
            _toggleKey = Atalhos.Registrar(FailureSettings.Category, "MechanicView", UiText.Get("failures.mechanic.key"), "V",
                descricao: UiText.Get("failures.mechanic.key_hint"), soComPainel: true);
            Sdk.Quadro += Frame;
        }

        /// <summary>Stretches every step, on top of what the session asks for (<see cref="WorkshopRules.RepairTime"/>).</summary>
        public double TimeMultiplier { get; set; } = 1;

        internal Func<bool> HoldingKey { get; set; } = () => AndarAPe.InteractHeld;

        public bool IsOpen => _markers != null;

        internal IServicedBus? Bus => _bus;

        internal VehiclePart? Aimed { get; private set; }

        internal int AnimationsRunning => _animator.RunningCount;

        internal RepairTool ToolShowing => _tools.Showing;

        internal bool LeakPlaying(Transform root) => _leaks.IsPlaying(root);

        internal bool SoundPlaying => _sounds.IsPlaying;

        public void Dispose()
        {
            Sdk.Quadro -= Frame;
            Close();
            _leaks.Stop();
        }

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        void Open()
        {
            _bus = AndarAPe.Andando ? BusAtHand() : null;
            if (_bus == null) return;
            if (_bus.Root != _lastWorkedOn) _bench.Clear();
            _lastWorkedOn = _bus.Root;
            _markers = new PartMarkers(_bus);
        }

        /// <summary>The bus the player stands in, or else the closest one.</summary>
        IServicedBus? BusAtHand()
        {
            LocalBus? own = _session.Engine != null ? LocalBus.Of(_session) : null;
            if (AndarAPe.DentroDoOnibus) return own;
            Vector3 feet = AndarAPe.PosicaoPe;
            GuestWorkshop? guest = null;
            float closest = own != null ? own.DistanceTo(feet) : float.MaxValue;
            foreach (GuestWorkshop candidate in BusWorkshop.Guests)
            {
                if (!candidate.Exists) continue;
                using var bus = new RemoteBus(candidate);
                float distance = candidate.Root == AndarAPe.GuestBus?.Root ? -1f : bus.DistanceTo(feet);
                if (distance > OpenMetres || distance >= closest) continue;
                (guest, closest) = (candidate, distance);
            }
            if (guest == null) return own;
            if (guest.Sheet.AcceptsMechanic) return new RemoteBus(guest);
            Avisos.Notificar(FailureSettings.Category, NoticeId, Gravidade.Info, UiText.Format("failures.mechanic.not_accepted", guest.OwnerName),
                UiText.Get("failures.mechanic.not_accepted_hint"), NoticeSeconds);
            return null;
        }

        void Close()
        {
            _animator.Clear();
            _sounds.Stop();
            _tools.Clear();
            _markers?.Destroy();
            _markers = null;
            (_bus as IDisposable)?.Dispose();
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
            if (!_bus.Exists || _bus is RemoteBus && _bus.DistanceTo(AndarAPe.PosicaoPe) > CloseMetres) Close();
            else Work(_bus);
        }

        // Só para quem está a pé: do banco, o chiado contaria ao motorista qual é o defeito.
        void HissWhileLeaking()
        {
            _leakingNow.Clear();
            if (_walking)
            {
                if (_session.IsLeakingAir && Veiculo.Raiz is { } own && !IsBleeding(own) && (_ownTank ??= OwnTank()) is Vector3 tank) _leakingNow.Add((own, tank, OwnWorkshop.LeakLoudness(_session)));
                foreach (GuestWorkshop guest in BusWorkshop.Guests)
                    if (guest.Exists && guest.Sheet.LeakLoudness > 0f && !IsBleeding(guest.Root) && TankOf(guest.Sheet) is Vector3 place) _leakingNow.Add((guest.Root, place, guest.Sheet.LeakLoudness));
            }
            _leaks.Frame(_leakingNow);
        }

        bool IsBleeding(Transform root) => root == _lastWorkedOn && _bench.Stage(AirSystem) > 0;

        Vector3? OwnTank() => BusWorkshop.OwnSheet?.Invoke() is { } sheet ? TankOf(sheet) : null;

        static Vector3? TankOf(WorkshopSheet sheet)
        {
            foreach (WorkshopPart part in sheet.Parts)
                if (part.Kind == (byte)PartKind.AirSystem) return part.Center;
            return null;
        }

        void WalkingChanged(bool walking)
        {
            _walking = walking;
            _ownTank = null;
            if (!walking)
            {
                Close();
                _bench.Clear();
            }
            else if (_session.Engine != null || BusWorkshop.Guests.Count > 0)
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
            BenchOutcome outcome = _bench.Work(Aimed, allowed && HoldingKey(), Time.deltaTime, TimeMultiplier * (BusWorkshop.SessionRules?.RepairTime ?? 1f));
            if (outcome == BenchOutcome.Replaced) _animator.Finish(Aimed!.Value);
            _animator.Frame(bus, _bench, Time.deltaTime);
            _sounds.Frame(bus.Root, aimed, _bench.Progress > 0 ? step : null, outcome is BenchOutcome.StepDone or BenchOutcome.Replaced ? step : null, Time.deltaTime);
            _tools.Frame(bus, Aimed, _bench.Progress > 0 ? ToolFor(bus, Aimed!.Value, step) : null, (float)_bench.Progress, outcome == BenchOutcome.Measured, Time.deltaTime);
            if (aimed is not PartSpot spot) return;
            if (outcome == BenchOutcome.Replaced)
            {
                string name = bus.NameOf(spot.Part);
                bus.Replace(spot.Part, verdict => Tell(verdict, name));
            }
            AndarAPe.Offer(Prompt(bus, spot, allowed));
        }

        static void Tell(RepairVerdict verdict, string part)
        {
            bool done = verdict == RepairVerdict.Done;
            string detail = verdict switch
            {
                RepairVerdict.Done => "failures.mechanic.replaced_hint",
                RepairVerdict.NotSecured => "failures.mechanic.refused_unsecured",
                RepairVerdict.TooFar => "failures.mechanic.refused_far",
                RepairVerdict.TooSoon => "failures.mechanic.refused_soon",
                _ => "failures.mechanic.refused_owner",
            };
            Avisos.Notificar(FailureSettings.Category, NoticeId, done ? Gravidade.Info : Gravidade.Aviso,
                UiText.Format(done ? "failures.mechanic.replaced" : "failures.mechanic.refused", part), UiText.Get(detail), NoticeSeconds);
        }

        static ToolUse ToolFor(IServicedBus bus, VehiclePart part, RepairStep? step) => step?.Tool ?? ToolMotion.MeterOf(part.Kind, bus.Read(part));

        bool CanWorkOn(IServicedBus bus, VehiclePart part) => !_bench.IsMeasured(part) || !RepairRecipe.NeedsSecuredBus(part.Kind) || bus.Secured;

        WalkPrompt Prompt(IServicedBus bus, PartSpot spot, bool allowed)
        {
            Vector3 anchor = bus.Root.TransformPoint(spot.Box.Center.ToUnity());
            string name = bus.NameOf(spot.Part);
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
