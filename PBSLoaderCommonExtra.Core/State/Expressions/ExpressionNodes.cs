using System.Collections.Generic;

namespace PBSLoaderCommonExtra.Core.State.Expressions;

/// <summary>Nó da expressão compilada. Sim/não é 1 ou 0; avaliar não aloca.</summary>
internal abstract class ExpressionNode
{
    protected ExpressionNode(ValueKind kind) => Kind = kind;

    public ValueKind Kind { get; }

    public abstract double Evaluate(IReadOnlyList<double> values);
}

internal sealed class ConstantNode : ExpressionNode
{
    readonly double _value;

    public ConstantNode(double value, ValueKind kind) : base(kind) => _value = value;

    public override double Evaluate(IReadOnlyList<double> values) => _value;
}

internal sealed class ValueNode : ExpressionNode
{
    readonly int _index;

    public ValueNode(int index, ValueKind kind) : base(kind) => _index = index;

    public override double Evaluate(IReadOnlyList<double> values) => values[_index];
}

internal sealed class NotNode : ExpressionNode
{
    readonly ExpressionNode _operand;

    public NotNode(ExpressionNode operand) : base(ValueKind.Flag) => _operand = operand;

    public override double Evaluate(IReadOnlyList<double> values) => _operand.Evaluate(values) != 0 ? 0 : 1;
}

internal sealed class NegateNode : ExpressionNode
{
    readonly ExpressionNode _operand;

    public NegateNode(ExpressionNode operand) : base(ValueKind.Number) => _operand = operand;

    public override double Evaluate(IReadOnlyList<double> values) => -_operand.Evaluate(values);
}

internal sealed class LogicNode : ExpressionNode
{
    readonly ExpressionNode _left;
    readonly ExpressionNode _right;
    readonly bool _isAnd;

    public LogicNode(ExpressionNode left, ExpressionNode right, bool isAnd) : base(ValueKind.Flag)
    {
        _left = left;
        _right = right;
        _isAnd = isAnd;
    }

    public override double Evaluate(IReadOnlyList<double> values)
    {
        bool left = _left.Evaluate(values) != 0;
        if (_isAnd ? !left : left) return left ? 1 : 0;
        return _right.Evaluate(values) != 0 ? 1 : 0;
    }
}

internal sealed class CompareNode : ExpressionNode
{
    readonly ExpressionNode _left;
    readonly ExpressionNode _right;
    readonly TokenKind _operator;

    public CompareNode(ExpressionNode left, ExpressionNode right, TokenKind op) : base(ValueKind.Flag)
    {
        _left = left;
        _right = right;
        _operator = op;
    }

    public override double Evaluate(IReadOnlyList<double> values)
    {
        double left = _left.Evaluate(values);
        double right = _right.Evaluate(values);
        bool result = _operator switch
        {
            TokenKind.Equal => left == right,
            TokenKind.NotEqual => left != right,
            TokenKind.Less => left < right,
            TokenKind.LessOrEqual => left <= right,
            TokenKind.Greater => left > right,
            _ => left >= right,
        };
        return result ? 1 : 0;
    }
}

internal sealed class ArithmeticNode : ExpressionNode
{
    readonly ExpressionNode _left;
    readonly ExpressionNode _right;
    readonly TokenKind _operator;

    public ArithmeticNode(ExpressionNode left, ExpressionNode right, TokenKind op) : base(ValueKind.Number)
    {
        _left = left;
        _right = right;
        _operator = op;
    }

    public override double Evaluate(IReadOnlyList<double> values)
    {
        double left = _left.Evaluate(values);
        double right = _right.Evaluate(values);
        return _operator switch
        {
            TokenKind.Plus => left + right,
            TokenKind.Minus => left - right,
            TokenKind.Times => left * right,
            _ => right == 0 ? 0 : left / right,
        };
    }
}
