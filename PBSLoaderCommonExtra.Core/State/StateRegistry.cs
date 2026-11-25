using System;
using System.Collections.Generic;
using System.Linq;

namespace PBSLoaderCommonExtra.Core.State;

/// <summary>
/// Valores do ônibus num vetor, acessados por índice para ler e escrever a cada quadro sem alocar. Estados são
/// guardados como 1 (sim) ou 0 (não). O conjunto de valores é fixo depois de criado.
/// </summary>
public sealed class StateRegistry
{
    readonly ValueDefinition[] _definitions;
    readonly Dictionary<string, int> _indexByName;
    readonly double[] _values;

    StateRegistry(ValueDefinition[] definitions)
    {
        _definitions = definitions;
        _indexByName = new Dictionary<string, int>(definitions.Length, StringComparer.Ordinal);
        _values = new double[definitions.Length];
        for (int index = 0; index < definitions.Length; index++)
        {
            ValueDefinition definition = definitions[index];
            Validate(definition);
            if (!_indexByName.TryAdd(definition.Name, index))
                throw new ArgumentException($"\"{definition.Name}\" is already defined.", nameof(definitions));
            _values[index] = definition.Initial;
        }
    }

    /// <summary>Cria o registro com os valores do jogo, os do Extra e os declarados pelo pacote, nessa ordem.</summary>
    /// <exception cref="ArgumentException">Nome repetido, faixa inválida ou valor inicial fora da faixa.</exception>
    public static StateRegistry Create(IEnumerable<ValueDefinition> packageValues) =>
        new(BuiltInValues.Game.Concat(BuiltInValues.Extra).Concat(packageValues).ToArray());

    /// <summary>Definições na ordem dos índices.</summary>
    public IReadOnlyList<ValueDefinition> Definitions => _definitions;

    /// <summary>Valores atuais, na ordem dos índices; as expressões leem daqui.</summary>
    public IReadOnlyList<double> Values => _values;

    /// <summary>Índice do nome, ou -1.</summary>
    public int IndexOf(string name) => _indexByName.TryGetValue(name, out int index) ? index : -1;

    /// <summary>Valor atual.</summary>
    public double Get(int index) => _values[index];

    /// <summary>Estado atual (valor diferente de 0).</summary>
    public bool GetFlag(int index) => _values[index] != 0;

    /// <summary>Muda o valor, limitado à faixa da definição; estados viram 1 ou 0 e NaN é ignorado.</summary>
    public void Set(int index, double value)
    {
        ValueDefinition definition = _definitions[index];
        if (double.IsNaN(value)) return;
        _values[index] = definition.Kind == ValueKind.Flag
            ? (value != 0 ? 1 : 0)
            : Math.Clamp(value, definition.Minimum, definition.Maximum);
    }

    /// <summary>Muda um estado.</summary>
    public void SetFlag(int index, bool value) => Set(index, value ? 1 : 0);

    /// <summary>Volta todos os valores aos iniciais.</summary>
    public void Reset()
    {
        for (int index = 0; index < _values.Length; index++) _values[index] = _definitions[index].Initial;
    }

    static void Validate(ValueDefinition definition)
    {
        if (double.IsNaN(definition.Minimum) || double.IsNaN(definition.Maximum) || definition.Minimum > definition.Maximum)
            throw new ArgumentException($"Range of \"{definition.Name}\" is invalid.", nameof(definition));
        if (!(definition.Initial >= definition.Minimum && definition.Initial <= definition.Maximum))
            throw new ArgumentException($"Initial value of \"{definition.Name}\" is out of range.", nameof(definition));
    }
}
