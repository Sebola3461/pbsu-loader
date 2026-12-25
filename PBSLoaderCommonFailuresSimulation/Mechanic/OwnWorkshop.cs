using System;
using System.Linq;
using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonInterface.Localization;
using PBSLoaderCommonUtils.Interface;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Simulacao;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>The bus of the player as the mechanics of the session see it, and what they do to it.</summary>
    internal sealed class OwnWorkshop : IDisposable
    {
        const string NoticeId = "visitor";
        const float NoticeSeconds = 8f;

        readonly FailureSession _session;
        readonly FailureSettings _settings;
        LocalBus? _bus;
        FailureEngine? _engine;

        public OwnWorkshop(FailureSession session, FailureSettings settings)
        {
            (_session, _settings) = (session, settings);
            BusWorkshop.OwnSheet = Sheet;
            BusWorkshop.RepairOwn = Repair;
            BusWorkshop.AllowedFailures = () => (ushort)_settings.Allowed;
        }

        public void Dispose()
        {
            BusWorkshop.OwnSheet = null;
            BusWorkshop.RepairOwn = null;
            BusWorkshop.AllowedFailures = null;
        }

        /// <summary>0 to 1, 0 with no leak.</summary>
        public static float LeakLoudness(FailureSession session) => session.IsLeakingAir ? LeakHiss.Volume(Ar.Pressao, Ar.PressaoCorte) : 0f;

        // Um ônibus por simulação: refeito a cada pedido, o balanço da suspensão mudaria as caixas e a ficha sairia toda hora.
        LocalBus? Bus()
        {
            if (_bus is not { Exists: true } || _engine != _session.Engine) (_bus, _engine) = (_session.Engine == null ? null : LocalBus.Of(_session), _session.Engine);
            return _bus;
        }

        WorkshopSheet? Sheet()
        {
            if (Bus() is not { } bus) return null;
            var parts = bus.Spots.Select(s => new WorkshopPart((byte)s.Part.Kind, (byte)s.Part.Index, s.Box.Center.ToUnity(), s.Box.Size.ToUnity(), (float)_session.Read(s.Part).Value));
            return new WorkshopSheet(_settings.AcceptsMechanic, _session.Engine!.Active.Count > 0, bus.Secured, LeakLoudness(_session), AndarAPe.BodyBounds, parts.ToList());
        }

        RepairVerdict Repair(byte kind, byte index, string mechanic)
        {
            var part = new VehiclePart((PartKind)kind, index);
            if (!_settings.AcceptsMechanic || Bus() is not { } bus || !bus.Spots.Any(s => s.Part == part)) return RepairVerdict.NotAccepted;
            if (RepairRecipe.NeedsSecuredBus(part.Kind) && !bus.Secured) return RepairVerdict.NotSecured;
            _session.Replace(part, mechanic);
            Avisos.Notificar(FailureSettings.Category, NoticeId, Gravidade.Info, UiText.Format("failures.notice.visitor", mechanic), UiText.Get("failures.notice.visitor_detail"), NoticeSeconds);
            return RepairVerdict.Done;
        }
    }
}
