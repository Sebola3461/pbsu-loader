using System.Collections.Generic;

namespace PBSLoaderCommonExtra.Core.State;

/// <summary>Tipo de um valor do ônibus.</summary>
public enum ValueKind
{
    /// <summary>Sim ou não (guardado como 1 ou 0).</summary>
    Flag,

    /// <summary>Número.</summary>
    Number,
}

/// <summary>De onde o valor vem.</summary>
public enum ValueOrigin
{
    /// <summary>Lido do jogo a cada quadro; só leitura.</summary>
    Game,

    /// <summary>Simulado pelo Extra.</summary>
    Extra,

    /// <summary>Declarado pelo criador no <c>pacote.toml</c>.</summary>
    Package,
}

/// <summary>Um estado ou parâmetro do ônibus.</summary>
/// <param name="Name">Nome com pontos, como <c>motor.temperatura_c</c>.</param>
/// <param name="Kind">Tipo.</param>
/// <param name="Origin">Origem.</param>
/// <param name="Unit">Unidade para exibição; vazia em estados.</param>
/// <param name="Initial">Valor inicial (1 ou 0 em estados).</param>
/// <param name="Minimum">Menor valor aceito.</param>
/// <param name="Maximum">Maior valor aceito.</param>
/// <param name="Persist">Sobrevive entre sessões.</param>
public sealed record ValueDefinition(
    string Name,
    ValueKind Kind,
    ValueOrigin Origin,
    string Unit,
    double Initial,
    double Minimum,
    double Maximum,
    bool Persist)
{
    /// <summary>Estado sim/não.</summary>
    public static ValueDefinition Flag(string name, ValueOrigin origin, bool initial = false, bool persist = false) =>
        new(name, ValueKind.Flag, origin, "", initial ? 1 : 0, 0, 1, persist);

    /// <summary>Parâmetro numérico.</summary>
    public static ValueDefinition Number(string name, ValueOrigin origin, string unit, double initial = 0,
        double minimum = double.NegativeInfinity, double maximum = double.PositiveInfinity, bool persist = false) =>
        new(name, ValueKind.Number, origin, unit, initial, minimum, maximum, persist);
}

/// <summary>Valores que o Extra fornece em todo ônibus. O criador não pode redeclarar esses nomes.</summary>
public static class BuiltInValues
{
    /// <summary>Prefixo dos valores lidos do jogo.</summary>
    public const string GamePrefix = "jogo.";

    /// <summary>Quilometragem total do ônibus.</summary>
    public const string Odometer = "onibus.odometro_km";

    /// <summary>Temperatura do motor.</summary>
    public const string EngineTemperature = "motor.temperatura_c";

    /// <summary>Ventoinha do radiador ligada.</summary>
    public const string Fan = "motor.ventoinha";

    /// <summary>Motor acima da temperatura de alarme.</summary>
    public const string Overheated = "motor.superaquecido";

    /// <summary>Tensão da bateria, em V.</summary>
    public const string BatteryVoltage = "eletrica.tensao_v";

    /// <summary>Carga da bateria, de 0 a 1.</summary>
    public const string BatteryCharge = "eletrica.carga";

    /// <summary>Alternador carregando a bateria.</summary>
    public const string Charging = "eletrica.carregando";

    /// <summary>Nível do tanque, de 0 a 1.</summary>
    public const string FuelLevel = "combustivel.nivel";

    /// <summary>Combustível no tanque, em litros.</summary>
    public const string FuelLiters = "combustivel.litros";

    /// <summary>Consumo instantâneo, em L/h.</summary>
    public const string FuelConsumption = "combustivel.consumo_l_h";

    /// <summary>Tanque na reserva.</summary>
    public const string FuelReserve = "combustivel.reserva";

    /// <summary>Velocidade lida do jogo.</summary>
    public const string GameSpeed = "jogo.velocidade_kmh";

    /// <summary>Acelerador lido do jogo, de 0 a 1.</summary>
    public const string GameThrottle = "jogo.acelerador";

    /// <summary>Motor ligado, lido do jogo.</summary>
    public const string GameEngine = "jogo.motor";

    /// <summary>Valores do jogo, lidos da Utils.</summary>
    public static IReadOnlyList<ValueDefinition> Game { get; } = new[]
    {
        ValueDefinition.Number(GameSpeed, ValueOrigin.Game, "km/h"),
        ValueDefinition.Number("jogo.rpm", ValueOrigin.Game, "rpm"),
        ValueDefinition.Number("jogo.marcha", ValueOrigin.Game, ""),
        ValueDefinition.Number(GameThrottle, ValueOrigin.Game, "", 0, 0, 1),
        ValueDefinition.Number("jogo.freio", ValueOrigin.Game, "", 0, 0, 1),
        ValueDefinition.Flag("jogo.eletrica", ValueOrigin.Game),
        ValueDefinition.Flag(GameEngine, ValueOrigin.Game),
        ValueDefinition.Flag("jogo.freio_de_mao", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.portas_abertas", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.farol", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.farol_alto", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.seta_esquerda", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.seta_direita", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.pisca_aceso", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.re", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.parada_solicitada", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.luz_interna_1", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.luz_interna_2", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.luz_interna_3", ValueOrigin.Game),
        ValueDefinition.Number("ar.pressao_bar", ValueOrigin.Game, "bar", 0, 0, 15),
        ValueDefinition.Flag("ar.alarme", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.porta_d1", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.porta_d2", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.porta_d3", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.porta_d4", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.porta_d5", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.porta_d6", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.porta_e1", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.porta_e2", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.porta_e3", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.porta_e4", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.porta_e5", ValueOrigin.Game),
        ValueDefinition.Flag("jogo.porta_e6", ValueOrigin.Game),
        ValueDefinition.Number("jogo.limpadores", ValueOrigin.Game, "", 0, 0, 2),
        ValueDefinition.Number("clima.chuva", ValueOrigin.Game, "", 0, 0, 1),
        ValueDefinition.Number("clima.molhado", ValueOrigin.Game, "", 0, 0, 1),
    };

    /// <summary>Valores simulados pelo Extra.</summary>
    public static IReadOnlyList<ValueDefinition> Extra { get; } = new[]
    {
        ValueDefinition.Number(Odometer, ValueOrigin.Extra, "km", 0, 0, double.PositiveInfinity, persist: true),
        ValueDefinition.Number(EngineTemperature, ValueOrigin.Extra, "°C", 20, -40, 150, persist: true),
        ValueDefinition.Flag(Fan, ValueOrigin.Extra),
        ValueDefinition.Flag(Overheated, ValueOrigin.Extra),
        ValueDefinition.Number(BatteryVoltage, ValueOrigin.Extra, "V", 0, 0, 40),
        ValueDefinition.Number(BatteryCharge, ValueOrigin.Extra, "", 1, 0, 1, persist: true),
        ValueDefinition.Flag(Charging, ValueOrigin.Extra),
        ValueDefinition.Number(FuelLevel, ValueOrigin.Extra, "", 1, 0, 1, persist: true),
        ValueDefinition.Number(FuelLiters, ValueOrigin.Extra, "L", 0, 0, double.PositiveInfinity),
        ValueDefinition.Number(FuelConsumption, ValueOrigin.Extra, "L/h", 0, 0, double.PositiveInfinity),
        ValueDefinition.Flag(FuelReserve, ValueOrigin.Extra),
    };
}
