namespace PBSLoaderCommonExtra.Core.Toml;

/// <summary>
/// O parser do Tomlyn 0.20.0 é recursivo: listas aninhadas fundo demais estouram a pilha, e StackOverflowException
/// derruba o processo (o jogo) sem passar por catch. Esta varredura mede o aninhamento antes de chamar o Tomlyn.
/// </summary>
internal static class TomlNestingGuard
{
    /// <summary>
    /// Procura o primeiro ponto em que <c>[</c> e <c>{</c> fora de textos e comentários passam de
    /// <paramref name="maxDepth"/>. Devolve false e a posição (a partir de 1) quando passa.
    /// </summary>
    public static bool IsWithinLimit(string text, int maxDepth, out int line, out int column)
    {
        var scanner = new Scanner(text);
        int depth = 0;
        while (scanner.MoveToNextStructuralChar(out char c))
        {
            if (c is '[' or '{') depth++;
            else if (depth > 0) depth--;

            if (depth <= maxDepth) continue;
            (line, column) = scanner.Position;
            return false;
        }

        line = column = 0;
        return true;
    }

    sealed class Scanner
    {
        readonly string _text;
        int _index;
        int _line = 1;
        int _lineStart;

        public Scanner(string text) => _text = text;

        public (int Line, int Column) Position => (_line, _index - _lineStart);

        /// <summary>Avança até o próximo colchete ou chave fora de texto e comentário.</summary>
        public bool MoveToNextStructuralChar(out char found)
        {
            while (_index < _text.Length)
            {
                char c = Next();
                if (c is '[' or '{' or ']' or '}')
                {
                    found = c;
                    return true;
                }

                if (c == '#') SkipComment();
                else if (c is '"' or '\'') SkipString(c);
            }

            found = '\0';
            return false;
        }

        char Next()
        {
            char c = _text[_index++];
            if (c != '\n') return c;
            _line++;
            _lineStart = _index;
            return c;
        }

        void SkipComment()
        {
            while (_index < _text.Length && _text[_index] != '\n') _index++;
        }

        void SkipString(char quote)
        {
            bool multiline = _index + 1 < _text.Length && _text[_index] == quote && _text[_index + 1] == quote;
            if (multiline) _index += 2;
            bool escapes = quote == '"';
            while (_index < _text.Length)
            {
                char c = Next();
                if (escapes && c == '\\' && _index < _text.Length) Next();
                else if (c == quote && (!multiline || ClosesMultiline(quote))) return;
                else if (c == '\n' && !multiline) return;
            }
        }

        bool ClosesMultiline(char quote)
        {
            if (_index + 1 >= _text.Length || _text[_index] != quote || _text[_index + 1] != quote) return false;
            _index += 2;
            return true;
        }
    }
}
