using System;
namespace PBSLoaderCommonExtra.Core.Physics.Powertrain;

/// <summary>Conversões entre o que o jogo e o VPP usam e o que o trem de força do Extra espera.</summary>
public static class VppBridge
{
    /// <summary>Escala dos valores inteiros do <c>DataBus</c> do VPP para pedais (0..10000).</summary>
    public const double PedalScale = 10000;

    /// <summary>Escala dos valores inteiros do <c>DataBus</c> do VPP para grandezas físicas (×1000).</summary>
    public const double ValueScale = 1000;

    /// <summary>
    /// Seletor a partir do <c>AutomaticGear</c> do canal de entrada (M=0, P=1, R=2, N=3, D=4, L=5). O modo manual do
    /// automático (M) roda como D: a troca sequencial fica para depois.
    /// </summary>
    public static GearSelector SelectorFromVpp(int automaticGear) => automaticGear switch
    {
        0 or 4 => GearSelector.Drive,
        1 => GearSelector.Park,
        2 => GearSelector.Reverse,
        5 => GearSelector.Low,
        _ => GearSelector.Neutral,
    };

    /// <summary>
    /// Relação efetiva entre a entrada do diferencial ligada ao <c>DirectDrive</c> e as rodas, a partir da inércia das
    /// rodas de um eixo (<paramref name="axleWheelInertia"/> = I_esq + I_dir) e da inércia que o diferencial apresenta
    /// na entrada (<paramref name="shaftInertia"/> = I_eixo ÷ G²). No articulado empurrador (<c>twoDrivenAxlesConfig=1</c>)
    /// há um <c>TorqueSplitter</c> que liga um diferencial ao eixo 1 (inexistente no reboque de 1 eixo) e outro ao eixo
    /// 0, o que divide o torque na roda por mais 2 (G efetivo = 2 × <c>gearRatio</c>).
    /// </summary>
    public static double EffectiveDifferentialRatio(double axleWheelInertia, double shaftInertia, double fallbackRatio) =>
        axleWheelInertia > 0 && shaftInertia > 1e-6 ? Math.Sqrt(axleWheelInertia / shaftInertia) : fallbackRatio;

    /// <summary>
    /// Rotação que o trem de força vê, a partir da rotação de entrada do diferencial do VPP. O diferencial do VPP fica
    /// com a relação da casca; a do <c>fisica.toml</c> entra pela conversão.
    /// </summary>
    public static double ModelShaft(double vppShaftRadPerSec, double modelFinalDrive, double vppFinalDrive) =>
        vppShaftRadPerSec * modelFinalDrive / vppFinalDrive;

    /// <summary>Teto usado no <c>DirectDrive</c> quando não há limite (neutro).</summary>
    public const double UnlimitedRpm = 100000;

    /// <summary>
    /// Teto de rotação do <c>DirectDrive</c>, em rpm do lado do VPP, a partir do teto do trem de força
    /// (<see cref="PowertrainOutput.MaxShaftRadPerSec"/>).
    /// </summary>
    public static double VppMaxRpm(double modelMaxShaftRadPerSec, double modelFinalDrive, double vppFinalDrive)
    {
        if (!double.IsFinite(modelMaxShaftRadPerSec) || modelMaxShaftRadPerSec <= 0) return UnlimitedRpm;
        double vppRadPerSec = modelMaxShaftRadPerSec * vppFinalDrive / modelFinalDrive;
        return Math.Min(UnlimitedRpm, vppRadPerSec / TorqueConverterModel.RpmToRadPerSec);
    }

    /// <summary>Inércia da transmissão do VPP vista pelo trem de força (a energia se conserva pela troca de relação).</summary>
    public static double ModelInertia(double vppInertia, double modelFinalDrive, double vppFinalDrive)
    {
        double k = modelFinalDrive / vppFinalDrive;
        return vppInertia / (k * k);
    }

    /// <summary>Folga, em m/s, entre a velocidade da roda e a do ônibus para ainda contar como pneu agarrando.</summary>
    public const double GripToleranceMs = 0.5;

    /// <summary>
    /// Inércia efetiva na entrada do diferencial do VPP. O VPP só informa a das rodas e do diferencial; com o pneu
    /// agarrando, a massa do ônibus também gira junto (m·r² ÷ relação²). Patinando, ela não conta.
    /// </summary>
    public static double EffectiveVppInertia(double shaftInertia, double massKg, double wheelRadiusM, double vppFinalDrive,
        double vppShaftRadPerSec, double vehicleSpeedMs)
    {
        if (!(vppFinalDrive > 0) || !(wheelRadiusM > 0) || !(massKg > 0)) return shaftInertia;
        double wheelSpeedMs = vppShaftRadPerSec / vppFinalDrive * wheelRadiusM;
        double tolerance = Math.Max(GripToleranceMs, 0.15 * Math.Abs(vehicleSpeedMs));
        bool gripping = Math.Abs(wheelSpeedMs - vehicleSpeedMs) <= tolerance;
        return gripping ? shaftInertia + massKg * wheelRadiusM * wheelRadiusM / (vppFinalDrive * vppFinalDrive) : shaftInertia;
    }

    /// <summary>Torque a entregar ao VPP para que a roda receba o mesmo que receberia com a relação do <c>fisica.toml</c>.</summary>
    public static double VppTorque(double modelTorqueNm, double modelFinalDrive, double vppFinalDrive) =>
        modelTorqueNm * modelFinalDrive / vppFinalDrive;

    /// <summary>
    /// Estado do motor a partir da chave do canal de entrada, como o motor do VPP faz: −1 desligada, 0 ligada (mantém o
    /// motor como estava, a menos que ele tenha morrido), 1 ou mais dando partida.
    /// </summary>
    public static bool EngineOn(bool wasOn, int key, bool stalled) => key switch
    {
        < 0 => false,
        >= 1 => true,
        _ => wasOn && !stalled,
    };

    /// <summary>Valor de pedal do <c>DataBus</c> (0..10000) como fração de 0 a 1.</summary>
    public static double Pedal(int raw) => raw / PedalScale;

    /// <summary>Grandeza física como inteiro do <c>DataBus</c> (×1000), presa ao alcance de <see cref="int"/>.</summary>
    public static int ToDataBus(double value)
    {
        double scaled = value * ValueScale;
        if (!double.IsFinite(scaled)) return 0;
        if (scaled >= int.MaxValue) return int.MaxValue;
        if (scaled <= int.MinValue) return int.MinValue;
        return (int)scaled;
    }
}
