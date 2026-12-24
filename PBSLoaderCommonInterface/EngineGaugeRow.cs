using PBSLoaderCommonInterface.Localization;
using UnityEngine;
using UnityEngine.UI;

namespace PBSLoaderCommonInterface
{
    /// <summary>Quarta linha do <see cref="HudPainel"/>: temperatura do motor e luz de manutenção.</summary>
    internal sealed class EngineGaugeRow
    {
        const float Height = 18f, Gap = 6f, PulseSeconds = 3f;
        internal const float HeightWithGap = Height + Gap;

        readonly GameObject _row;
        readonly Text _temperature, _checkIcon, _checkText;
        int _shownCelsius = int.MinValue;
        bool _checkLit;
        float _litSince;

        internal EngineGaugeRow(Transform panel)
        {
            RectTransform row = Kit.Novo("Motor", panel);
            _row = row.gameObject;
            Kit.Linha(row, 6, 0, TextAnchor.MiddleLeft);
            Kit.Tam(row, -1, Height);
            Kit.Tam(Kit.Texto(row, UiText.Get("panel.engine"), 11, Theme.TextoMudo, true, TextAnchor.MiddleLeft), 44, Height);
            _temperature = Kit.Texto(row, "", 13, Theme.Texto, true, TextAnchor.MiddleLeft);
            _temperature.horizontalOverflow = HorizontalWrapMode.Overflow;
            Kit.Tam(_temperature, 50, Height);
            _checkText = Kit.Texto(row, "", 11, Theme.Aviso, true, TextAnchor.MiddleRight);
            _checkText.horizontalOverflow = HorizontalWrapMode.Overflow;
            Kit.Tam(_checkText, -1, Height, 1);
            _checkIcon = Kit.Icone(row, Ico.Ferramenta, 13, HudPainel.Apagada);
            Kit.Tam(_checkIcon, 18, Height);
            _row.SetActive(false);
        }

        /// <summary>true quando a linha está na tela.</summary>
        internal bool Update(EngineGauge? reading)
        {
            if (_row.activeSelf != reading.HasValue) _row.SetActive(reading.HasValue);
            if (reading is not EngineGauge gauge) return false;

            int celsius = Mathf.RoundToInt(gauge.Celsius);
            if (celsius != _shownCelsius)
            {
                _shownCelsius = celsius;
                _temperature.text = celsius + " °C";
            }
            _temperature.color = gauge.Overheating ? Theme.Perigo : Theme.Texto;

            if (gauge.CheckVehicle != _checkLit)
            {
                _checkLit = gauge.CheckVehicle;
                _litSince = Time.unscaledTime;
                _checkText.text = _checkLit ? UiText.Get("panel.check_vehicle") : "";
            }
            Color light = _checkLit ? Theme.Alfa(Theme.Aviso, Brightness(Time.unscaledTime - _litSince)) : HudPainel.Apagada;
            _checkIcon.color = light;
            _checkText.color = light;
            return true;
        }

        static float Brightness(float seconds) => seconds < PulseSeconds ? 0.55f + 0.45f * Mathf.Cos(seconds * Mathf.PI * 3f) : 1f;
    }
}
