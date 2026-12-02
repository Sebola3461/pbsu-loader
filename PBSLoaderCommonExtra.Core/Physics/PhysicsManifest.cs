using System.Collections.Generic;

namespace PBSLoaderCommonExtra.Core.Physics;

/// <summary>Um ponto de uma curva por rotação.</summary>
/// <param name="Rpm">Rotação do motor.</param>
/// <param name="Nm">Torque, em N·m.</param>
public readonly record struct CurvePoint(double Rpm, double Nm);

/// <summary>Tipo de câmbio.</summary>
public enum GearboxType
{
    /// <summary>Manual, com embreagem.</summary>
    Manual,

    /// <summary>Automático, com conversor de torque.</summary>
    Automatic,
}

/// <summary>Seção <c>[motor]</c>.</summary>
/// <param name="IdleRpm">Marcha lenta.</param>
/// <param name="CutoffRpm">Rotação de corte (o regulador tira o torque acima dela).</param>
/// <param name="InertiaKgm2">Inércia do motor e do volante, em kg·m².</param>
/// <param name="Torque">Torque a plena carga, por rotação crescente, cobrindo da marcha lenta ao corte.</param>
/// <param name="EngineBrake">Atrito com o acelerador solto (freio motor), por rotação crescente.</param>
public sealed record EngineSection(double IdleRpm, double CutoffRpm, double InertiaKgm2, IReadOnlyList<CurvePoint> Torque,
    IReadOnlyList<CurvePoint> EngineBrake);

/// <summary>Seção <c>[cambio]</c>.</summary>
/// <param name="Type">Tipo.</param>
/// <param name="Ratios">Relações das marchas à frente, da 1ª em diante (decrescentes).</param>
/// <param name="ReverseRatio">Relação da ré (positiva).</param>
/// <param name="Shift">Regras de troca do automático; null no manual.</param>
public sealed record GearboxSection(GearboxType Type, IReadOnlyList<double> Ratios, double ReverseRatio, AutomaticShift? Shift);

/// <summary>Quando o câmbio automático troca de marcha.</summary>
/// <param name="ShiftSeconds">Tempo da troca, sem torque nas rodas.</param>
/// <param name="UpshiftLightKmh">Velocidade de subida de cada marcha com o acelerador leve (uma por troca).</param>
/// <param name="UpshiftFullKmh">Velocidade de subida com o acelerador a fundo.</param>
/// <param name="DownshiftFactor">A descida acontece em subida × fator (histerese, de 0 a 1).</param>
/// <param name="Kickdown">Acelerador a fundo reduz a marcha.</param>
public sealed record AutomaticShift(double ShiftSeconds, IReadOnlyList<double> UpshiftLightKmh, IReadOnlyList<double> UpshiftFullKmh,
    double DownshiftFactor, bool Kickdown);

/// <summary>Seção <c>[conversor]</c> (câmbio automático).</summary>
/// <param name="StallTorqueRatio">Multiplicação de torque com a turbina parada.</param>
/// <param name="StallRpm">Rotação do motor com a turbina parada e o acelerador a fundo.</param>
/// <param name="CouplingSpeedRatio">Razão turbina/bomba em que a multiplicação chega a 1.</param>
/// <param name="LockFromGear">Marcha a partir da qual a embreagem de trava pode fechar (1 = primeira).</param>
public sealed record ConverterSection(double StallTorqueRatio, double StallRpm, double CouplingSpeedRatio, int LockFromGear);

/// <summary>Seção <c>[embreagem]</c> (câmbio manual).</summary>
/// <param name="MaxTorqueNm">Torque que a embreagem fechada transmite antes de patinar.</param>
public sealed record ClutchSection(double MaxTorqueNm);

/// <summary>Seção <c>[retarder]</c>.</summary>
/// <param name="Levels">Número de níveis.</param>
/// <param name="MaxTorqueNm">Torque de frenagem no nível máximo, na saída do câmbio.</param>
public sealed record RetarderSection(int Levels, double MaxTorqueNm);

/// <summary>Seção <c>[freios]</c>, aplicada ao freio do VPP.</summary>
/// <param name="MaxTorqueNm">Torque máximo do freio de serviço, por roda; null mantém o do jogo.</param>
/// <param name="ParkingTorqueNm">Torque do freio de estacionamento; null mantém o do jogo.</param>
public sealed record BrakesSection(double? MaxTorqueNm, double? ParkingTorqueNm);

/// <summary>O <c>fisica.toml</c> de um ônibus Extra, já validado.</summary>
/// <param name="Format">Versão do formato.</param>
/// <param name="Engine">Motor.</param>
/// <param name="Gearbox">Câmbio.</param>
/// <param name="Converter">Conversor; só no automático.</param>
/// <param name="Clutch">Embreagem; só no manual.</param>
/// <param name="Retarder">Retarder, se houver.</param>
/// <param name="FinalDriveRatio">Relação do diferencial.</param>
/// <param name="Brakes">Ajustes de freio, se houver.</param>
/// <param name="Suspension">Suspensão, se houver; sem ela fica a do jogo.</param>
/// <param name="Articulation">Ajustes das juntas do articulado, se houver.</param>
/// <param name="Cooling">Arrefecimento, se houver; sem ele a temperatura segue o modelo simples do estado.</param>
/// <param name="Electrical">Bateria e alternador, se houver.</param>
/// <param name="Fuel">Tanque e consumo, se houver.</param>
/// <param name="Air">Compressor e reservatório de ar, se houver; sem ela fica o de um ônibus comum.</param>
public sealed record PhysicsManifest(int Format, EngineSection Engine, GearboxSection Gearbox, ConverterSection? Converter,
    ClutchSection? Clutch, RetarderSection? Retarder, double FinalDriveRatio, BrakesSection? Brakes,
    Suspension.SuspensionSection? Suspension = null, Suspension.ArticulationSection? Articulation = null,
    Systems.CoolingSection? Cooling = null, Systems.ElectricalSection? Electrical = null, Systems.FuelSection? Fuel = null,
    Systems.AirSection? Air = null);
