using System;

namespace PBSLoaderCommonExtra.Core.State.Simulation;

/// <summary>Quilometragem do ônibus, somando a distância percorrida a cada passo.</summary>
public static class OdometerModel
{
    /// <summary>
    /// Devolve a quilometragem depois de <paramref name="deltaSeconds"/> a <paramref name="speedKmh"/>. Ré também
    /// conta; passo não positivo ou valor não finito não muda nada.
    /// </summary>
    public static double Advance(double odometerKm, double speedKmh, double deltaSeconds)
    {
        if (!(deltaSeconds > 0) || !double.IsFinite(deltaSeconds) || !double.IsFinite(speedKmh)) return odometerKm;
        return odometerKm + Math.Abs(speedKmh) * deltaSeconds / 3600.0;
    }
}
