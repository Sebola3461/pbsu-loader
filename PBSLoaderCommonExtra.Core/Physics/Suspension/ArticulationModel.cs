using System;

namespace PBSLoaderCommonExtra.Core.Physics.Suspension;

/// <summary>
/// Resposta da guinada (dobra) da articulação ao ângulo atual: amortecimento crescente perto do batente
/// (antiencanivetamento) e quanto torque o empurrador deve perder para não se jogar contra o limite.
/// </summary>
public static class ArticulationDynamics
{
    /// <summary>Amortecimento extra no batente, como múltiplo do amortecimento base.</summary>
    const double PeakMultiplier = 3;

    /// <summary>
    /// Torque mínimo garantido no batente, mesmo dobrado ao máximo. Sem mola na guinada (só amortecedor, porque a
    /// junta não tem uma "posição reta" confiável para travar, 27/11), nada desdobra sozinho enquanto o ônibus está
    /// parado; cortar até zero travava o articulado dobrado sem conseguir sair de lá nem para se desencavalar.
    /// </summary>
    const double MinTorqueFraction = 0.35;

    /// <summary>
    /// Fração de 0 (dentro do limite suave) a 1 (no batente duro), para <paramref name="angleDegrees"/> em valor
    /// absoluto.
    /// </summary>
    public static double SoftFraction(ArticulationSection section, double angleDegrees)
    {
        double angle = Math.Abs(angleDegrees);
        double span = section.LimitDegrees - section.SoftLimitDegrees;
        if (span <= 0) return angle >= section.LimitDegrees ? 1 : 0;
        return Math.Clamp((angle - section.SoftLimitDegrees) / span, 0, 1);
    }

    /// <summary>
    /// Amortecimento da guinada para o ângulo atual: o base da <c>[articulacao]</c> até o limite suave, crescendo até
    /// <see cref="PeakMultiplier"/>× dele no batente.
    /// </summary>
    public static double YawDamperNmsPerRad(ArticulationSection section, double angleDegrees)
    {
        double fraction = SoftFraction(section, angleDegrees);
        return section.DampingNmsPerRad * (1 + (PeakMultiplier - 1) * fraction * fraction);
    }

    /// <summary>
    /// Fração do torque do empurrador a manter (1 = inteiro, nunca menos que <see cref="MinTorqueFraction"/>) para o
    /// pior ângulo entre as juntas do articulado. Corta pelo módulo do ângulo: também reduz ao tentar desencanivetar,
    /// mas o piso garante torque suficiente para o motorista conseguir se desencavalar de propósito.
    /// </summary>
    public static double TorqueFraction(ArticulationSection section, double angleDegrees)
    {
        double fraction = SoftFraction(section, angleDegrees);
        return MinTorqueFraction + (1 - MinTorqueFraction) * (1 - fraction * fraction);
    }
}
