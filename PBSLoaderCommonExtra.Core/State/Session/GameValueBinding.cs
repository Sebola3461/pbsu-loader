using System;
using System.Collections.Generic;
using System.Linq;

namespace PBSLoaderCommonExtra.Core.State.Session;

/// <summary>Copia a cada quadro os valores do jogo (<c>jogo.*</c>) para o registro, por leitores fornecidos pela mod.</summary>
public sealed class GameValueBinding
{
    readonly StateRegistry _registry;
    readonly (int Index, Func<double> Read)[] _readers;

    /// <summary>Liga cada nome a um leitor. Todo valor de origem <see cref="ValueOrigin.Game"/> precisa de um leitor.</summary>
    /// <exception cref="ArgumentException">Nome que o registro não tem, que não é do jogo, ou valor do jogo sem leitor.</exception>
    public GameValueBinding(StateRegistry registry, IReadOnlyDictionary<string, Func<double>> readers)
    {
        _registry = registry;
        var bound = new List<(int, Func<double>)>();
        foreach ((string name, Func<double> read) in readers)
        {
            int index = registry.IndexOf(name);
            if (index < 0 || registry.Definitions[index].Origin != ValueOrigin.Game)
                throw new ArgumentException($"\"{name}\" is not a game value.", nameof(readers));
            bound.Add((index, read));
        }

        string? missing = registry.Definitions.Where(d => d.Origin == ValueOrigin.Game).Select(d => d.Name)
            .FirstOrDefault(name => !readers.ContainsKey(name));
        if (missing is not null) throw new ArgumentException($"Missing reader for \"{missing}\".", nameof(readers));
        _readers = bound.ToArray();
    }

    /// <summary>Lê o jogo e atualiza o registro.</summary>
    public void Copy()
    {
        foreach ((int index, Func<double> read) in _readers) _registry.Set(index, read());
    }
}
