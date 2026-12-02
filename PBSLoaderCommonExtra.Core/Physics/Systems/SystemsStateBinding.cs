using System;
using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonExtra.Core.State.Simulation;

namespace PBSLoaderCommonExtra.Core.Physics.Systems;

/// <summary>
/// Liga os sistemas ao estado do ônibus: ao ligar, devolve a eles a temperatura, a carga da bateria e o nível do tanque
/// salvos; depois publica os valores a cada quadro. Com arrefecimento, a temperatura do motor passa a sair dele e o
/// modelo simples do estado para de escrevê-la.
/// </summary>
public sealed class SystemsStateBinding
{
    readonly StateRegistry _registry;
    readonly SystemsSimulation _systems;
    readonly int _temperature, _fan, _overheated, _voltage, _charge, _charging, _level, _liters, _consumption, _reserve;

    /// <summary>Liga <paramref name="systems"/> a <paramref name="registry"/>.</summary>
    /// <exception cref="ArgumentException">O registro não tem um dos valores embutidos dos sistemas.</exception>
    public SystemsStateBinding(StateRegistry registry, SystemsSimulation systems, BusSimulation simulation)
    {
        _registry = registry;
        _systems = systems;
        _temperature = Require(BuiltInValues.EngineTemperature);
        _fan = Require(BuiltInValues.Fan);
        _overheated = Require(BuiltInValues.Overheated);
        _voltage = Require(BuiltInValues.BatteryVoltage);
        _charge = Require(BuiltInValues.BatteryCharge);
        _charging = Require(BuiltInValues.Charging);
        _level = Require(BuiltInValues.FuelLevel);
        _liters = Require(BuiltInValues.FuelLiters);
        _consumption = Require(BuiltInValues.FuelConsumption);
        _reserve = Require(BuiltInValues.FuelReserve);

        systems.Restore(registry.Get(_temperature), registry.Get(_charge), registry.Get(_level));
        simulation.SimulatesEngineTemperature = !systems.SimulatesCooling;
        Publish();
    }

    /// <summary>Copia os valores dos sistemas para o estado.</summary>
    public void Publish()
    {
        if (_systems.SimulatesCooling) _registry.Set(_temperature, _systems.TemperatureC);
        _registry.SetFlag(_fan, _systems.Fan);
        _registry.SetFlag(_overheated, _systems.Overheated);
        _registry.Set(_voltage, _systems.BatteryVoltage);
        _registry.Set(_charge, _systems.BatteryCharge);
        _registry.SetFlag(_charging, _systems.Charging);
        _registry.Set(_level, _systems.FuelLevel);
        _registry.Set(_liters, _systems.FuelLiters);
        _registry.Set(_consumption, _systems.FuelLPerH);
        _registry.SetFlag(_reserve, _systems.Reserve);
    }

    int Require(string name)
    {
        int index = _registry.IndexOf(name);
        return index >= 0 ? index : throw new ArgumentException($"Registry has no \"{name}\".");
    }
}
