using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PBSLoaderCommonExtra.Core.Conversion;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Interaction;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonExtra.Tests.Gltf;
using PBSLoaderCommonExtra.Tests.Manifest;
using Xunit;

namespace PBSLoaderCommonExtra.Tests.Interaction;

public class InteractionTests
{
    const string Panel = """

        [[estado]]
        nome = "painel.chave"
        salvar = true

        [[parametro]]
        nome = "painel.nivel"

        [[botao]]
        no = "Botao.Chave"
        nome = "Chave geral"
        tipo = "alternar"
        estado = "painel.chave"

        [[botao]]
        no = "Botao.Partida"
        nome = "Partida"
        tipo = "pressionar"
        acao = "partida"
        requer = "painel.chave e jogo.freio_de_mao"
        bloqueado = "Puxe o freio"
        curso_mm = 5
        curso_eixo = "z"

        [[animar]]
        no = "Ponteiro"
        tipo = "girar"
        eixo = "y"
        valor = "motor.temperatura_c"
        de = [40, 120]
        para = [-100, 100]

        [[animar]]
        no = "Luz"
        tipo = "mostrar"
        valor = "painel.chave"
        """;

    static ManifestReadResult Read(string extra)
    {
        using var folder = new PackageFolder();
        folder.WriteManifest(PackageFolder.ValidManifest + extra);
        return PackageManifestReader.Read(folder.Path);
    }

    static PackageDiagnostic Error(string extra, string fragment)
    {
        ManifestReadResult result = Read(extra);
        Assert.False(result.Succeeded);
        return Assert.Single(result.Diagnostics, d => d.Message.Contains(fragment));
    }

    static StateRegistry Registry() => StateRegistry.Create(new[]
    {
        ValueDefinition.Flag("painel.chave", ValueOrigin.Package),
    });

    static ButtonSection Hold(string? requires = null, string? blocked = null, GameAction action = GameAction.Start, string? state = null) =>
        new("B", "Partida", ButtonKind.Hold, state, action, requires, blocked, 4, new BlenderAxis(1, -1));

    [Fact]
    public void PanelSectionsAreRead()
    {
        ManifestReadResult result = Read(Panel);

        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.Equal(new ButtonSection("Botao.Chave", "Chave geral", ButtonKind.Toggle, "painel.chave", GameAction.None, null, null, 3, new BlenderAxis(1, -1)),
            result.Manifest!.Buttons![0]);
        Assert.Equal(new ButtonSection("Botao.Partida", "Partida", ButtonKind.Hold, null, GameAction.Start, "painel.chave e jogo.freio_de_mao",
            "Puxe o freio", 5, new BlenderAxis(2, 1)), result.Manifest.Buttons[1]);
        Assert.Equal(new AnimationSection("Ponteiro", AnimationKind.Rotate, new BlenderAxis(1, 1), "motor.temperatura_c", 40, 120, -100, 100, 0.2),
            result.Manifest.Animations![0]);
        Assert.Equal(new AnimationSection("Luz", AnimationKind.Show, new BlenderAxis(2, 1), "painel.chave", 0, 1, 0, 1, 0),
            result.Manifest.Animations[1]);
    }

    [Fact]
    public void WithoutPanelTheListsAreEmpty()
    {
        PackageManifest manifest = Read("").Manifest!;

        Assert.Empty(manifest.Buttons!);
        Assert.Empty(manifest.Animations!);
    }

