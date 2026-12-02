using System;
using System.Collections.Generic;

namespace PBSLoaderCommonExtra.Core.Text;

/// <summary>Ordena nomes com números pelo valor deles: "Banco.2" antes de "Banco.10".</summary>
public sealed class NaturalComparer : IComparer<string>
{
    /// <summary>Instância única.</summary>
    public static readonly NaturalComparer Instance = new();

    /// <inheritdoc />
    public int Compare(string? x, string? y)
    {
        if (x is null || y is null) return string.CompareOrdinal(x, y);
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            int result = char.IsDigit(x[i]) && char.IsDigit(y[j])
                ? CompareNumbers(x, ref i, y, ref j)
                : x[i++].CompareTo(y[j++]);
            if (result != 0) return result;
        }

        return (x.Length - i).CompareTo(y.Length - j);
    }

    static int CompareNumbers(string x, ref int i, string y, ref int j)
    {
        ReadOnlySpan<char> a = Digits(x, ref i).TrimStart('0');
        ReadOnlySpan<char> b = Digits(y, ref j).TrimStart('0');
        return a.Length != b.Length ? a.Length.CompareTo(b.Length) : a.SequenceCompareTo(b);
    }

    static ReadOnlySpan<char> Digits(string text, ref int index)
    {
        int start = index;
        while (index < text.Length && char.IsDigit(text[index])) index++;
        return text.AsSpan(start, index - start);
    }
}
