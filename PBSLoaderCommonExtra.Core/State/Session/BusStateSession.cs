using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using PBSLoaderCommonExtra.Core.State.Persistence;
using PBSLoaderCommonExtra.Core.State.Simulation;

namespace PBSLoaderCommonExtra.Core.State.Session;

/// <summary>
/// Estado de um ônibus Extra enquanto o jogador o dirige: registro de valores, simulação e o ritmo de gravação. A mod
/// cria uma sessão por troca de veículo e grava o que <see cref="Capture"/> devolver.
/// </summary>
public sealed class BusStateSession
{
    /// <summary>Intervalo entre gravações, em segundos de tempo real.</summary>
    public const double SaveIntervalSeconds = 10;

    readonly BusSimulation _simulation;
    double _sinceSave;
    IReadOnlyDictionary<string, double>? _lastCaptured;

    BusStateSession(StateRegistry registry, RestoreResult restore)
    {
        Registry = registry;
        Restore = restore;
        _simulation = new BusSimulation(registry);
    }

    /// <summary>Valores do ônibus.</summary>
    public StateRegistry Registry { get; }

    /// <summary>Simulação dos valores do Extra que não dependem do <c>fisica.toml</c>.</summary>
    public BusSimulation Simulation => _simulation;

    /// <summary>Como o salvo foi lido.</summary>
    public RestoreResult Restore { get; }

    /// <summary>
    /// Monta o registro com os valores do pacote, aplica o salvo e esfria o motor pelo tempo em que o jogo ficou
    /// fechado.
    /// </summary>
    /// <exception cref="ArgumentException">Definições do pacote inválidas (ver <see cref="StateRegistry.Create"/>).</exception>
    public static BusStateSession Start(IReadOnlyList<ValueDefinition> packageValues, JsonElement saved, DateTimeOffset now)
    {
        StateRegistry registry = StateRegistry.Create(packageValues);
        RestoreResult restore = SavedStateMapper.Restore(registry, saved, now);
        var session = new BusStateSession(registry, restore);
        session._simulation.Rest(restore.OfflineSeconds);
        return session;
    }

    /// <summary>
    /// Passo do quadro, depois de copiar os valores do jogo. <paramref name="gameDeltaSeconds"/> é o tempo de jogo (zero
    /// em pausa) e <paramref name="realDeltaSeconds"/> o tempo real, que marca o ritmo de gravação. Devolve verdadeiro
    /// quando é hora de gravar; a gravação periódica usa <see cref="Capture"/> com <c>onlyIfChanged</c>.
    /// </summary>
    public bool Tick(double gameDeltaSeconds, double realDeltaSeconds)
    {
        _simulation.Step(gameDeltaSeconds);
        if (realDeltaSeconds > 0 && double.IsFinite(realDeltaSeconds)) _sinceSave += realDeltaSeconds;
        if (_sinceSave < SaveIntervalSeconds) return false;
        _sinceSave = 0;
        return true;
    }

    /// <summary>
    /// O que gravar agora. Devolve null quando o salvo existente é de uma versão mais nova e não pode ser trocado, ou,
    /// com <paramref name="onlyIfChanged"/>, quando nenhum valor salvo mudou desde a última captura.
    /// </summary>
    public SavedState? Capture(DateTimeOffset now, bool onlyIfChanged = false)
    {
        if (!Restore.CanSave) return null;
        SavedState saved = SavedStateMapper.Capture(Registry, now);
        if (onlyIfChanged && _lastCaptured is not null && SameValues(saved.Values, _lastCaptured)) return null;
        _lastCaptured = saved.Values;
        return saved;
    }

    static bool SameValues(IReadOnlyDictionary<string, double> current, IReadOnlyDictionary<string, double> previous) =>
        current.Count == previous.Count &&
        current.All(pair => previous.TryGetValue(pair.Key, out double before) && before.Equals(pair.Value));
}
