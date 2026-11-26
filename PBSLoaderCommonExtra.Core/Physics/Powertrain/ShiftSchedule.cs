using System;

namespace PBSLoaderCommonExtra.Core.Physics.Powertrain;

/// <summary>
/// Escolha de marcha do automático. A subida de cada marcha acontece numa velocidade entre a "leve" e a "a fundo",
/// conforme o acelerador; a descida, na subida da marcha de baixo vezes a histerese. Kickdown reduz uma marcha com o
/// acelerador no fim do curso.
/// </summary>
public sealed class ShiftSchedule
{
    /// <summary>Acelerador acima do qual o kickdown vale.</summary>
    public const double KickdownThrottle = 0.95;

    /// <summary>
    /// O kickdown reduz quando a velocidade está abaixo desta fração da subida "a fundo" da marcha de baixo, para a
    /// marcha reduzida ainda ter rotação para subir.
    /// </summary>
    public const double KickdownMargin = 0.95;

    readonly AutomaticShift _shift;

    /// <summary>Cria a tabela de trocas; <paramref name="gears"/> é o número de marchas à frente.</summary>
    public ShiftSchedule(AutomaticShift shift, int gears)
    {
        _shift = shift;
        Gears = gears;
    }

    /// <summary>Número de marchas à frente.</summary>
    public int Gears { get; }

    /// <summary>Velocidade em que a marcha <paramref name="gear"/> (1 = primeira) sobe para a próxima.</summary>
    public double UpshiftKmh(int gear, double throttle)
    {
        double t = Math.Clamp(throttle, 0, 1);
        double light = _shift.UpshiftLightKmh[gear - 1];
        return light + (_shift.UpshiftFullKmh[gear - 1] - light) * t;
    }

    /// <summary>Velocidade abaixo da qual a marcha <paramref name="gear"/> desce para a anterior.</summary>
    public double DownshiftKmh(int gear, double throttle) => UpshiftKmh(gear - 1, throttle) * _shift.DownshiftFactor;

    /// <summary>
    /// Marcha desejada a partir de <paramref name="current"/>, uma de cada vez. <paramref name="maxGear"/> limita
    /// o seletor (L segura nas mais baixas).
    /// </summary>
    public int Target(int current, double speedKmh, double throttle, int maxGear)
    {
        int limit = Math.Clamp(maxGear, 1, Gears);
        double speed = Math.Abs(speedKmh);
        bool lowerFits = current > 1 && speed < UpshiftKmh(current - 1, 1) * KickdownMargin;
        if (current > limit) return lowerFits ? current - 1 : current;
        if (current < limit && speed > UpshiftKmh(current, throttle)) return current + 1;
        if (current > 1 && speed < DownshiftKmh(current, throttle)) return current - 1;
        if (lowerFits && _shift.Kickdown && throttle >= KickdownThrottle) return current - 1;
        return current;
    }

    /// <summary>
    /// Marcha para engatar o drive com o ônibus já andando: a mais alta cuja subida com acelerador leve ainda está
    /// abaixo da velocidade, limitada a <paramref name="maxGear"/>.
    /// </summary>
    public int GearForSpeed(double speedKmh, int maxGear)
    {
        int limit = Math.Clamp(maxGear, 1, Gears);
        int gear = 1;
        while (gear < limit && Math.Abs(speedKmh) > UpshiftKmh(gear, 0)) gear++;
        return gear;
    }

    /// <summary>Tempo da troca, em segundos.</summary>
    public double ShiftSeconds => _shift.ShiftSeconds;
}
