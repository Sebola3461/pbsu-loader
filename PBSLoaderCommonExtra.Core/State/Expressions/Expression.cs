using System.Collections.Generic;
using System.Linq;
using PBSLoaderCommonExtra.Core.Text;

namespace PBSLoaderCommonExtra.Core.State.Expressions;

/// <summary>Erro de uma expressão.</summary>
/// <param name="Column">Coluna, a partir de 1.</param>
/// <param name="Message">Mensagem para o criador.</param>
/// <param name="Suggestion">Sugestão de correção, quando houver.</param>
public sealed record ExpressionError(int Column, string Message, string? Suggestion = null);

/// <summary>
/// Expressão numa linha sobre os valores do ônibus, como <c>jogo.eletrica e motor.temperatura_c &lt; 100</c>. Aceita
/// <c>e</c>/<c>&amp;&amp;</c>, <c>ou</c>/<c>||</c>, <c>nao</c>/<c>!</c>, comparações, <c>+ - * /</c> e parênteses.
/// Compilada uma vez; avaliar não aloca.
/// </summary>
public sealed class Expression
{
    readonly ExpressionNode _root;

    Expression(ExpressionNode root) => _root = root;

    /// <summary>Tipo do resultado.</summary>
    public ValueKind Kind => _root.Kind;

    /// <summary>Compila <paramref name="text"/> contra os nomes de <paramref name="registry"/>.</summary>
    public static Expression? Compile(string text, StateRegistry registry, out ExpressionError? error)
    {
        List<Token>? tokens = ExpressionLexer.Tokenize(text, out error);
        if (tokens is null) return null;

        var parser = new Parser(tokens, registry);
        ExpressionNode? root = parser.ParseAll(out error);
        return root is null ? null : new Expression(root);
    }

    /// <summary>Valor atual (sim é 1, não é 0).</summary>
    public double Evaluate(IReadOnlyList<double> values) => _root.Evaluate(values);

    /// <summary>Resultado como sim/não (diferente de 0 é sim).</summary>
    public bool IsTrue(IReadOnlyList<double> values) => _root.Evaluate(values) != 0;

    sealed class Parser
    {
        readonly List<Token> _tokens;
        readonly StateRegistry _registry;
        // Parêntese, "nao" e "-" descem um nível na pilha a cada ocorrência; sem teto, uma expressão com milhares
        // deles estoura a pilha, e StackOverflowException derruba o jogo sem dar chance de captura.
        const int MaxNesting = 64;
        int _position;
        int _nesting;
        ExpressionError? _error;

        public Parser(List<Token> tokens, StateRegistry registry)
        {
            _tokens = tokens;
            _registry = registry;
        }

        Token Current => _tokens[_position];

        public ExpressionNode? ParseAll(out ExpressionError? error)
        {
            ExpressionNode? root = ParseOr();
            if (root is not null && Current.Kind != TokenKind.End) Fail(Current, $"Sobrou \"{Current.Text}\" no fim da expressão.");
            error = _error;
            return _error is null ? root : null;
        }

        ExpressionNode? ParseOr() => ParseLogic(TokenKind.Or, ParseAnd);

        ExpressionNode? ParseAnd() => ParseLogic(TokenKind.And, ParseNot);

        ExpressionNode? ParseLogic(TokenKind kind, System.Func<ExpressionNode?> next)
        {
            ExpressionNode? left = next();
            while (left is not null && Current.Kind == kind)
            {
                Token op = Take();
                ExpressionNode? right = next();
                if (right is null || !RequireFlag(left, op) || !RequireFlag(right, op)) return null;
                left = new LogicNode(left, right, kind == TokenKind.And);
            }

            return left;
        }

        ExpressionNode? ParseNot()
        {
            if (Current.Kind != TokenKind.Not) return ParseComparison();
            Token op = Take();
            ExpressionNode? operand = Nested(op, ParseNot);
            return operand is not null && RequireFlag(operand, op) ? new NotNode(operand) : null;
        }