    [Theory]
    [InlineData("\n[[botao]]\nno = \"X\"\nnome = \"X\"\ntipo = \"alternar\"\nestado = \"nao.existe\"", "não foi declarado")]
    [InlineData("\n[[botao]]\nno = \"X\"\nnome = \"X\"\ntipo = \"alternar\"\nestado = \"motor.temperatura_c\"", "não é um [[estado]] do pacote")]
    [InlineData("\n[[botao]]\nno = \"X\"\nnome = \"X\"\ntipo = \"alternar\"\nestado = \"painel.nivel\"", "não é um [[estado]] do pacote")]
    [InlineData("\n[[botao]]\nno = \"X\"\nnome = \"X\"\ntipo = \"alternar\"", "precisa de \"estado\", \"acao\" ou \"evento\"")]
    [InlineData("\n[[botao]]\nno = \"X\"\nnome = \"X\"\ntipo = \"alternar\"\nacao = \"partida\"", "tipo = \\\"pressionar\\\"")]
    [InlineData("\n[[botao]]\nno = \"X\"\nnome = \"X\"\ntipo = \"alternar\"\nacao = \"eletrica\"\nrequer = \"painel.chav\"", "Expressão inválida")]
    [InlineData("\n[[botao]]\nno = \"X\"\nnome = \"X\"\ntipo = \"segurar\"\nacao = \"eletrica\"", "não aceita")]
    [InlineData("\n[[animar]]\nno = \"X\"\ntipo = \"girar\"\nvalor = \"jogo.rpm\"\neixo = \"y\"\nde = [1, 1]\npara = [0, 90]", "precisam ser diferentes")]
    [InlineData("\n[[animar]]\nno = \"X\"\ntipo = \"girar\"\nvalor = \"jogo.rpm\"", "Falta \"eixo\"")]
    [InlineData("\n[[animar]]\nno = \"X\"\ntipo = \"mostrar\"\nvalor = \"jogo.rpm +\"", "Expressão inválida")]
    [InlineData("\n[[botao]]\nno = \"Roda.DE\"\nnome = \"X\"\ntipo = \"alternar\"\nacao = \"eletrica\"", "já é uma peça do ônibus")]
    [InlineData("\n[[botao]]\nno = \"X\"\nnome = \"X\"\ntipo = \"alternar\"\nacao = \"eletrica\"\n\n[[animar]]\nno = \"X\"\ntipo = \"mostrar\"\nvalor = \"1\"", "mais de um")]
    [InlineData("\n[[botao]]\nno = \"Banco.Botao\"\nnome = \"X\"\ntipo = \"alternar\"\nacao = \"eletrica\"", "prefixo dos bancos")]
    public void InvalidPanelIsReported(string extra, string fragment)
    {
        string text = extra.Replace("\\\"", "\"");
        string declared = "\n[[estado]]\nnome = \"painel.chav0\"\n\n[[parametro]]\nnome = \"painel.nivel\"\n";
        Error(declared + text, fragment.Replace("\\\"", "\""));
    }

    [Fact]
    public void ManifestErrorsSkipThePanel()
    {
        ManifestReadResult result = Read("\n[[estado]]\nnome = \"1x\"\n" + Panel.Replace("[[estado]]\nnome = \"painel.chave\"\nsalvar = true", ""));

        Assert.False(result.Succeeded);
        Assert.DoesNotContain(result.Diagnostics, d => d.Message.Contains("botão"));
    }

    [Fact]
    public void ToggleFlipsTheStateAndLatchesDownWhileOn()
    {
        StateRegistry registry = Registry();
        var button = new ButtonLogic(new ButtonSection("B", "Chave", ButtonKind.Toggle, "painel.chave", GameAction.None, null, null, 3, new BlenderAxis(1, -1)), registry);

        Assert.Null(button.Press());
        Assert.True(button.On);
        Assert.Equal(1, button.Step(0.1));
        Assert.Equal(1, button.Step(0.5));
        Assert.Null(button.Release());
        button.Press();
        Assert.False(button.On);
        Assert.Equal(0, button.Step(0.1));
    }

    [Fact]
    public void PulseFlashesDownAndBouncesBack()
    {
        StateRegistry registry = Registry();
        var button = new ButtonLogic(new ButtonSection("B", "Campainha", ButtonKind.Pulse, "painel.chave", GameAction.StopRequest, null, null, 3, new BlenderAxis(1, -1)), registry);

        Assert.Equal(new ButtonEffect(GameAction.StopRequest, true), button.Press());
        Assert.True(button.On);
        Assert.Equal(1, button.Step(0.1));
        Assert.Equal(1, button.Step(0.03));
        Assert.Equal(0, button.Step(0.1));
        Assert.Null(button.Release());
    }

    [Fact]
    public void HoldSendsTheActionWhilePressedAndSetsTheState()
    {
        StateRegistry registry = Registry();
        var button = new ButtonLogic(Hold(state: "painel.chave"), registry);

        Assert.Equal(new ButtonEffect(GameAction.Start, true), button.Press());
        Assert.True(button.Held);
        Assert.True(button.On);
        Assert.Equal(0.5, button.Step(0.03), 6);
        Assert.Equal(new ButtonEffect(GameAction.Start, false), button.Release());
        Assert.False(button.On);
        Assert.Null(button.Release());
    }

