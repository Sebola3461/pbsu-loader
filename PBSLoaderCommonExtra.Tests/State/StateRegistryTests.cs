using System;
using PBSLoaderCommonExtra.Core.State;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.State;

public class StateRegistryTests
{
    [Fact]
    public void RegistryStartsWithGameExtraAndPackageValues()
    {
        StateRegistry registry = StateRegistry.Create(new[] { ValueDefinition.Flag("luz.salao", ValueOrigin.Package, initial: true) });

        Assert.Equal(0, registry.IndexOf("jogo.velocidade_kmh"));
        Assert.True(registry.IndexOf(BuiltInValues.Odometer) > registry.IndexOf("jogo.parada_solicitada"));
        Assert.Equal(registry.Definitions.Count - 1, registry.IndexOf("luz.salao"));
        Assert.True(registry.GetFlag(registry.IndexOf("luz.salao")));
        Assert.Equal(20, registry.Get(registry.IndexOf(BuiltInValues.EngineTemperature)));
        Assert.Equal(-1, registry.IndexOf("nao.existe"));
    }

    [Fact]
    public void SetClampsNumbersAndNormalizesFlags()
    {
        StateRegistry registry = StateRegistry.Create(new[] { ValueDefinition.Number("nivel", ValueOrigin.Package, "%", 50, 0, 100) });
        int level = registry.IndexOf("nivel");
        int lights = registry.IndexOf("jogo.farol");

        registry.Set(level, 150);
        registry.Set(lights, 7);
        Assert.Equal(100, registry.Get(level));
        Assert.Equal(1, registry.Get(lights));

        registry.Set(level, double.NaN);
        registry.SetFlag(lights, false);
        Assert.Equal(100, registry.Get(level));
        Assert.False(registry.GetFlag(lights));
    }

    [Fact]
    public void ValuesReflectEverySet()
    {
        StateRegistry registry = StateRegistry.Create(Array.Empty<ValueDefinition>());
        var values = registry.Values;

        registry.Set(registry.IndexOf("jogo.rpm"), 1200);

        Assert.Equal(1200, values[registry.IndexOf("jogo.rpm")]);
    }

    [Fact]
    public void RepeatedNameThrows()
    {
        Assert.Throws<ArgumentException>(() => StateRegistry.Create(new[] { ValueDefinition.Flag("jogo.farol", ValueOrigin.Package) }));
    }

    [Theory]
    [InlineData(0, 10, 5)]
    [InlineData(20, 0, 10)]
    [InlineData(0, double.NaN, 1)]
    [InlineData(double.NaN, 0, 1)]
    public void InvalidDefinitionThrows(double initial, double minimum, double maximum)
    {
        ValueDefinition definition = ValueDefinition.Number("x", ValueOrigin.Package, "", initial, minimum, maximum);

        Assert.Throws<ArgumentException>(() => StateRegistry.Create(new[] { definition }));
    }
}
