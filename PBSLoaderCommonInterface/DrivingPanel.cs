using System;
using PBSLoaderCommonUtils;

namespace PBSLoaderCommonInterface
{
    /// <param name="Celsius">Temperatura do motor.</param>
    /// <param name="Overheating">Pinta a temperatura de vermelho.</param>
    /// <param name="CheckVehicle">Acende a luz de manutenção.</param>
    public readonly record struct EngineGauge(float Celsius, bool Overheating, bool CheckVehicle);

    /// <summary>O que um mod acrescenta ao painel de condução do canto inferior direito.</summary>
    public static class DrivingPanel
    {
        /// <summary>
        /// Lida a cada quadro da partida. A linha da temperatura e da luz de manutenção só existe enquanto ela devolver um
        /// valor. Um mod só: o último que atribuir vale.
        /// </summary>
        public static Func<EngineGauge?> Engine { get; set; }

        internal static EngineGauge? Read()
        {
            if (Engine == null) return null;
            try { return Engine(); }
            catch (Exception error)
            {
                Sdk.Registrar(error, "DrivingPanel.Engine");
                Engine = null;
                return null;
            }
        }
    }
}
