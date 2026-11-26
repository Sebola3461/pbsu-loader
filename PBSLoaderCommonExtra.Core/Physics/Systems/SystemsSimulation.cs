using System;

namespace PBSLoaderCommonExtra.Core.Physics.Systems;

/// <summary>Entrada de um passo dos sistemas.</summary>
/// <param name="DeltaSeconds">Duração do passo.</param>
/// <param name="EngineRunning">Motor funcionando.</param>
/// <param name="EngineRpm">Rotação do motor.</param>
/// <param name="EngineTorqueNm">Torque líquido do motor no volante.</param>
/// <param name="EngineLoad">Carga do motor, de 0 a 1.</param>
/// <param name="Throttle">Acelerador, de 0 a 1.</param>
/// <param name="SpeedKmh">Velocidade do ônibus.</param>
/// <param name="IgnitionOn">Ignição ligada (chave na posição de ligado ou de partida).</param>
/// <param name="Cranking">Motor de partida girando (chave em partida com o motor parado).</param>
public readonly record struct SystemsInput(double DeltaSeconds, bool EngineRunning, double EngineRpm, double EngineTorqueNm,
    double EngineLoad, double Throttle, double SpeedKmh, bool IgnitionOn, bool Cranking);

/// <summary>Por que o motor não pode pegar ou parou.</summary>
public enum EngineBlock
{
    /// <summary>Nada impede.</summary>
    None,

    /// <summary>Tanque vazio.</summary>
    NoFuel,

    /// <summary>Temperatura chegou ao corte e ainda não baixou.</summary>
    Overheated,

    /// <summary>Bateria sem carga para o motor de partida.</summary>
    WeakBattery,
}

/// <summary>
/// Arrefecimento, bateria e combustível do ônibus (os que o <c>fisica.toml</c> declarar). Sistema sem seção não é
/// simulado: não limita o motor e mantém os valores com que foi restaurado.
/// </summary>
public sealed class SystemsSimulation
{
    /// <summary>Densidade do diesel, em kg/L.</summary>
    public const double DieselKgPerL = 0.835;

    /// <summary>Poder calorífico do diesel, em J/kg.</summary>
    public const double DieselJPerKg = 42.8e6;

    /// <summary>Parte da energia do combustível que vai para o líquido de arrefecimento.</summary>
    public const double CoolantHeatShare = 0.33;

    /// <summary>Quanto a temperatura precisa baixar do corte para o motor voltar a pegar.</summary>
    public const double ShutdownResetC = 15;

    /// <summary>Abaixo desta fração do tanque acende a reserva.</summary>
    public const double ReserveLevel = 0.1;

    // Fluxo de ar no radiador, de 0 a 1: parado só convecção; o vento da marcha chega a 0,6 aos 60 km/h e a ventoinha
    // soma 0,85. O bloco perde calor sempre (mesmo com o termostato fechado) numa fração da troca do radiador.
    const double NaturalAirflow = 0.15, RamAirflow = 0.6, RamFullKmh = 60, FanAirflow = 0.85, BlockLossShare = 0.04;
    const double MaxDerate = 0.5;

    // Bateria por bloco de 12 V: tensão em aberto de 11,4 V (vazia) a 12,8 V (cheia), resistência interna de 6 mΩ,
    // regulador em 14,1 V; o motor de partida precisa de 7,5 V nos terminais. O alternador entrega a corrente plena a
    // partir de 1500 rpm e nada abaixo de 600 rpm.
    const double EmptyCellV = 11.4, ChargeSpanV = 1.4, InternalOhm = 0.006, RegulatorV = 14.1, CrankMinV = 7.5;
    const double AlternatorCutInRpm = 600, AlternatorFullRpm = 1500;

    // Consumo específico piora em carga parcial: bsfc = melhor × (1 + 0,6 × (1 − carga)²). Com o pé fora do
    // acelerador e o motor acima da marcha lenta, a injeção corta.
    const double PartLoadPenalty = 0.6, FuelCutThrottle = 0.02, FuelCutIdleFactor = 1.2;

