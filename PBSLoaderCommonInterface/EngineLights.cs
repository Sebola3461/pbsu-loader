using UnityEngine;
using UnityEngine.UI;

namespace PBSLoaderCommonInterface
{
    /// <summary>Temperatura do motor e luz de manutenção, na linha das luzes do <see cref="HudPainel"/>.</summary>
    internal sealed class EngineLights
    {
        const float RowHeight = 18f, TemperatureWidth = 42f, LightWidth = 18f, PulseSeconds = 3f;

        /// <summary>Quanto o painel alarga para os dois caberem.</summary>
        internal const float ExtraWidth = 60f;

        readonly Text _temperature, _check;
        int _shownCelsius = int.MinValue;
        bool _isLit;
        float _litSince;

        internal EngineLights(Transform lights)
        {
            _temperature = Kit.Texto(lights, "", 11, HudPainel.Apagada, true, TextAnchor.MiddleCenter);
            _temperature.horizontalOverflow = HorizontalWrapMode.Overflow;
            Kit.Tam(_temperature, TemperatureWidth, RowHeight);
            _check = Kit.Icone(lights, Ico.Ferramenta, 13, HudPainel.Apagada);
            Kit.Tam(_check, LightWidth, RowHeight);
            Show(false);
        }

        /// <summary>true quando estão na tela.</summary>
        internal bool Update(EngineGauge? reading)
        {
            if (_temperature.gameObject.activeSelf != reading.HasValue) Show(reading.HasValue);
            if (reading is not EngineGauge gauge)
            {
                _isLit = false;
                return false;
            }

            int celsius = Mathf.RoundToInt(gauge.Celsius);
            if (celsius != _shownCelsius)
            {
                _shownCelsius = celsius;
                _temperature.text = celsius + " °C";
            }
            _temperature.color = gauge.Overheating ? Theme.Perigo : HudPainel.Medida;
            if (gauge.CheckVehicle != _isLit) (_isLit, _litSince) = (gauge.CheckVehicle, Time.unscaledTime);
            _check.color = _isLit ? Theme.Alfa(Theme.Aviso, Brightness(Time.unscaledTime - _litSince)) : HudPainel.Apagada;
            return true;
        }

        void Show(bool visible)
        {
            _temperature.gameObject.SetActive(visible);
            _check.gameObject.SetActive(visible);
        }

        static float Brightness(float seconds) => seconds < PulseSeconds ? 0.55f + 0.45f * Mathf.Cos(seconds * Mathf.PI * 3f) : 1f;
    }
}
