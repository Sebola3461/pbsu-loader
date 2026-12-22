using System;
using System.Collections.Generic;
using System.Linq;
using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonInterface;
using PBSLoaderCommonInterface.Localization;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Interface;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation
{
    internal sealed class FailureSheet : IDisposable
    {
        const string TemperatureNotice = "temperature";
        const double TemperatureCardFromCelsius = 100;

        readonly FailureSession _session;
        readonly FailureSettings _settings;
        readonly Widget _temperatureCard;
        readonly HashSet<FailureKind> _notified = new();
        bool _hot;

        public FailureSheet(FailureSession session, FailureSettings settings, bool testButtons)
        {
            _session = session;
            _settings = settings;
            BuildPanel(testButtons);
            _temperatureCard = Hud.Adicionar(FailureSettings.Category, "temperatura", UiText.Get("failures.sheet.engine_temp"),
                () => _session.Engine is { } engine ? $"{engine.Thermal.Celsius:0} °C" : "—", 0,
                () => _session.Engine is { } engine && engine.Thermal.Celsius >= FailureTuning.Default.WarningCelsius ? Color.red : (Color?)null);
            _temperatureCard.Visivel = false;
            _session.FailuresChanged += UpdateNotices;
            Sdk.Quadro += Frame;
        }

        public void Dispose()
        {
            _session.FailuresChanged -= UpdateNotices;
            Sdk.Quadro -= Frame;
            _temperatureCard.Remover();
            Avisos.Limpar(FailureSettings.Category);
        }

        void BuildPanel(bool testButtons)
        {
            Painel panel = Paineis.Criar(FailureSettings.Category, "ficha", UiText.Get("failures.sheet.title"))
                .Se(() => _session.Engine == null)
                .Alerta(() => UiText.Get("failures.sheet.not_running"), NivelAlerta.Info)
                .FimSe()
                .Secao(UiText.Get("failures.sheet.systems"))
                .Valor(UiText.Get("failures.sheet.engine_temp"), () => _session.Engine is { } engine ? $"{engine.Thermal.Celsius:0} °C" : "—");
            foreach (FailureKind kind in FailureKinds.All)
                panel.Valor(FailureTexts.KindName(kind), () => Status(kind), FailureTexts.Symptom(kind));
            panel.Secao(UiText.Get("failures.pref.frequency"))
                .Valor(UiText.Get("failures.sheet.frequency_now"), () => FailureTexts.FrequencyName(_settings.Frequency))
                .Botoes(
                    (FailureTexts.FrequencyName(FailureFrequency.Rare), () => _settings.Frequency = FailureFrequency.Rare),
                    (FailureTexts.FrequencyName(FailureFrequency.Normal), () => _settings.Frequency = FailureFrequency.Normal),
                    (FailureTexts.FrequencyName(FailureFrequency.Frequent), () => _settings.Frequency = FailureFrequency.Frequent));
            if (!testButtons) return;
            panel.Secao(UiText.Get("failures.sheet.test"));
            foreach (FailureKind kind in FailureKinds.All)
                panel.Botoes(
                    (UiText.Format("failures.sheet.force", FailureTexts.KindName(kind)), () => _session.Force(kind)),
                    (UiText.Get("failures.sheet.repair"), () => _session.Repair(kind)));
        }

        string Status(FailureKind kind)
        {
            FailureEngine? engine = _session.Engine;
            if (engine == null) return "—";
            ActiveFailure? failure = engine.Active.FirstOrDefault(f => f.Kind == kind);
            if (failure != null)
            {
                string detail = FailureTexts.Detail(failure);
                return detail.Length > 0 ? UiText.Format("failures.status.broken_detail", detail) : UiText.Get("failures.status.broken");
            }
            if (!engine.Supports(kind)) return UiText.Get("failures.status.absent");
            if (!engine.Rules.Allows(kind)) return UiText.Get("failures.status.off");
            return UiText.Format("failures.status.ok", engine.KmSinceService(kind));
        }

        void Frame()
        {
            FailureEngine? engine = _session.Engine;
            _temperatureCard.Visivel = engine != null && (engine.Thermal.Celsius >= TemperatureCardFromCelsius || engine.Active.Count > 0);
            bool hot = engine != null && engine.Thermal.Celsius >= FailureTuning.Default.WarningCelsius;
            if (hot == _hot) return;
            _hot = hot;
            Avisos.Definir(FailureSettings.Category, TemperatureNotice, hot, Gravidade.Aviso, UiText.Get("failures.notice.hot"),
                UiText.Get("failures.notice.hot_detail"));
        }

        void UpdateNotices()
        {
            FailureEngine? engine = _session.Engine;
            foreach (FailureKind kind in FailureKinds.All)
            {
                ActiveFailure? failure = engine?.Active.FirstOrDefault(f => f.Kind == kind);
                bool active = failure != null;
                if (active == _notified.Contains(kind)) continue;
                if (active) _notified.Add(kind); else _notified.Remove(kind);
                string detail = failure != null ? FailureTexts.Detail(failure) : "";
                string text = detail.Length > 0 ? $"{detail}. {FailureTexts.Symptom(kind)}" : FailureTexts.Symptom(kind);
                Avisos.Definir(FailureSettings.Category, "kind." + kind, active, Gravidade.Falha, FailureTexts.KindName(kind), text);
            }
        }
    }
}