    readonly CoolingSection? _cooling;
    readonly ElectricalSection? _electrical;
    readonly FuelSection? _fuel;
    readonly double _idleRpm;
    readonly double _blocks;

    /// <summary>Cria a simulação com as seções do <c>fisica.toml</c> (cada uma opcional).</summary>
    public SystemsSimulation(CoolingSection? cooling, ElectricalSection? electrical, FuelSection? fuel, double idleRpm)
    {
        _cooling = cooling;
        _electrical = electrical;
        _fuel = fuel;
        _idleRpm = idleRpm;
        _blocks = electrical is null ? 1 : electrical.NominalV / 12;
        TemperatureC = cooling?.AmbientC ?? 20;
        BatteryCharge = 1;
        FuelLevel = 1;
        BatteryVoltage = OpenCircuitVoltage();
    }

    /// <summary>Há arrefecimento simulado (a temperatura do motor sai daqui).</summary>
    public bool SimulatesCooling => _cooling is not null;

    /// <summary>Temperatura do motor, em °C.</summary>
    public double TemperatureC { get; private set; }

    /// <summary>Ventoinha ligada.</summary>
    public bool Fan { get; private set; }

    /// <summary>Acima da temperatura de alarme.</summary>
    public bool Overheated => _cooling is not null && TemperatureC >= _cooling.WarningC;

    /// <summary>O motor desligou por temperatura e ainda não esfriou o bastante.</summary>
    public bool ShutdownLatched { get; private set; }

    /// <summary>Fração do acelerador que o motor aceita (1 normal; cai acima da temperatura de redução).</summary>
    public double ThrottleFactor => _cooling is null ? 1
        : 1 - MaxDerate * Math.Clamp((TemperatureC - _cooling.DerateC) / (_cooling.ShutdownC - _cooling.DerateC), 0, 1);

    /// <summary>Carga da bateria, de 0 a 1.</summary>
    public double BatteryCharge { get; private set; }

    /// <summary>Tensão nos terminais da bateria, em V.</summary>
    public double BatteryVoltage { get; private set; }

    /// <summary>O alternador está carregando a bateria.</summary>
    public bool Charging { get; private set; }

    /// <summary>Nível do tanque, de 0 a 1.</summary>
    public double FuelLevel { get; private set; }

    /// <summary>Combustível no tanque, em litros (0 sem <c>[combustivel]</c>).</summary>
    public double FuelLiters => (_fuel?.TankL ?? 0) * FuelLevel;

    /// <summary>Consumo instantâneo, em L/h.</summary>
    public double FuelLPerH { get; private set; }

    /// <summary>Tanque na reserva.</summary>
    public bool Reserve => _fuel is not null && FuelLevel < ReserveLevel;

    /// <summary>O que impede o motor de continuar funcionando, ou <see cref="EngineBlock.None"/>.</summary>
    public EngineBlock RunBlock => _fuel is not null && FuelLevel <= 0 ? EngineBlock.NoFuel
        : ShutdownLatched ? EngineBlock.Overheated : EngineBlock.None;

    /// <summary>O que impede a partida, ou <see cref="EngineBlock.None"/>.</summary>
    public EngineBlock StartBlock => RunBlock != EngineBlock.None ? RunBlock
        : _electrical is not null && OpenCircuitVoltage() - _electrical.StarterA * InternalOhm * _blocks < CrankMinV * _blocks
            ? EngineBlock.WeakBattery : EngineBlock.None;

    /// <summary>Volta ao estado salvo (valores fora de faixa são limitados).</summary>
    public void Restore(double temperatureC, double batteryCharge, double fuelLevel)
    {
        if (double.IsFinite(temperatureC)) TemperatureC = temperatureC;
        if (double.IsFinite(batteryCharge)) BatteryCharge = Math.Clamp(batteryCharge, 0, 1);
        if (double.IsFinite(fuelLevel)) FuelLevel = Math.Clamp(fuelLevel, 0, 1);
        ShutdownLatched = _cooling is not null && TemperatureC >= _cooling.ShutdownC;
        BatteryVoltage = OpenCircuitVoltage();
    }