        ExpressionNode? ParseComparison()
        {
            ExpressionNode? left = ParseSum();
            if (left is null || !IsComparison(Current.Kind)) return left;

            Token op = Take();
            ExpressionNode? right = ParseSum();
            if (right is null) return null;
            bool equality = op.Kind is TokenKind.Equal or TokenKind.NotEqual;
            if (equality ? left.Kind != right.Kind : left.Kind != ValueKind.Number || right.Kind != ValueKind.Number)
                return Fail(op, equality ? "Os dois lados da comparação precisam ser do mesmo tipo." : $"\"{op.Text}\" compara números.");
            return new CompareNode(left, right, op.Kind);
        }

        ExpressionNode? ParseSum() => ParseArithmetic(ParseProduct, TokenKind.Plus, TokenKind.Minus);

        ExpressionNode? ParseProduct() => ParseArithmetic(ParseUnary, TokenKind.Times, TokenKind.Divide);

        ExpressionNode? ParseArithmetic(System.Func<ExpressionNode?> next, TokenKind first, TokenKind second)
        {
            ExpressionNode? left = next();
            while (left is not null && (Current.Kind == first || Current.Kind == second))
            {
                Token op = Take();
                ExpressionNode? right = next();
                if (right is null || !RequireNumber(left, op) || !RequireNumber(right, op)) return null;
                left = new ArithmeticNode(left, right, op.Kind);
            }

            return left;
        }

        ExpressionNode? ParseUnary()
        {
            if (Current.Kind != TokenKind.Minus) return ParsePrimary();
            Token op = Take();
            ExpressionNode? operand = Nested(op, ParseUnary);
            return operand is not null && RequireNumber(operand, op) ? new NegateNode(operand) : null;
        }

        ExpressionNode? ParsePrimary()
        {
            Token token = Take();
            switch (token.Kind)
            {
                case TokenKind.Number: return new ConstantNode(token.Number, ValueKind.Number);
                case TokenKind.True: return new ConstantNode(1, ValueKind.Flag);
                case TokenKind.False: return new ConstantNode(0, ValueKind.Flag);
                case TokenKind.Name: return ResolveName(token);
                case TokenKind.Open:
                    ExpressionNode? inner = Nested(token, ParseOr);
                    if (inner is null) return null;
                    if (Current.Kind == TokenKind.Close) { Take(); return inner; }
                    return Fail(Current, "Falta fechar o parêntese.");
                case TokenKind.End: return Fail(token, "A expressão terminou antes da hora.");
                default: return Fail(token, $"\"{token.Text}\" não pode aparecer aqui.");
            }
        }

        ExpressionNode? Nested(Token at, System.Func<ExpressionNode?> parse)
        {
            if (_nesting >= MaxNesting) return Fail(at, $"A expressão passa de {MaxNesting} níveis de parênteses ou negações.");
            _nesting++;
            ExpressionNode? node = parse();
            _nesting--;
            return node;
        }

        ExpressionNode? ResolveName(Token token)
        {
            int index = _registry.IndexOf(token.Text);
            if (index >= 0) return new ValueNode(index, _registry.Definitions[index].Kind);

            string? closest = NameSuggester.FindClosest(token.Text, _registry.Definitions.Select(d => d.Name));
            _error ??= new ExpressionError(token.Column, $"Valor desconhecido \"{token.Text}\".",
                closest is null ? null : $"Você quis dizer \"{closest}\"?");
            return null;
        }

        bool RequireFlag(ExpressionNode node, Token op)
        {
            if (node.Kind == ValueKind.Flag) return true;
            Fail(op, $"\"{op.Text}\" junta condições de sim/não, não números.");
            return false;
        }

        bool RequireNumber(ExpressionNode node, Token op)
        {
            if (node.Kind == ValueKind.Number) return true;
            Fail(op, $"\"{op.Text}\" faz conta com números, não com sim/não.");
            return false;
        }

        static bool IsComparison(TokenKind kind) =>
            kind is TokenKind.Equal or TokenKind.NotEqual or TokenKind.Less or TokenKind.LessOrEqual or TokenKind.Greater or TokenKind.GreaterOrEqual;

        Token Take()
        {
            Token token = Current;
            if (token.Kind != TokenKind.End) _position++;
            return token;
        }

        ExpressionNode? Fail(Token at, string message)
        {
            _error ??= new ExpressionError(at.Column, message);
            return null;
        }
    }
}