    [Fact]
    public void LockBlocksAndExplains()
    {
        StateRegistry registry = Registry();
        var withText = new ButtonLogic(Hold("painel.chave", "Ligue a chave"), registry);
        var withoutText = new ButtonLogic(Hold("painel.chave"), registry);

        Assert.Equal(new ButtonCheck(false, "Ligue a chave"), withText.Check());
        Assert.Equal(new ButtonCheck(false, "Requer: painel.chave"), withoutText.Check());
        Assert.Null(withText.Press());
        Assert.False(withText.Held);

        registry.SetFlag(registry.IndexOf("painel.chave"), true);
        Assert.Equal(new ButtonCheck(true, null), withText.Check());
        Assert.NotNull(withText.Press());
    }

    [Fact]
    public void InvalidStepKeepsTheDepth()
    {
        var button = new ButtonLogic(Hold(), Registry());
        button.Press();
        button.Step(0.03);

        Assert.Equal(0.5, button.Step(double.NaN), 6);
        Assert.Equal(0.5, button.Step(0), 6);
    }

    [Fact]
    public void LogicRejectsUnknownStateOrExpression()
    {
        Assert.Throws<ArgumentException>(() => new ButtonLogic(Hold(state: "nada"), Registry()));
        Assert.Throws<ArgumentException>(() => new ButtonLogic(Hold("nada +"), Registry()));
        Assert.Throws<ArgumentException>(() => new AnimationLogic(
            new AnimationSection("A", AnimationKind.Show, new BlenderAxis(0, 1), "nada", 0, 1, 0, 1, 0), Registry()));
    }

    [Fact]
    public void NeedleMapsClampsAndSmooths()
    {
        StateRegistry registry = Registry();
        int temperature = registry.IndexOf(BuiltInValues.EngineTemperature);
        var needle = new AnimationLogic(new AnimationSection("P", AnimationKind.Rotate, new BlenderAxis(1, 1), "motor.temperatura_c", 40, 120, -100, 100, 1), registry);

        registry.Set(temperature, 80);
        Assert.Equal(0, needle.Step(0.02), 6);
        registry.Set(temperature, 200);
        Assert.Equal(100 * (1 - Math.Exp(-1)), needle.Step(1), 6);
        Assert.Equal(needle.Output, needle.Step(double.NaN));
        registry.Set(temperature, 0);
        needle.Step(100);
        Assert.Equal(-100, needle.Output, 3);
    }

    [Fact]
    public void ShowAndUnsmoothedMoveFollowImmediately()
    {
        StateRegistry registry = Registry();
        var light = new AnimationLogic(new AnimationSection("L", AnimationKind.Show, new BlenderAxis(0, 1), "painel.chave", 0, 1, 0, 1, 0), registry);
        var lever = new AnimationLogic(new AnimationSection("M", AnimationKind.Move, new BlenderAxis(0, 1), "painel.chave", 0, 1, 0, 20, 0), registry);

        Assert.Equal(0, light.Step(0.02));
        registry.SetFlag(registry.IndexOf("painel.chave"), true);
        Assert.Equal(1, light.Step(0.02));
        Assert.Equal(20, lever.Step(0.02));
    }

    [Fact]
    public void NonFiniteInputKeepsTheLastOutput()
    {
        StateRegistry registry = Registry();
        var needle = new AnimationLogic(new AnimationSection("P", AnimationKind.Rotate, new BlenderAxis(1, 1), "1 / 0", 0, 1, 0, 1, 0), registry);

        Assert.Equal(0, needle.Step(0.02));
    }

    [Theory]
    [InlineData(0, 1, 1, 0, 0)]
    [InlineData(1, 1, 0, 0, 1)]
    [InlineData(2, 1, 0, 1, 0)]
    [InlineData(1, -1, 0, 0, -1)]
    public void BlenderAxesMapToUnity(int index, int sign, float x, float y, float z)
    {
        Assert.Equal(new Vector3(x, y, z), BlenderAxes.ToUnity(new BlenderAxis(index, sign)));
        Assert.Equal(-1, BlenderAxes.RotationSign);
    }