    /// <summary>Avança um passo; passo inválido não muda nada.</summary>
    public void Step(in SystemsInput input)
    {
        if (!(input.DeltaSeconds > 0) || !double.IsFinite(input.DeltaSeconds)) return;
        double fuelKgPerS = StepFuel(input);
        StepCooling(input, fuelKgPerS);
        StepElectrical(input);
    }

    double StepFuel(in SystemsInput input)
    {
        if (!input.EngineRunning)
        {
            FuelLPerH = 0;
            return 0;
        }

        double rpm = Finite(input.EngineRpm);
        double power = Math.Max(0, Finite(input.EngineTorqueNm)) * rpm * Math.PI / 30;
        double load = Math.Clamp(Finite(input.EngineLoad), 0, 1);
        double bestGPerKwh = _fuel?.BestGPerKwh ?? 205;
        double idleKgPerS = (_fuel?.IdleLPerH ?? 2.5) * DieselKgPerL / 3600;
        double kgPerS = Math.Max(idleKgPerS, power * bestGPerKwh * (1 + PartLoadPenalty * (1 - load) * (1 - load)) / 3.6e9);
        if (Finite(input.Throttle) < FuelCutThrottle && rpm > _idleRpm * FuelCutIdleFactor) kgPerS = 0;

        FuelLPerH = kgPerS / DieselKgPerL * 3600;
        if (_fuel is not null)
            FuelLevel = Math.Max(0, FuelLevel - kgPerS / DieselKgPerL * input.DeltaSeconds / _fuel.TankL);
        return kgPerS;
    }

    void StepCooling(in SystemsInput input, double fuelKgPerS)
    {
        if (_cooling is not { } c) return;
        double heat = fuelKgPerS * DieselJPerKg * CoolantHeatShare;
        if (TemperatureC >= c.FanOnC) Fan = true;
        else if (TemperatureC <= c.FanOffC) Fan = false;
        Fan &= input.EngineRunning;

        double rise = TemperatureC - c.AmbientC;
        double thermostat = input.EngineRunning ? Math.Clamp((TemperatureC - c.ThermostatOpenC) / (c.ThermostatFullC - c.ThermostatOpenC), 0, 1) : 0;
        double airflow = Math.Min(1, NaturalAirflow + RamAirflow * Math.Clamp(Math.Abs(Finite(input.SpeedKmh)) / RamFullKmh, 0, 1) + (Fan ? FanAirflow : 0));
        double removed = c.RadiatorWPerC * rise * (thermostat * airflow + BlockLossShare);
        TemperatureC += (heat - removed) * input.DeltaSeconds / c.ThermalMassJPerC;

        if (TemperatureC >= c.ShutdownC) ShutdownLatched = true;
        else if (TemperatureC < c.ShutdownC - ShutdownResetC) ShutdownLatched = false;
    }

    void StepElectrical(in SystemsInput input)
    {
        if (_electrical is not { } e) return;
        double resistance = InternalOhm * _blocks;
        double open = OpenCircuitVoltage();
        double available = input.EngineRunning
            ? e.AlternatorA * Math.Clamp((Finite(input.EngineRpm) - AlternatorCutInRpm) / (AlternatorFullRpm - AlternatorCutInRpm), 0, 1) : 0;
        double loads = (input.IgnitionOn ? e.BaseLoadA : 0) + (input.Cranking ? e.StarterA : 0);
        double net = available - loads;
        double current = net >= 0 ? Math.Min(net, Math.Max(0, (RegulatorV * _blocks - open) / resistance)) : net;

        Charging = current > 0;
        BatteryVoltage = open + current * resistance;
        BatteryCharge = Math.Clamp(BatteryCharge + current * input.DeltaSeconds / 3600 / e.BatteryAh, 0, 1);
    }

    double OpenCircuitVoltage() => (EmptyCellV + ChargeSpanV * BatteryCharge) * _blocks;

    static double Finite(double value) => double.IsFinite(value) ? value : 0;
}
