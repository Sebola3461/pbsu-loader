using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonExtra.Core.State.Expressions;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.State;

public class ExpressionTests
{
    static StateRegistry Registry()
    {
        StateRegistry registry = StateRegistry.Create(new[]
        {
            ValueDefinition.Flag("luz.salao", ValueOrigin.Package),
            ValueDefinition.Number("combustivel", ValueOrigin.Package, "%", 50, 0, 100),
        });
        registry.SetFlag(registry.IndexOf("jogo.eletrica"), true);
        registry.Set(registry.IndexOf(BuiltInValues.EngineTemperature), 90);
        return registry;
    }

    static double Eval(string text)
    {
        StateRegistry registry = Registry();
        Expression expression = Expression.Compile(text, registry, out ExpressionError? error)!;
        Assert.Null(error);
        return expression.Evaluate(registry.Values);
    }

    static ExpressionError Error(string text)
    {
        Assert.Null(Expression.Compile(text, Registry(), out ExpressionError? error));
        return error!;
    }

    [Theory]
    [InlineData("jogo.eletrica e motor.temperatura_c < 100", 1)]
    [InlineData("jogo.eletrica && motor.temperatura_c >= 100", 0)]
    [InlineData("nao jogo.eletrica ou luz.salao", 0)]
    [InlineData("!jogo.eletrica || !luz.salao", 1)]
    [InlineData("não luz.salao", 1)]
    [InlineData("verdadeiro e falso", 0)]
    [InlineData("verdadeiro ou falso e falso", 1)]
    [InlineData("(verdadeiro ou falso) e falso", 0)]
    [InlineData("combustivel == 50", 1)]
    [InlineData("combustivel != 50", 0)]
    [InlineData("combustivel <= 50 e combustivel > 49.5", 1)]
    [InlineData("luz.salao == falso", 1)]
    [InlineData("jogo.eletrica E NAO luz.salao", 1)]
    [InlineData("Verdadeiro OU Falso", 1)]
    [InlineData("combustivel > .5", 1)]
    public void ConditionsEvaluate(string text, double expected)
    {
        Assert.Equal(expected, Eval(text));
    }

    [Theory]
    [InlineData("1 + 2 * 3", 7)]
    [InlineData("(1 + 2) * 3", 9)]
    [InlineData("10 - 4 - 3", 3)]
    [InlineData("8 / 2 / 2", 2)]
    [InlineData("-combustivel + 60", 10)]
    [InlineData("--2", 2)]
    [InlineData("5 / 0", 0)]
    [InlineData("motor.temperatura_c / 3", 30)]
    public void ArithmeticFollowsPrecedence(string text, double expected)
    {
        Assert.Equal(expected, Eval(text));
    }

    [Fact]
    public void ResultKindAndIsTrue()
    {
        StateRegistry registry = Registry();
        Expression flag = Expression.Compile("jogo.eletrica", registry, out _)!;
        Expression number = Expression.Compile("combustivel * 2", registry, out _)!;

        Assert.Equal(ValueKind.Flag, flag.Kind);
        Assert.True(flag.IsTrue(registry.Values));
        Assert.Equal(ValueKind.Number, number.Kind);
    }

    [Fact]
    public void ExpressionFollowsValueChanges()
    {
        StateRegistry registry = Registry();
        Expression expression = Expression.Compile("luz.salao", registry, out _)!;

        registry.SetFlag(registry.IndexOf("luz.salao"), true);

        Assert.True(expression.IsTrue(registry.Values));
    }

    [Fact]
    public void UnknownNameSuggestsTheClosest()
    {
        ExpressionError error = Error("jogo.eletrica e motor.temperatura < 100");

        Assert.Equal(17, error.Column);
        Assert.Equal("Você quis dizer \"motor.temperatura_c\"?", error.Suggestion);
    }

    [Fact]
    public void UnknownNameFarFromEverythingHasNoSuggestion()
    {
        Assert.Null(Error("qualquercoisamuitolonga").Suggestion);
    }

    [Theory]
    [InlineData("combustivel e jogo.eletrica", "sim/não")]
    [InlineData("jogo.eletrica e combustivel", "sim/não")]
    [InlineData("nao combustivel", "sim/não")]
    [InlineData("jogo.eletrica + 1", "números")]
    [InlineData("1 * jogo.eletrica", "números")]
    [InlineData("-jogo.eletrica", "números")]
    [InlineData("jogo.eletrica < 1", "compara números")]
    [InlineData("combustivel == jogo.eletrica", "mesmo tipo")]
    public void TypeErrorsAreReported(string text, string fragment)
    {
        Assert.Contains(fragment, Error(text).Message);
    }

    [Theory]
    [InlineData("1 +", "terminou")]
    [InlineData("(1 + 2", "parêntese")]
    [InlineData("1 2", "Sobrou")]
    [InlineData(")", "não pode aparecer")]
    [InlineData("1 # 2", "inesperado")]
    [InlineData("1.2.3", "Número inválido")]
    [InlineData("", "terminou")]
    public void SyntaxErrorsAreReported(string text, string fragment)
    {
        Assert.Contains(fragment, Error(text).Message);
    }

    [Theory]
    [InlineData("(", ")")]
    [InlineData("nao ", "")]
    [InlineData("-", "")]
    public void DeepNestingIsAnErrorNotACrash(string opener, string closer)
    {
        string deep = string.Concat(System.Linq.Enumerable.Repeat(opener, 100_000)) + "verdadeiro" +
                      string.Concat(System.Linq.Enumerable.Repeat(closer, 100_000));

        Assert.Contains("níveis", Error(deep).Message);
    }

    [Fact]
    public void NestingUpToTheLimitCompiles()
    {
        string text = new string('(', 64) + "1" + new string(')', 64) + " > 0";

        Assert.Equal(1, Eval(text));
    }

    [Fact]
    public void ErrorInsideParenthesesStopsParsing()
    {
        Assert.Contains("desconhecido", Error("(nada)").Message);
        Assert.Contains("desconhecido", Error("nao nada").Message);
        Assert.Contains("desconhecido", Error("-nada").Message);
        Assert.Contains("desconhecido", Error("1 < nada").Message);
        Assert.Contains("desconhecido", Error("verdadeiro e nada").Message);
        Assert.Contains("desconhecido", Error("1 + nada").Message);
    }
}
