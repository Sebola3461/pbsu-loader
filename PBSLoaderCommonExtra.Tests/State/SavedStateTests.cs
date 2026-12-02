using System;
using System.Collections.Generic;
using System.Text.Json;
using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonExtra.Core.State.Persistence;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.State;

public class SavedStateTests
{
    static readonly DateTimeOffset Now = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);

    // Mesmas opções da gaveta da Utils (Salvos.Opcoes).
    static readonly JsonSerializerOptions GavetaOptions = new() { IncludeFields = true };

    static StateRegistry Registry() => StateRegistry.Create(new[]
    {
        ValueDefinition.Flag("luz.salao", ValueOrigin.Package, persist: true),
        ValueDefinition.Number("combustivel", ValueOrigin.Package, "%", 50, 0, 100, persist: true),
        ValueDefinition.Number("contador", ValueOrigin.Package, ""),
    });

    static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    static JsonElement ThroughGaveta(SavedState saved) =>
        JsonSerializer.SerializeToElement(saved, GavetaOptions);

    [Fact]
    public void CaptureKeepsOnlyPersistedFiniteValues()
    {
        StateRegistry registry = Registry();
        registry.Set(registry.IndexOf(BuiltInValues.Odometer), double.PositiveInfinity);
        registry.Set(registry.IndexOf("jogo.rpm"), 900);

        SavedState saved = SavedStateMapper.Capture(registry, Now);

        Assert.Equal(SavedState.CurrentFormat, saved.Format);
        Assert.Equal(Now.ToUnixTimeSeconds(), saved.SavedAtUnixSeconds);
        Assert.Equal(new[] { "combustivel", "combustivel.nivel", "eletrica.carga", "luz.salao", "motor.temperatura_c" }, new SortedSet<string>(saved.Values.Keys));
    }

    [Fact]
    public void RoundTripThroughTheGavetaRestoresValuesAndOfflineTime()
    {
        StateRegistry before = Registry();
        before.Set(before.IndexOf(BuiltInValues.Odometer), 2.25);
        before.Set(before.IndexOf(BuiltInValues.EngineTemperature), 85);
        before.SetFlag(before.IndexOf("luz.salao"), true);
        JsonElement stored = ThroughGaveta(SavedStateMapper.Capture(before, Now));

        StateRegistry after = Registry();
        RestoreResult result = SavedStateMapper.Restore(after, stored, Now.AddHours(2));

        Assert.True(stored.TryGetProperty("gravado_em", out _));
        Assert.Equal(RestoreStatus.Restored, result.Status);
        Assert.True(result.CanSave);
        Assert.Equal(6, result.Restored);
        Assert.Equal(7200, result.OfflineSeconds);
        Assert.Empty(result.IgnoredNames);
        Assert.Empty(result.InvalidNames);
        Assert.Equal(2.25, after.Get(after.IndexOf(BuiltInValues.Odometer)));
        Assert.Equal(85, after.Get(after.IndexOf(BuiltInValues.EngineTemperature)));
        Assert.True(after.GetFlag(after.IndexOf("luz.salao")));
    }

    [Fact]
    public void BadEntriesAreDroppedOneByOne()
    {
        StateRegistry registry = Registry();
        JsonElement saved = Json("""
            {"formato": 1, "gravado_em": 1, "valores": {
              "sumiu": 3, "contador": 7, "jogo.rpm": 800,
              "combustivel": 150, "onibus.odometro_km": "abc", "luz.salao": true, "motor.temperatura_c": 1e400 }}
            """);

        RestoreResult result = SavedStateMapper.Restore(registry, saved, Now);

        Assert.Equal(RestoreStatus.Restored, result.Status);
        Assert.Equal(1, result.Restored);
        Assert.Equal(new[] { "contador", "jogo.rpm", "sumiu" }, result.IgnoredNames);
        Assert.Equal(new[] { "luz.salao", "motor.temperatura_c", "onibus.odometro_km" }, result.InvalidNames);
        Assert.Equal(100, registry.Get(registry.IndexOf("combustivel")));
    }

    [Fact]
    public void RestoreStartsFromInitialValuesEvenOnAReusedRegistry()
    {
        StateRegistry registry = Registry();
        registry.Set(registry.IndexOf(BuiltInValues.Odometer), 500);
        registry.Set(registry.IndexOf("combustivel"), 10);

        RestoreResult result = SavedStateMapper.Restore(registry, default, Now);

        Assert.Equal(RestoreStatus.Fresh, result.Status);
        Assert.Equal(0, result.Restored);
        Assert.Empty(result.IgnoredNames);
        Assert.Equal(0, result.OfflineSeconds);
        Assert.Equal(0, registry.Get(registry.IndexOf(BuiltInValues.Odometer)));
        Assert.Equal(50, registry.Get(registry.IndexOf("combustivel")));
    }

    [Theory]
    [InlineData("[1, 2]")]
    [InlineData("{\"valores\": {\"combustivel\": 10}}")]
    [InlineData("{\"formato\": 0, \"valores\": {\"combustivel\": 10}}")]
    [InlineData("{\"formato\": \"1\", \"valores\": {\"combustivel\": 10}}")]
    [InlineData("{\"formato\": 1.5}")]
    public void UnreadableSaveStartsFromInitialValues(string text)
    {
        StateRegistry registry = Registry();

        RestoreResult result = SavedStateMapper.Restore(registry, Json(text), Now);

        Assert.Equal(RestoreStatus.Unreadable, result.Status);
        Assert.True(result.CanSave);
        Assert.Equal(50, registry.Get(registry.IndexOf("combustivel")));
    }

    [Fact]
    public void NewerFormatIsNotReadNorOverwritten()
    {
        StateRegistry registry = Registry();

        RestoreResult result = SavedStateMapper.Restore(registry, Json("{\"formato\": 2, \"valores\": {\"combustivel\": 10}}"), Now);

        Assert.Equal(RestoreStatus.FormatTooNew, result.Status);
        Assert.False(result.CanSave);
        Assert.Equal(50, registry.Get(registry.IndexOf("combustivel")));
    }

    [Theory]
    [InlineData("\"gravado_em\": 3600", 3600)]
    [InlineData("\"gravado_em\": 0", 0)]
    [InlineData("\"gravado_em\": \"ontem\"", 0)]
    [InlineData("\"valores\": []", 0)]
    public void OfflineTimeNeedsAValidTimestamp(string field, double expectedWhenSavedAnHourAgo)
    {
        string text = "{\"formato\": 1, " + field.Replace("3600", (Now.ToUnixTimeSeconds() - 3600).ToString()) + "}";

        Assert.Equal(expectedWhenSavedAnHourAgo, SavedStateMapper.Restore(Registry(), Json(text), Now).OfflineSeconds);
    }

    [Theory]
    [InlineData(3600, 0)]
    [InlineData(-90L * 24 * 3600, 30.0 * 24 * 3600)]
    public void OfflineTimeIsClamped(long savedSecondsAfterNow, double expected)
    {
        JsonElement saved = Json($"{{\"formato\": 1, \"gravado_em\": {Now.ToUnixTimeSeconds() + savedSecondsAfterNow}}}");

        Assert.Equal(expected, SavedStateMapper.Restore(Registry(), saved, Now).OfflineSeconds);
    }
}
