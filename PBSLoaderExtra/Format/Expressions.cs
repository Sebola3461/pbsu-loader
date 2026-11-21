using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Extra.Format
{
    internal enum ExprType { Number, Logic, Text }

    /// <summary>Um sinal visto pelo compilador: tipo, valores de texto e leitores (sem alocação por chamada).</summary>
    internal sealed class SignalBinding
    {
        internal ExprType Type;
        internal IReadOnlyList<string> Values = Array.Empty<string>();
        internal Func<double> Number;
        internal Func<bool> Logic;
        internal Func<string> Text;
    }

    internal interface ISignalResolver
    {
        /// <summary>null se o nome não existe.</summary>
        SignalBinding Resolve(string name);
        /// <summary>Nome parecido para a mensagem de erro, ou null.</summary>
        string Suggest(string name);
    }

    internal sealed class ExprClock
    {
        internal Func<double> Seconds = () => 0;
        internal Func<int> Frame = () => 0;
    }

    internal sealed class CompiledExpr
    {
        internal ExprType Type;
        internal Func<double> Number;
        internal Func<bool> Logic;
        internal Func<string> Text;
        /// <summary>Sinais citados (cada um uma vez), para ligar a leitura por quadro.</summary>
        internal List<string> Signals = new();
        /// <summary>
        /// Nós com estado (atraso, subiu, desceu). Quem roda a expressão chama todos a cada quadro antes de avaliar:
        /// um "e" que não chega neles, ou uma seção pulada, não pode fazer o estado perder quadros.
        /// </summary>
        internal List<Action> Ticks = new();
    }

    internal sealed class ExprError : Exception
    {
        internal int Column { get; }
        internal ExprError(int column, string message) : base(message) { Column = column; }
    }

    /// <summary>
    /// Expressões do rig (DESENHO 5.2) compiladas para delegates na carga. Avaliar não aloca: os nós guardam o estado
    /// (pisca, atraso, bordas) em campos criados na compilação.
    /// </summary>
    internal static class ExpressionCompiler
    {
        internal static string TypeName(ExprType t) => t switch { ExprType.Number => "número", ExprType.Logic => "verdadeiro ou falso", _ => "texto" };

        /// <summary>Compila ou lança <see cref="ExprError"/> com a coluna (1 = primeiro caractere).</summary>
        internal static CompiledExpr Compile(string text, ISignalResolver signals, ExprClock clock, ExprType? expected = null)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new ExprError(1, "expressão vazia");
            var p = new Parser(Lexer.Tokenize(text), signals, clock ?? new ExprClock());
            var node = p.ParseExpression(0);
            p.ExpectEnd();
            // Onde se espera número, verdadeiro e falso valem 1 e 0 (portas.porta1 comandando um clipe, por exemplo).
            if (expected == ExprType.Number && node.Type == ExprType.Logic)
            {
                var f = node.Logic;
                node = Num(() => f() ? 1 : 0, node.Column);
            }
            if (expected is { } want && node.Type != want)
                throw new ExprError(1, $"o resultado precisa ser {TypeName(want)}, e esta expressão dá {TypeName(node.Type)}");
            return new CompiledExpr { Type = node.Type, Number = node.Number, Logic = node.Logic, Text = node.Text, Signals = p.Signals, Ticks = p.Ticks };
        }

        enum Tok { Number, Text, Name, Op, LParen, RParen, Comma, End }

        readonly struct Token
        {
            internal readonly Tok Kind; internal readonly string Value; internal readonly double Number; internal readonly int Column;
            internal Token(Tok kind, string value, int column, double number = 0) { Kind = kind; Value = value; Column = column; Number = number; }
        }

        static class Lexer
        {
            internal static List<Token> Tokenize(string s)
            {
                var list = new List<Token>();
                int i = 0;
                while (i < s.Length)
                {
                    char c = s[i];
                    int col = i + 1;
                    if (char.IsWhiteSpace(c)) { i++; continue; }
                    if (char.IsDigit(c) || (c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1])))
                    {
                        int start = i;
                        while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                        if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
                        {
                            int j = i + 1;
                            if (j < s.Length && (s[j] == '+' || s[j] == '-')) j++;
                            if (j < s.Length && char.IsDigit(s[j])) { i = j; while (i < s.Length && char.IsDigit(s[i])) i++; }
                        }
                        var raw = s.Substring(start, i - start);
                        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) throw new ExprError(col, $"número inválido: {raw}");
                        list.Add(new Token(Tok.Number, raw, col, v));
                        continue;
                    }
                    if (c == '"')
                    {
                        int start = ++i;
                        while (i < s.Length && s[i] != '"') i++;
                        if (i >= s.Length) throw new ExprError(col, "texto sem aspas de fechamento");
                        list.Add(new Token(Tok.Text, s.Substring(start, i - start), col));
                        i++;
                        continue;
                    }
                    if (char.IsLetter(c) || c == '_')
                    {
                        int start = i;
                        while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_' || s[i] == '.')) i++;
                        var name = s.Substring(start, i - start).TrimEnd('.');
                        i = start + name.Length;
                        list.Add(new Token(Tok.Name, name, col));
                        continue;
                    }
                    switch (c)
                    {
                        case '(': list.Add(new Token(Tok.LParen, "(", col)); i++; continue;
                        case ')': list.Add(new Token(Tok.RParen, ")", col)); i++; continue;
                        case ',': list.Add(new Token(Tok.Comma, ",", col)); i++; continue;
                        case '+': case '-': case '*': case '/': list.Add(new Token(Tok.Op, c.ToString(), col)); i++; continue;
                        case '=': case '!': case '<': case '>':
                            if (i + 1 < s.Length && s[i + 1] == '=') { list.Add(new Token(Tok.Op, s.Substring(i, 2), col)); i += 2; continue; }
                            if (c == '<' || c == '>') { list.Add(new Token(Tok.Op, c.ToString(), col)); i++; continue; }
                            throw new ExprError(col, c == '=' ? "use == para comparar" : "use nao para negar, ou != para diferente");
                    }
                    throw new ExprError(col, $"caractere inesperado: {c}");
                }
                list.Add(new Token(Tok.End, "", s.Length + 1));
                return list;
            }
        }

        sealed class Node
        {
            internal ExprType Type;
            internal Func<double> Number;
            internal Func<bool> Logic;
            internal Func<string> Text;
            internal int Column;
            internal string Literal;            // texto literal, para conferir contra os valores do sinal
            internal IReadOnlyList<string> Values; // valores possíveis (sinal de texto)
            internal string SignalName;
        }

        static Node Num(Func<double> f, int col) => new() { Type = ExprType.Number, Number = f, Column = col };
        static Node Log(Func<bool> f, int col) => new() { Type = ExprType.Logic, Logic = f, Column = col };

        sealed class Parser
        {
            readonly List<Token> _t;
            readonly ISignalResolver _signals;
            readonly ExprClock _clock;
            int _i;
            internal readonly List<string> Signals = new();
            internal readonly List<Action> Ticks = new();

            internal Parser(List<Token> tokens, ISignalResolver signals, ExprClock clock) { _t = tokens; _signals = signals; _clock = clock; }

            Token Peek => _t[_i];
            Token Next() => _t[_i++];

            internal void ExpectEnd()
            {
                if (Peek.Kind != Tok.End) throw new ExprError(Peek.Column, $"sobrou \"{Peek.Value}\" depois do fim da expressão");
            }

            static int Precedence(Token t) => t.Kind switch
            {
                Tok.Name when t.Value == "ou" => 1,
                Tok.Name when t.Value == "e" => 2,
                Tok.Op when t.Value is "==" or "!=" or "<" or "<=" or ">" or ">=" => 4,
                Tok.Op when t.Value is "+" or "-" => 5,
                Tok.Op when t.Value is "*" or "/" => 6,
                _ => 0,
            };

            internal Node ParseExpression(int minPrecedence)
            {
                var left = ParseUnary();
                while (true)
                {
                    var op = Peek;
                    int prec = Precedence(op);
                    if (prec == 0 || prec <= minPrecedence) return left;
                    Next();
                    // Comparação não encadeia: "a < b < c" é erro, não (a < b) < c.
                    var right = ParseExpression(prec);
                    left = Binary(op, left, right);
                    if (prec == 4 && Precedence(Peek) == 4) throw new ExprError(Peek.Column, "use e para juntar duas comparações");
                }
            }

            Node ParseUnary()
            {
                var t = Peek;
                if (t.Kind == Tok.Name && t.Value == "nao")
                {
                    Next();
                    var x = ParseExpression(3);
                    RequireType(x, ExprType.Logic, "nao");
                    var f = x.Logic;
                    return Log(() => !f(), t.Column);
                }
                if (t.Kind == Tok.Op && t.Value == "-")
                {
                    Next();
                    var x = ParseUnary();
                    RequireType(x, ExprType.Number, "o sinal de menos");
                    var f = x.Number;
                    return Num(() => -f(), t.Column);
                }
                return ParsePrimary();
            }

            Node ParsePrimary()
            {
                var t = Next();
                switch (t.Kind)
                {
                    case Tok.Number: { double v = t.Number; return Num(() => v, t.Column); }
                    case Tok.Text: { string v = t.Value; return new Node { Type = ExprType.Text, Text = () => v, Column = t.Column, Literal = v }; }
                    case Tok.LParen:
                    {
                        var inner = ParseExpression(0);
                        if (Next().Kind != Tok.RParen) throw new ExprError(t.Column, "falta fechar o parêntese");
                        return inner;
                    }
                    case Tok.Name:
                        if (t.Value == "verdadeiro") return Log(() => true, t.Column);
                        if (t.Value == "falso") return Log(() => false, t.Column);
                        if (Peek.Kind == Tok.LParen) return Call(t);
                        return Signal(t);
                    case Tok.End: throw new ExprError(t.Column, "a expressão terminou antes da hora");
                    default: throw new ExprError(t.Column, $"\"{t.Value}\" não pode vir aqui");
                }
            }

            Node Signal(Token t)
            {
                var b = _signals.Resolve(t.Value);
                if (b == null)
                {
                    var s = _signals.Suggest(t.Value);
                    throw new ExprError(t.Column, $"o sinal \"{t.Value}\" não existe" + (s != null ? $". Você quis dizer \"{s}\"?" : ""));
                }
                if (!Signals.Contains(t.Value)) Signals.Add(t.Value);
                return new Node { Type = b.Type, Number = b.Number, Logic = b.Logic, Text = b.Text, Column = t.Column, Values = b.Values, SignalName = t.Value };
            }

            List<Node> Arguments(Token name)
            {
                Next();
                var args = new List<Node>();
                if (Peek.Kind == Tok.RParen) { Next(); return args; }
                while (true)
                {
                    args.Add(ParseExpression(0));
                    var sep = Next();
                    if (sep.Kind == Tok.RParen) return args;
                    if (sep.Kind != Tok.Comma) throw new ExprError(sep.Column, $"falta vírgula ou ) em {name.Value}(...)");
                }
            }

            Node Call(Token name)
            {
                var a = Arguments(name);
                int col = name.Column;
                void Count(int n) { if (a.Count != n) throw new ExprError(col, $"{name.Value} recebe {n} argumento(s), não {a.Count}"); }
                switch (name.Value)
                {
                    case "se":
                    {
                        Count(3);
                        RequireType(a[0], ExprType.Logic, "a condição de se");
                        if (a[1].Type != a[2].Type) throw new ExprError(a[2].Column, "os dois resultados de se precisam ser do mesmo tipo");
                        var c = a[0].Logic;
                        switch (a[1].Type)
                        {
                            case ExprType.Number: { var x = a[1].Number; var y = a[2].Number; return Num(() => c() ? x() : y(), col); }
                            case ExprType.Logic: { var x = a[1].Logic; var y = a[2].Logic; return Log(() => c() ? x() : y(), col); }
                            default: { var x = a[1].Text; var y = a[2].Text; return new Node { Type = ExprType.Text, Text = () => c() ? x() : y(), Column = col }; }
                        }
                    }
                    case "lim":
                    {
                        Count(3); AllNumbers(a, name.Value);
                        var x = a[0].Number; var lo = a[1].Number; var hi = a[2].Number;
                        return Num(() => { double v = x(), l = lo(), h = hi(); return v < l ? l : v > h ? h : v; }, col);
                    }
                    case "min": { Count(2); AllNumbers(a, name.Value); var x = a[0].Number; var y = a[1].Number; return Num(() => Math.Min(x(), y()), col); }
                    case "max": { Count(2); AllNumbers(a, name.Value); var x = a[0].Number; var y = a[1].Number; return Num(() => Math.Max(x(), y()), col); }
                    case "abs": { Count(1); AllNumbers(a, name.Value); var x = a[0].Number; return Num(() => Math.Abs(x()), col); }
                    case "pisca":
                    {
                        Count(1); AllNumbers(a, name.Value);
                        var hz = a[0].Number; var now = _clock.Seconds;
                        return Log(() => { double p = now() * hz(); return p - Math.Floor(p) < 0.5; }, col);
                    }
                    case "atraso":
                    {
                        Count(2);
                        RequireType(a[0], ExprType.Logic, "o primeiro argumento de atraso");
                        RequireType(a[1], ExprType.Number, "o segundo argumento de atraso");
                        return Delay(a[0].Logic, a[1].Number, col);
                    }
                    case "subiu":
                    case "desceu":
                    {
                        Count(1);
                        RequireType(a[0], ExprType.Logic, name.Value);
                        return Edge(a[0].Logic, name.Value == "subiu", col);
                    }
                    case "fmt":
                        throw new ExprError(col, "fmt fica para as telas (E2c)");
                    default:
                        throw new ExprError(col, $"função desconhecida: {name.Value}");
                }
            }

            // Verdadeiro depois que a condição fica verdadeira por s segundos seguidos; volta a falso na hora.
            Node Delay(Func<bool> cond, Func<double> seconds, int col)
            {
                var now = _clock.Seconds; var frame = _clock.Frame;
                var state = new EdgeState { Since = -1 };
                Func<bool> eval = () =>
                {
                    int f = frame();
                    if (state.Frame == f && state.Evaluated) return state.Value;
                    // Quadro pulado (quem roda não chamou os Ticks): recomeça a contar daqui.
                    if (state.Frame != f - 1) state.Since = -1;
                    state.Frame = f; state.Evaluated = true;
                    if (!cond()) { state.Since = -1; return state.Value = false; }
                    double t = now();
                    if (state.Since < 0) state.Since = t;
                    return state.Value = t - state.Since >= seconds();
                };
                Ticks.Add(() => eval());
                return Log(eval, col);
            }

            // Verdadeiro só no quadro da borda. Avaliar duas vezes no mesmo quadro devolve o mesmo valor.
            Node Edge(Func<bool> cond, bool rising, int col)
            {
                var frame = _clock.Frame;
                var state = new EdgeState();
                Func<bool> eval = () =>
                {
                    int f = frame();
                    if (state.Frame == f && state.Evaluated) return state.Value;
                    bool v = cond();
                    // Sem o quadro anterior não há como saber se houve borda: vale como primeira leitura.
                    bool continuous = state.Evaluated && state.Frame == f - 1;
                    bool edge = continuous && (rising ? v && !state.Last : !v && state.Last);
                    state.Frame = f; state.Evaluated = true; state.Last = v;
                    return state.Value = edge;
                };
                Ticks.Add(() => eval());
                return Log(eval, col);
            }

            sealed class EdgeState { internal int Frame; internal bool Evaluated, Last, Value; internal double Since; }

            static void AllNumbers(List<Node> a, string fn)
            {
                foreach (var n in a) RequireType(n, ExprType.Number, "cada argumento de " + fn);
            }

            static void RequireType(Node n, ExprType t, string what)
            {
                if (n.Type != t) throw new ExprError(n.Column, $"{what} precisa ser {TypeName(t)}");
            }

            Node Binary(Token op, Node l, Node r)
            {
                int col = op.Column;
                switch (op.Value)
                {
                    case "e":
                    case "ou":
                    {
                        RequireType(l, ExprType.Logic, $"cada lado de {op.Value}");
                        RequireType(r, ExprType.Logic, $"cada lado de {op.Value}");
                        var x = l.Logic; var y = r.Logic;
                        return op.Value == "e" ? Log(() => x() && y(), col) : Log(() => x() || y(), col);
                    }
                    case "+": case "-": case "*": case "/":
                    {
                        RequireType(l, ExprType.Number, $"cada lado de {op.Value}");
                        RequireType(r, ExprType.Number, $"cada lado de {op.Value}");
                        var x = l.Number; var y = r.Number;
                        return op.Value switch
                        {
                            "+" => Num(() => x() + y(), col),
                            "-" => Num(() => x() - y(), col),
                            "*" => Num(() => x() * y(), col),
                            // Divisão por zero dá 0: um ponteiro parado é melhor que NaN no transform.
                            _ => Num(() => { double d = y(); return d == 0 ? 0 : x() / d; }, col),
                        };
                    }
                    case "==": case "!=":
                    {
                        if (l.Type != r.Type) throw new ExprError(col, $"não dá para comparar {TypeName(l.Type)} com {TypeName(r.Type)}");
                        bool eq = op.Value == "==";
                        switch (l.Type)
                        {
                            case ExprType.Number: { var x = l.Number; var y = r.Number; return eq ? Log(() => x() == y(), col) : Log(() => x() != y(), col); }
                            case ExprType.Logic: { var x = l.Logic; var y = r.Logic; return eq ? Log(() => x() == y(), col) : Log(() => x() != y(), col); }
                            default:
                            {
                                CheckLiteral(l, r); CheckLiteral(r, l);
                                var x = l.Text; var y = r.Text;
                                return eq ? Log(() => string.Equals(x(), y(), StringComparison.Ordinal), col)
                                          : Log(() => !string.Equals(x(), y(), StringComparison.Ordinal), col);
                            }
                        }
                    }
                    default:
                    {
                        RequireType(l, ExprType.Number, $"cada lado de {op.Value}");
                        RequireType(r, ExprType.Number, $"cada lado de {op.Value}");
                        var x = l.Number; var y = r.Number;
                        return op.Value switch
                        {
                            "<" => Log(() => x() < y(), col),
                            "<=" => Log(() => x() <= y(), col),
                            ">" => Log(() => x() > y(), col),
                            _ => Log(() => x() >= y(), col),
                        };
                    }
                }
            }

            // "esquerdo" contra luzes.seta é erro de digitação que nunca daria verdadeiro.
            static void CheckLiteral(Node signal, Node literal)
            {
                if (literal.Literal == null || signal.Values == null || signal.Values.Count == 0) return;
                foreach (var v in signal.Values) if (v == literal.Literal) return;
                var sb = new StringBuilder();
                foreach (var v in signal.Values) { if (sb.Length > 0) sb.Append(", "); sb.Append(v); }
                throw new ExprError(literal.Column, $"\"{literal.Literal}\" não é valor de {signal.SignalName}; valores: {sb}");
            }
        }
    }
}
