using System;

namespace PBSLoaderCommonExtra.Core.State.Simulation;

/// <summary>Avança os valores simulados pelo Extra (odômetro e temperatura) a partir dos valores do jogo.</summary>
public sealed class BusSimulation
{
    /// <summary>
    /// Maior passo de jogo aceito. Um quadro travado (carga, depuração) não pode somar distância a uma velocidade lida
    /// antes da trava.
    /// </summary>
    public const double MaxStepSeconds = 1.0;

    readonly StateRegistry _registry;
    readonly TemperatureModel _temperature;
    readonly int _speed;
    readonly int _throttle;
    readonly int _engine;
    readonly int _odometer;
    readonly int _engineTemperature;

    /// <summary>Liga a simulação a <paramref name="registry"/>; os índices são resolvidos uma vez aqui.</summary>
    /// <exception cref="ArgumentException">O registro não tem um dos valores embutidos que a simulação usa.</exception>
    public BusSimulation(StateRegistry registry, TemperatureModel? temperature = null)
    {
        _registry = registry;
        _temperature = temperature ?? TemperatureModel.Default;
        _speed = Require(registry, BuiltInValues.GameSpeed);
        _throttle = Require(registry, BuiltInValues.GameThrottle);
        _engine = Require(registry, BuiltInValues.GameEngine);
        _odometer = Require(registry, BuiltInValues.Odometer);
        _engineTemperature = Require(registry, BuiltInValues.EngineTemperature);
    }

    /// <summary>
    /// A temperatura do motor sai deste modelo simples; desligado quando o arrefecimento do <c>fisica.toml</c> assume.
    /// </summary>
    public bool SimulatesEngineTemperature { get; set; } = true;

    /// <summary>Passo de jogo: chamar a cada quadro com o tempo do quadro, depois de copiar os valores do jogo.</summary>
    public void Step(double deltaSeconds)
    {
        double step = Math.Min(deltaSeconds, MaxStepSeconds);
        _registry.Set(_odometer, OdometerModel.Advance(_registry.Get(_odometer), _registry.Get(_speed), step));
        if (!SimulatesEngineTemperature) return;
        _registry.Set(_engineTemperature, _temperature.Advance(_registry.Get(_engineTemperature), _registry.GetFlag(_engine),
            _registry.Get(_throttle), step));
    }

    /// <summary>Tempo com o jogo fechado: o motor estava desligado, então só a temperatura muda.</summary>
    public void Rest(double elapsedSeconds) =>
        _registry.Set(_engineTemperature, _temperature.Advance(_registry.Get(_engineTemperature), false, 0, elapsedSeconds));

    static int Require(StateRegistry registry, string name)
    {
        int index = registry.IndexOf(name);
        return index >= 0 ? index : throw new ArgumentException($"Registry has no \"{name}\".", nameof(registry));
    }
}
