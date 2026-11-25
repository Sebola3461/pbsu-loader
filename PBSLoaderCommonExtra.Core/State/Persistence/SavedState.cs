using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PBSLoaderCommonExtra.Core.State.Persistence;

/// <summary>
/// Valores salvos de um ônibus entre sessões, no formato que a mod grava pela gaveta da Utils (System.Text.Json).
/// Os nomes de campo do JSON são fixos para o arquivo continuar legível entre versões.
/// </summary>
public sealed class SavedState
{
    /// <summary>Versão deste formato.</summary>
    public const int CurrentFormat = 1;

    /// <summary>Versão do formato com que o arquivo foi gravado.</summary>
    [JsonPropertyName("formato")]
    public int Format { get; set; }

    /// <summary>Horário da gravação, em segundos Unix (UTC).</summary>
    [JsonPropertyName("gravado_em")]
    public long SavedAtUnixSeconds { get; set; }

    /// <summary>Valores por nome.</summary>
    [JsonPropertyName("valores")]
    public Dictionary<string, double> Values { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Como terminou a leitura do salvo.</summary>
public enum RestoreStatus
{
    /// <summary>Não havia salvo; tudo começa dos valores iniciais.</summary>
    Fresh,

    /// <summary>Salvo lido (valores ruins, se houver, aparecem em <see cref="RestoreResult.InvalidNames"/>).</summary>
    Restored,

    /// <summary>O salvo não é um objeto com <c>formato</c> válido; tudo começa dos valores iniciais.</summary>
    Unreadable,

    /// <summary>O salvo é de uma versão mais nova do Extra; nada foi lido e ele não pode ser sobrescrito.</summary>
    FormatTooNew,
}

/// <summary>Resultado de <see cref="SavedStateMapper.Restore"/>.</summary>
/// <param name="Status">Como terminou.</param>
/// <param name="Restored">Quantos valores voltaram do salvo.</param>
/// <param name="IgnoredNames">Nomes que o pacote não declara mais, ou que não são salvos.</param>
/// <param name="InvalidNames">Nomes cujo valor não era um número finito.</param>
/// <param name="OfflineSeconds">Tempo com o jogo fechado, já limitado.</param>
public sealed record RestoreResult(RestoreStatus Status, int Restored, IReadOnlyList<string> IgnoredNames,
    IReadOnlyList<string> InvalidNames, double OfflineSeconds)
{
    /// <summary>A mod pode gravar por cima do salvo; falso quando ele é de uma versão mais nova.</summary>
    public bool CanSave => Status != RestoreStatus.FormatTooNew;
}

/// <summary>Converte entre o registro de valores e o salvo.</summary>
public static class SavedStateMapper
{
    /// <summary>Teto do tempo com o jogo fechado; acima disso o motor já está frio de qualquer jeito.</summary>
    public static readonly TimeSpan MaxOffline = TimeSpan.FromDays(30);

    /// <summary>Fotografa os valores marcados para salvar. Valores não finitos ficam de fora.</summary>
    public static SavedState Capture(StateRegistry registry, DateTimeOffset now)
    {
        var saved = new SavedState { Format = SavedState.CurrentFormat, SavedAtUnixSeconds = now.ToUnixTimeSeconds() };
        for (int index = 0; index < registry.Definitions.Count; index++)
        {
            ValueDefinition definition = registry.Definitions[index];
            double value = registry.Get(index);
            if (definition.Persist && double.IsFinite(value)) saved.Values[definition.Name] = value;
        }

        return saved;
    }

    /// <summary>
    /// Volta o registro aos valores iniciais e aplica o salvo <paramref name="saved"/> por cima, valor a valor: um
    /// valor ruim descarta só ele mesmo. <c>default</c> (sem salvo) começa do zero. Sem horário válido, ou com relógio
    /// que voltou, o tempo com o jogo fechado conta como zero.
    /// </summary>
    public static RestoreResult Restore(StateRegistry registry, JsonElement saved, DateTimeOffset now)
    {
        registry.Reset();
        if (saved.ValueKind == JsonValueKind.Undefined) return Empty(RestoreStatus.Fresh);
        if (saved.ValueKind != JsonValueKind.Object || !TryGetInt64(saved, "formato", out long format) || format < 1)
            return Empty(RestoreStatus.Unreadable);
        if (format > SavedState.CurrentFormat) return Empty(RestoreStatus.FormatTooNew);

        int restored = 0;
        var ignored = new List<string>();
        var invalid = new List<string>();
        if (saved.TryGetProperty("valores", out JsonElement values) && values.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty entry in values.EnumerateObject())
            {
                int index = registry.IndexOf(entry.Name);
                if (index < 0 || !registry.Definitions[index].Persist) ignored.Add(entry.Name);
                else if (entry.Value.ValueKind != JsonValueKind.Number || !entry.Value.TryGetDouble(out double value) || !double.IsFinite(value))
                    invalid.Add(entry.Name);
                else
                {
                    registry.Set(index, value);
                    restored++;
                }
            }
        }

        double offline = TryGetInt64(saved, "gravado_em", out long savedAt) && savedAt > 0
            ? Math.Clamp(now.ToUnixTimeSeconds() - (double)savedAt, 0, MaxOffline.TotalSeconds)
            : 0;
        return new RestoreResult(RestoreStatus.Restored, restored, Sorted(ignored), Sorted(invalid), offline);
    }

    static bool TryGetInt64(JsonElement element, string name, out long value)
    {
        value = 0;
        return element.TryGetProperty(name, out JsonElement property) && property.ValueKind == JsonValueKind.Number &&
               property.TryGetInt64(out value);
    }

    static RestoreResult Empty(RestoreStatus status) => new(status, 0, Array.Empty<string>(), Array.Empty<string>(), 0);

    static IReadOnlyList<string> Sorted(List<string> names) => names.OrderBy(n => n, StringComparer.Ordinal).ToList();
}
