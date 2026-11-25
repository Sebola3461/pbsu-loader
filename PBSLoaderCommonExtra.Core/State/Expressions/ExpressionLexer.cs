using System;
using System.Collections.Generic;
using System.Globalization;

namespace PBSLoaderCommonExtra.Core.State.Expressions;

internal enum TokenKind
{
    Number,
    Name,
    True,
    False,
    And,
    Or,
    Not,
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
    Plus,
    Minus,
    Times,
    Divide,
    Open,
    Close,
    End,
}

internal readonly record struct Token(TokenKind Kind, string Text, double Number, int Column);

/// <summary>Quebra a expressão em símbolos. Aceita as palavras em português e os símbolos de programação.</summary>
internal static class ExpressionLexer
{
    static readonly Dictionary<string, TokenKind> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["e"] = TokenKind.And, ["ou"] = TokenKind.Or, ["nao"] = TokenKind.Not, ["não"] = TokenKind.Not,
        ["verdadeiro"] = TokenKind.True, ["falso"] = TokenKind.False,
    };

    static readonly (string Text, TokenKind Kind)[] Symbols =
    {
        ("&&", TokenKind.And), ("||", TokenKind.Or), ("==", TokenKind.Equal), ("!=", TokenKind.NotEqual),
        ("<=", TokenKind.LessOrEqual), (">=", TokenKind.GreaterOrEqual), ("<", TokenKind.Less), (">", TokenKind.Greater),
        ("!", TokenKind.Not), ("+", TokenKind.Plus), ("-", TokenKind.Minus), ("*", TokenKind.Times), ("/", TokenKind.Divide),
        ("(", TokenKind.Open), (")", TokenKind.Close),
    };

    /// <summary>Símbolos da expressão, terminados por <see cref="TokenKind.End"/>; null e o erro se houver caractere inválido.</summary>
    public static List<Token>? Tokenize(string text, out ExpressionError? error)
    {
        var tokens = new List<Token>();
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }

            int start = i;
            if (char.IsDigit(c) || (c == '.' && i + 1 < text.Length && char.IsDigit(text[i + 1])))
            {
                if (ReadNumber(text, ref i) is not { } number)
                {
                    error = new ExpressionError(start + 1, $"Número inválido \"{text[start..i]}\".");
                    return null;
                }

                tokens.Add(number);
            }
            else if (char.IsLetter(c) || c == '_') tokens.Add(ReadName(text, ref i));
            else if (ReadSymbol(text, ref i) is { } symbol) tokens.Add(symbol);
            else
            {
                error = new ExpressionError(start + 1, $"Caractere inesperado '{c}'.");
                return null;
            }
        }

        tokens.Add(new Token(TokenKind.End, "", 0, text.Length + 1));
        error = null;
        return tokens;
    }

    static Token? ReadNumber(string text, ref int i)
    {
        int start = i;
        while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '.')) i++;
        string number = text[start..i];
        return double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)
            ? new Token(TokenKind.Number, number, value, start + 1)
            : null;
    }

    static Token ReadName(string text, ref int i)
    {
        int start = i;
        while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '.')) i++;
        string name = text[start..i];
        TokenKind kind = Words.TryGetValue(name, out TokenKind word) ? word : TokenKind.Name;
        return new Token(kind, name, 0, start + 1);
    }

    /// <summary>Diz se <paramref name="name"/> é palavra da linguagem (<c>e</c>, <c>ou</c>, <c>nao</c>...), que não serve de nome de valor.</summary>
    public static bool IsKeyword(string name) => Words.ContainsKey(name);

    static Token? ReadSymbol(string text, ref int i)
    {
        foreach ((string symbol, TokenKind kind) in Symbols)
        {
            if (string.CompareOrdinal(text, i, symbol, 0, symbol.Length) != 0) continue;
            var token = new Token(kind, symbol, 0, i + 1);
            i += symbol.Length;
            return token;
        }

        return null;
    }
}