    [Fact]
    public void ConverterRequiresThePanelNodes()
    {
        using var folder = new PackageFolder();
        folder.WriteManifest(PackageFolder.ValidManifest + Panel);
        PackageManifest manifest = PackageManifestReader.Read(folder.Path).Manifest!;
        TestGlb glb = SampleBus.Glb();
        glb.Node("Botao.Chave", new[] { 0f, 1f, 5f }, withMesh: true);
        glb.Node("Ponteiro", new[] { 0f, 1f, 5f });
        glb.Node("Luz", new[] { 0f, 1f, 5f });

        ConversionResult result = ModelConverter.Convert(manifest, glb.Build());

        PackageDiagnostic missing = Assert.Single(result.Diagnostics, d => d.Code == DiagnosticCodes.NodeNotFound);
        Assert.Contains("Botao.Partida", missing.Message);

        glb.Node("Botao.Partida", new[] { 0f, 1f, 5f });
        Assert.True(ModelConverter.Convert(manifest, glb.Build()).Succeeded);
    }

    const string Clip = "\n[[clipe]]\nnome = \"Tampa\"\nquando = \"painel.chave\"\nvelocidade = 2\n";

    [Fact]
    public void ClipsAreRead()
    {
        ManifestReadResult result = Read(Panel + Clip);

        Assert.Equal(new ClipSection("Tampa", "painel.chave", 2), Assert.Single(result.Manifest!.Clips!));
    }

