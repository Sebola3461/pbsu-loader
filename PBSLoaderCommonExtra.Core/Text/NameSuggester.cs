using System;
using System.Collections.Generic;

namespace PBSLoaderCommonExtra.Core.Text;

/// <summary>Acha, entre nomes conhecidos, o mais parecido com um nome digitado errado.</summary>
public static class NameSuggester
{
    /// <summary>
    /// Devolve o nome conhecido mais próximo de <paramref name="typed"/>, ou null se nenhum estiver perto o bastante.
    /// </summary>
    public static string? FindClosest(string typed, IEnumerable<string> known)
    {
        string? best = null;
        int bestDistance = int.MaxValue;
        string lowered = typed.ToLowerInvariant();
        foreach (string candidate in known)
        {
            int distance = Distance(lowered, candidate.ToLowerInvariant());
            if (distance < bestDistance)
            {
                best = candidate;
                bestDistance = distance;
            }
        }

        // Até um terço do nome (mínimo 2) cobre troca de letra, acento esquecido e plural. Em nomes de até 3 letras,
        // 2 edições já trocam a palavra inteira, então ali só 1 vale.
        int tolerance = typed.Length <= 3 ? 1 : Math.Max(2, typed.Length / 3);
        return bestDistance <= tolerance ? best : null;
    }

    /// <summary>Distância de edição de Levenshtein.</summary>
    internal static int Distance(string a, string b)
    {
        int[] previous = new int[b.Length + 1];
        int[] current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) previous[j] = j;

        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int substitution = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), substitution);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
