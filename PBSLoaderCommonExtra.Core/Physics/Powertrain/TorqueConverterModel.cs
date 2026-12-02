using System;

namespace PBSLoaderCommonExtra.Core.Physics.Powertrain;

/// <summary>
/// Conversor de torque. A bomba absorve <c>K·(ωb² − ωt²)</c>: com a turbina parada é o torque de estol, com as duas na
/// mesma rotação é zero e, com a turbina mais rápida (ônibus empurrando), vira freio. A turbina recebe o torque da
/// bomba multiplicado, de <c>multiplicacao_estol</c> com a turbina parada até 1 no ponto de acoplamento.
/// </summary>
public sealed class TorqueConverterModel
{
    readonly ConverterSection _converter;

    /// <summary>Cria o conversor; <paramref name="engine"/> dá o torque no rpm de estol para calibrar a capacidade.</summary>
    public TorqueConverterModel(ConverterSection converter, EngineModel engine)
    {
        _converter = converter;
        double stallW = converter.StallRpm * RpmToRadPerSec;
        Capacity = engine.FullLoadTorque(converter.StallRpm) / (stallW * stallW);
    }

    /// <summary>rpm → rad/s.</summary>
    public const double RpmToRadPerSec = Math.PI / 30;

    /// <summary>Constante K da bomba, em N·m/(rad/s)².</summary>
    public double Capacity { get; }

    /// <summary>Marcha a partir da qual a trava pode fechar.</summary>
    public int LockFromGear => _converter.LockFromGear;

    /// <summary>Razão turbina/bomba em que a multiplicação chega a 1.</summary>
    public double CouplingSpeedRatio => _converter.CouplingSpeedRatio;

    /// <summary>Torque absorvido pela bomba (lado do motor).</summary>
    public double PumpTorque(double pumpW, double turbineW) =>
        Capacity * (pumpW * Math.Abs(pumpW) - turbineW * Math.Abs(turbineW));

    /// <summary>Multiplicação de torque para a razão de rotação <paramref name="speedRatio"/>.</summary>
    public double TorqueRatio(double speedRatio)
    {
        if (speedRatio >= CouplingSpeedRatio) return 1;
        double t = Math.Max(speedRatio, 0) / CouplingSpeedRatio;
        return _converter.StallTorqueRatio + (1 - _converter.StallTorqueRatio) * t;
    }

    /// <summary>Torque entregue pela turbina; em freio (bomba negativa) não há multiplicação.</summary>
    public double TurbineTorque(double pumpW, double turbineW)
    {
        double pump = PumpTorque(pumpW, turbineW);
        if (pump <= 0) return pump;
        double ratio = pumpW > 1e-6 ? turbineW / pumpW : 0;
        return pump * TorqueRatio(ratio);
    }
}
