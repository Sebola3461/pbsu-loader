using System;
using System.Collections.Generic;

namespace PBSLoaderCommonExtra.Core.Physics.Powertrain;

/// <summary>Torque do motor pela tabela do criador, com regulador de marcha lenta e de corte.</summary>
public sealed class EngineModel
{
    /// <summary>Faixa acima do corte em que o regulador leva o torque a zero.</summary>
    public const double GovernorBandRpm = 100;

    /// <summary>Rotação abaixo da marcha lenta em que o regulador chega ao máximo de acelerador.</summary>
    public const double IdleBandRpm = 200;

    /// <summary>Acelerador máximo que o regulador de marcha lenta usa.</summary>
    public const double MaxIdleThrottle = 0.4;

    readonly EngineSection _engine;

    /// <summary>Cria o modelo a partir da seção <c>[motor]</c>.</summary>
    public EngineModel(EngineSection engine) => _engine = engine;

    /// <summary>Marcha lenta.</summary>
    public double IdleRpm => _engine.IdleRpm;

    /// <summary>Rotação de corte.</summary>
    public double CutoffRpm => _engine.CutoffRpm;

    /// <summary>Inércia, em kg·m².</summary>
    public double InertiaKgm2 => _engine.InertiaKgm2;

    /// <summary>Torque a plena carga na rotação <paramref name="rpm"/>.</summary>
    public double FullLoadTorque(double rpm) => Interpolate(_engine.Torque, rpm);

    /// <summary>Atrito com o acelerador solto (freio motor) na rotação <paramref name="rpm"/>.</summary>
    public double FrictionTorque(double rpm) => Interpolate(_engine.EngineBrake, rpm);

    /// <summary>
    /// Acelerador que chega ao motor: o do motorista, mais o que o regulador põe para segurar a marcha lenta, menos o que
    /// ele tira acima do corte. Motor desligado não tem acelerador.
    /// </summary>
    public double EffectiveThrottle(double rpm, double throttle, bool running)
    {
        if (!running) return 0;
        double idle = Math.Clamp((IdleRpm - rpm) / IdleBandRpm + 0.25, 0, 1) * MaxIdleThrottle;
        double driver = Math.Clamp(throttle, 0, 1);
        double governor = Math.Clamp((CutoffRpm + GovernorBandRpm - rpm) / GovernorBandRpm, 0, 1);
        return Math.Max(driver, idle) * governor;
    }

    /// <summary>Torque líquido no volante: plena carga × acelerador menos o atrito proporcional ao que falta de acelerador.</summary>
    public double NetTorque(double rpm, double effectiveThrottle)
    {
        double absRpm = Math.Abs(rpm);
        double drive = FullLoadTorque(absRpm) * effectiveThrottle;
        double friction = FrictionTorque(absRpm) * (1 - effectiveThrottle);
        return drive - friction * Math.Sign(rpm);
    }

    /// <summary>Interpolação linear da curva, presa nas pontas.</summary>
    public static double Interpolate(IReadOnlyList<CurvePoint> curve, double rpm)
    {
        if (rpm <= curve[0].Rpm) return curve[0].Nm;
        for (int i = 1; i < curve.Count; i++)
        {
            if (rpm > curve[i].Rpm) continue;
            double t = (rpm - curve[i - 1].Rpm) / (curve[i].Rpm - curve[i - 1].Rpm);
            return curve[i - 1].Nm + (curve[i].Nm - curve[i - 1].Nm) * t;
        }

        return curve[^1].Nm;
    }
}
