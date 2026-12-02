namespace PBSLoaderCommonExtra.Core.Physics.Systems;

/// <summary>Seção <c>[arrefecimento]</c>. Temperaturas em °C.</summary>
/// <param name="ThermostatOpenC">Termostato começa a abrir.</param>
/// <param name="ThermostatFullC">Termostato totalmente aberto.</param>
/// <param name="FanOnC">Ventoinha liga.</param>
/// <param name="FanOffC">Ventoinha desliga (abaixo de <paramref name="FanOnC"/>).</param>
/// <param name="RadiatorWPerC">Troca do radiador com fluxo de ar pleno, em W/°C.</param>
/// <param name="ThermalMassJPerC">Calor para subir 1 °C o motor com o líquido, em J/°C.</param>
/// <param name="WarningC">Alarme de temperatura.</param>
/// <param name="DerateC">O motor começa a perder força.</param>
/// <param name="ShutdownC">O motor desliga para se proteger.</param>
/// <param name="AmbientC">Temperatura do ar.</param>
public sealed record CoolingSection(double ThermostatOpenC, double ThermostatFullC, double FanOnC, double FanOffC,
    double RadiatorWPerC, double ThermalMassJPerC, double WarningC, double DerateC, double ShutdownC, double AmbientC);

/// <summary>Seção <c>[eletrico]</c>.</summary>
/// <param name="NominalV">Tensão nominal do sistema (12 ou 24 V).</param>
/// <param name="BatteryAh">Capacidade da bateria, em Ah.</param>
/// <param name="AlternatorA">Corrente máxima do alternador, em A.</param>
/// <param name="BaseLoadA">Consumo com a ignição ligada, em A.</param>
/// <param name="StarterA">Corrente do motor de partida, em A.</param>
public sealed record ElectricalSection(double NominalV, double BatteryAh, double AlternatorA, double BaseLoadA, double StarterA);

/// <summary>Seção <c>[combustivel]</c>.</summary>
/// <param name="TankL">Capacidade do tanque, em litros.</param>
/// <param name="BestGPerKwh">Consumo específico no melhor ponto do motor, em g/kWh.</param>
/// <param name="IdleLPerH">Consumo em marcha lenta, em L/h.</param>
public sealed record FuelSection(double TankL, double BestGPerKwh, double IdleLPerH);

/// <summary>
/// Seção <c>[ar]</c>: ajusta o compressor e o reservatório de ar comprimido (Utils) para este ônibus. Útil num
/// articulado, onde a suspensão a ar de cada parte consome do mesmo reservatório e o compressor único do jogo pode
/// não entregar o suficiente; o dono do mod decide o quanto, em vez do Extra chutar um valor automático.
/// </summary>
/// <param name="CompressorFactor">Multiplica a vazão do compressor (1 = o mesmo de um ônibus comum).</param>
/// <param name="ReservoirFactor">Multiplica o volume do reservatório (1 = o mesmo de um ônibus comum).</param>
public sealed record AirSection(double CompressorFactor, double ReservoirFactor);