    [Theory]
    [InlineData("\n[[clipe]]\nnome = \"A\"\nquando = \"painel.chave +\"", "Expressão inválida")]
    [InlineData("\n[[clipe]]\nnome = \"A\"\nquando = \"1\"\n\n[[clipe]]\nnome = \"A\"\nquando = \"0\"", "já está em outro")]
    [InlineData("\n[[clipe]]\nnome = \"A\"", "Falta \"quando\"")]
    public void InvalidClipsAreReported(string extra, string fragment)
    {
        ManifestReadResult result = Read(Panel + extra);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains(fragment));
    }

    [Fact]
    public void ClipSnapsFirstThenPlaysEachChange()
    {
        StateRegistry registry = Registry();
        var clip = new ClipLogic(new ClipSection("Tampa", "painel.chave", 2), registry);

        Assert.Equal(-2, clip.Update(out bool snap));
        Assert.True(snap);
        Assert.Null(clip.Update(out snap));
        registry.SetFlag(registry.IndexOf("painel.chave"), true);
        Assert.Equal(2, clip.Update(out snap));
        Assert.False(snap);
        Assert.Throws<ArgumentException>(() => new ClipLogic(new ClipSection("T", "nada", 1), registry));
    }

    [Fact]
    public void ConverterRequiresTheClipsWithSuggestion()
    {
        using var folder = new PackageFolder();
        folder.WriteManifest(PackageFolder.ValidManifest + "\n[[estado]]\nnome = \"painel.chave\"\n\n[[clipe]]\nnome = \"AbrirTampa\"\nquando = \"painel.chave\"\n");
        PackageManifest manifest = PackageManifestReader.Read(folder.Path).Manifest!;
        TestGlb glb = SampleBus.Glb();
        var animation = new System.Text.Json.Nodes.JsonObject
        {
            ["name"] = "AbrirTampas", ["channels"] = new System.Text.Json.Nodes.JsonArray(), ["samplers"] = new System.Text.Json.Nodes.JsonArray(),
        };
        glb.Json["animations"] = new System.Text.Json.Nodes.JsonArray(animation);

        PackageDiagnostic missing = Assert.Single(ModelConverter.Convert(manifest, glb.Build()).Diagnostics, d => d.Code == DiagnosticCodes.NodeNotFound);
        Assert.Equal("Você quis dizer \"AbrirTampas\"?", missing.Suggestion);

        animation["name"] = "AbrirTampa";
        Assert.True(ModelConverter.Convert(manifest, glb.Build()).Succeeded);
        Assert.Single(ModelConverter.Convert(manifest, SampleBus.Glb().Build()).Diagnostics, d => d.Code == DiagnosticCodes.NodeNotFound);
    }

    [Theory]
    [InlineData("porta_d1", GameAction.DoorRight1)]
    [InlineData("porta_d6", GameAction.DoorRight6)]
    [InlineData("porta_e1", GameAction.DoorLeft1)]
    [InlineData("todas_as_portas", GameAction.AllDoors)]
    [InlineData("farol_baixo", GameAction.LowBeam)]
    [InlineData("farol_alto", GameAction.HighBeam)]
    [InlineData("seta_esquerda", GameAction.LeftBlinker)]
    [InlineData("seta_direita", GameAction.RightBlinker)]
    [InlineData("pisca_alerta", GameAction.Hazard)]
    [InlineData("luz_interna_1", GameAction.InteriorLight1)]
    [InlineData("luz_interna_3", GameAction.InteriorLight3)]
    [InlineData("limpadores", GameAction.Wipers)]
    [InlineData("ar_condicionado", GameAction.AirConditioning)]
    [InlineData("marcha_d", GameAction.GearDrive)]
    [InlineData("retarder_mais", GameAction.RetarderUp)]
    [InlineData("piloto_automatico", GameAction.CruiseControl)]
    [InlineData("parada_solicitada", GameAction.StopRequest)]
    public void BuiltInGameActionsAndInteriorLightsAreAccepted(string actionName, GameAction expected)
    {
        ManifestReadResult result = Read($"""

            [[botao]]
            no = "Botao.Acao"
            nome = "Ação"
            tipo = "pulso"
            acao = "{actionName}"

            [[animar]]
            no = "Luz.Salao"
            tipo = "mostrar"
            valor = "jogo.luz_interna_1 ou jogo.luz_interna_2 ou jogo.luz_interna_3"
            """);

        Assert.True(result.Succeeded, string.Join("; ", result.Diagnostics));
        Assert.Equal(expected, Assert.Single(result.Manifest!.Buttons!).Action);
        Assert.Equal(ButtonKind.Pulse, result.Manifest.Buttons![0].Kind);
        Assert.Single(result.Manifest.Animations!);
    }

    [Fact]
    public void HornRequiresHoldAndAcceptsPress()
    {
        Error("\n[[botao]]\nno = \"B\"\nnome = \"Buzina\"\ntipo = \"pulso\"\nacao = \"buzina\"", "tipo = \"pressionar\"");
        ManifestReadResult ok = Read("\n[[botao]]\nno = \"B\"\nnome = \"Buzina\"\ntipo = \"pressionar\"\nacao = \"buzina\"");
        Assert.True(ok.Succeeded, string.Join("; ", ok.Diagnostics));
        Assert.Equal(GameAction.Horn, Assert.Single(ok.Manifest!.Buttons!).Action);
    }

    [Fact]
    public void ExternalSyncUpdatesLatchedToggleStateAndRegistry()
    {
        StateRegistry registry = Registry();
        int key = registry.IndexOf("painel.chave");

        var local = new ButtonLogic(new ButtonSection("B1", "Farol", ButtonKind.Toggle, null, GameAction.LowBeam, null, null, 3, new BlenderAxis(1, -1)), registry);
        local.Step(0.5, externalOn: true);
        Assert.True(local.On);
        Assert.Equal(1, local.Depth);
        local.Press(externalOn: true);
        Assert.False(local.On);

        var withState = new ButtonLogic(new ButtonSection("B2", "Farol", ButtonKind.Toggle, "painel.chave", GameAction.LowBeam, null, null, 3, new BlenderAxis(1, -1)), registry);
        withState.Step(0.5, externalOn: true);
        Assert.True(withState.On);
        Assert.True(registry.GetFlag(key));
        withState.Step(0.5, externalOn: false);
        Assert.False(withState.On);
        Assert.False(registry.GetFlag(key));
    }

    [Fact]
    public void ExternalRotaryPositionSyncsAndClampsRegistryState()
    {
        StateRegistry registry = StateRegistry.Create(new[] { ValueDefinition.Number("painel.estagio", ValueOrigin.Package, "", 0, 0, 2) });
        int stage = registry.IndexOf("painel.estagio");
        var rotary = new ButtonLogic(
            new ButtonSection("B", "Farol", ButtonKind.Rotary, "painel.estagio", GameAction.HeadlightSelector, null, null, 0, new BlenderAxis(2, -1), Positions: 3),
            registry);

        rotary.Step(1.0, externalPosition: 2);
        Assert.Equal(2, rotary.Position);
        Assert.Equal(2, registry.Values[stage]);
        Assert.Equal(2, rotary.Depth, 4);

        rotary.Step(1.0, externalPosition: 9);
        Assert.Equal(2, rotary.Position);
        rotary.Step(1.0, externalPosition: 0);
        Assert.Equal(0, rotary.Position);
        Assert.Equal(0, registry.Values[stage]);
    }
}
