using System;
using System.Linq;
using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonInterface;
using PBSLoaderCommonInterface.Localization;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Interface;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Simulacao;

namespace PBSLoaderCommonFailuresSimulation
{
    /// <summary>What the driver sees: gauges and one maintenance light, never which part broke.</summary>
    internal sealed class FailureSheet : IDisposable
    {
        const string CheckNotice = "check", TemperatureNotice = "temperature";
        const float NoticeSeconds = 10f;
        const int HistoryLines = 5;

        readonly FailureSession _session;
        readonly FailureSettings _settings;
        bool _hot, _checkVehicle;

        public FailureSheet(FailureSession session, FailureSettings settings, bool testButtons)
        {
            _session = session;
            _settings = settings;
            BuildPanel(testButtons);
            DrivingPanel.Engine = Gauge;
            Sdk.Quadro += Frame;
        }

        bool IsSimulating => _session.Engine != null;

        bool IsHot => _session.Engine is { } engine && engine.Thermal.Celsius >= FailureTuning.Default.WarningCelsius;

        bool MustCheckVehicle => _session.Engine is { Active.Count: > 0 };

        public void Dispose()
        {
            Sdk.Quadro -= Frame;
            DrivingPanel.Engine = null;
            Avisos.Limpar(FailureSettings.Category);
        }

        EngineGauge? Gauge() =>
            _session.Engine is { } engine ? new EngineGauge((float)engine.Thermal.Celsius, IsHot, MustCheckVehicle) : null;

        void BuildPanel(bool testButtons)
        {
            Painel panel = Paineis.Criar(FailureSettings.Category, "ficha", UiText.Get("failures.sheet.title"))
                .Se(() => !IsSimulating)
                .Alerta(WhyNothingFails, NivelAlerta.Info)
                .FimSe()
                .Secao(UiText.Get("failures.sheet.multiplayer")).Preferencia(_settings.AcceptsMechanicEntry)
                .Se(() => IsSimulating)
                .Secao(UiText.Get("failures.sheet.dashboard"))
                .Valor(UiText.Get("failures.sheet.light"), () => UiText.Get(MustCheckVehicle ? "failures.sheet.light_on" : "failures.sheet.light_off"),
                    UiText.Get("failures.sheet.light_hint"))
                .Valor(UiText.Get("failures.sheet.engine_temp"), () => _session.Engine is { } engine ? $"{engine.Thermal.Celsius:0} °C" : "—")
                .Valor(UiText.Get("failures.sheet.air"), () => Ar.Simulando ? $"{Ar.Pressao:0.0} bar" : "—")
                .Secao(UiText.Get("failures.sheet.service"));
            foreach (PartKind kind in Enum.GetValues<PartKind>())
            {
                FailureKind failure = new VehiclePart(kind, 0).Failure;
                panel.Valor(FailureTexts.SystemName(kind), () => KmSinceService(failure));
            }
            panel.Secao(UiText.Get("failures.sheet.history")).Texto(History)
                .Se(() => IsSimulating && BusWorkshop.SessionRules != null)
                .Alerta(() => UiText.Format("failures.sheet.session_rules", FailureTexts.FrequencyName(_settings.Rules.Frequency)), NivelAlerta.Info)
                .Se(() => IsSimulating && BusWorkshop.SessionRules == null)
                .Valor(UiText.Get("failures.pref.frequency"), () => FailureTexts.FrequencyName(_settings.Frequency), UiText.Get("failures.sheet.trip_choice"))
                .Se(() => IsSimulating);
            if (!testButtons) return;
            panel.Secao(UiText.Get("failures.sheet.test"));
            foreach (FailureKind kind in FailureKinds.All)
                panel.Botoes(
                    (UiText.Format("failures.sheet.force", FailureTexts.KindName(kind)), () => _session.Force(kind)),
                    (UiText.Get("failures.sheet.repair"), () => _session.Repair(kind)));
        }

        string KmSinceService(FailureKind kind)
        {
            if (_session.Engine is not { } engine) return "—";
            return engine.Supports(kind) ? UiText.Format("failures.sheet.km", engine.KmSinceService(kind)) : UiText.Get("failures.status.absent");
        }

        string History()
        {
            if (_session.History.Count == 0) return UiText.Get("failures.sheet.no_history");
            return string.Join("\n", _session.History.Reverse().Take(HistoryLines).Select(HistoryLine));
        }

        static string HistoryLine(ServiceRecord record)
        {
            string line = $"{record.At.LocalDateTime:g}   {FailureTexts.PartName(new VehiclePart(record.Part, record.Index))}";
            return record.Author == FailureSession.LocalAuthor ? line : $"{line} ({record.Author})";
        }

        string WhyNothingFails()
        {
            if (_settings.Rules.IsActive) return UiText.Get("failures.sheet.not_running");
            return UiText.Get(BusWorkshop.SessionRules != null ? "failures.sheet.session_off" : "failures.sheet.trip_off");
        }

        void Frame()
        {
            NotifyOnRise(ref _checkVehicle, MustCheckVehicle, CheckNotice, "failures.notice.check", "failures.notice.check_detail");
            NotifyOnRise(ref _hot, IsHot, TemperatureNotice, "failures.notice.hot", "failures.notice.hot_detail");
        }

        // Só quando a luz acende: um segundo defeito com a luz já acesa não se anuncia, como num painel de verdade.
        static void NotifyOnRise(ref bool previous, bool current, string id, string titleKey, string detailKey)
        {
            if (current && !previous) Avisos.Notificar(FailureSettings.Category, id, Gravidade.Aviso, UiText.Get(titleKey), UiText.Get(detailKey), NoticeSeconds);
            previous = current;
        }
    }
}
