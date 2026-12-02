using System;
using System.Collections.Generic;
using System.Linq;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonExtra.Core.State.Expressions;
using PBSLoaderCommonExtra.Core.Toml;

namespace PBSLoaderCommonExtra.Core.Interaction;

/// <summary>Lê <c>[[botao]]</c> e <c>[[animar]]</c> do <c>pacote.toml</c>, conferindo estados e expressões.</summary>
internal static class InteractionSectionsReader
{
    public const string ButtonArrayName = "botao";
    public const string AnimationArrayName = "animar";
    public const string ClipArrayName = "clipe";
    public const string LightArrayName = "luz";

    static readonly Dictionary<string, LightKind> LightKinds = new()
    {
        ["ponto"] = LightKind.Point,
        ["spot"] = LightKind.Spot,
    };

    static readonly Dictionary<string, ButtonKind> Kinds = new()
    {
        ["alternar"] = ButtonKind.Toggle,
        ["pulso"] = ButtonKind.Pulse,
        ["pressionar"] = ButtonKind.Hold,
        ["giratorio"] = ButtonKind.Rotary,
    };
    static readonly Dictionary<string, GameAction> Actions = new()
    {
        ["partida"] = GameAction.Start,
        ["eletrica"] = GameAction.Electrics,
        ["freio_de_mao"] = GameAction.ParkingBrake,
        ["porta_d1"] = GameAction.DoorRight1,
        ["porta_d2"] = GameAction.DoorRight2,
        ["porta_d3"] = GameAction.DoorRight3,
        ["porta_d4"] = GameAction.DoorRight4,
        ["porta_d5"] = GameAction.DoorRight5,
        ["porta_d6"] = GameAction.DoorRight6,
        ["porta_e1"] = GameAction.DoorLeft1,
        ["porta_e2"] = GameAction.DoorLeft2,
        ["porta_e3"] = GameAction.DoorLeft3,
        ["porta_e4"] = GameAction.DoorLeft4,
        ["porta_e5"] = GameAction.DoorLeft5,
        ["porta_e6"] = GameAction.DoorLeft6,
        ["todas_as_portas"] = GameAction.AllDoors,
        ["farol_baixo"] = GameAction.LowBeam,
        ["farol_alto"] = GameAction.HighBeam,
        ["seta_esquerda"] = GameAction.LeftBlinker,
        ["seta_direita"] = GameAction.RightBlinker,
        ["pisca_alerta"] = GameAction.Hazard,
        ["luz_interna_1"] = GameAction.InteriorLight1,
        ["luz_interna_2"] = GameAction.InteriorLight2,
        ["luz_interna_3"] = GameAction.InteriorLight3,
        ["limpadores"] = GameAction.Wipers,
        ["limpadores_rapidos"] = GameAction.WipersFast,
        ["ar_condicionado"] = GameAction.AirConditioning,
        ["ar_ventilador"] = GameAction.AirConditioningFan,
        ["marcha_r"] = GameAction.GearReverse,
        ["marcha_n"] = GameAction.GearNeutral,
        ["marcha_d"] = GameAction.GearDrive,
        ["retarder_mais"] = GameAction.RetarderUp,
        ["retarder_menos"] = GameAction.RetarderDown,
        ["retarder_auto"] = GameAction.RetarderAuto,
        ["piloto_automatico"] = GameAction.CruiseControl,
        ["limitador"] = GameAction.SpeedLimiter,
        ["parada_solicitada"] = GameAction.StopRequest,
        ["buzina"] = GameAction.Horn,
        ["seletor_farol"] = GameAction.HeadlightSelector,
        ["seletor_limpador"] = GameAction.WiperSelector,
        ["seletor_marcha"] = GameAction.GearSelector,
    };
    static readonly Dictionary<string, AnimationKind> AnimationKinds = new()
    {
        ["girar"] = AnimationKind.Rotate, ["mover"] = AnimationKind.Move, ["mostrar"] = AnimationKind.Show,
    };
    static readonly Dictionary<string, BlenderAxis> Axes = new()
    {
        ["x"] = new(0, 1), ["y"] = new(1, 1), ["z"] = new(2, 1), ["-x"] = new(0, -1), ["-y"] = new(1, -1), ["-z"] = new(2, -1),
    };

    public static List<ClipSection> ReadClips(TomlDocument document, IReadOnlyList<ValueDefinition> values, string fileName,
        ICollection<PackageDiagnostic> diagnostics)
    {
        StateRegistry registry = StateRegistry.Create(values);
        var clips = new List<ClipSection>();
        foreach (TomlSection section in document.Sections.Where(s => s.Name == ClipArrayName && s.IsArrayItem))
        {
            var reader = new SectionReader(section, fileName, diagnostics);
            string? name = reader.String("nome", required: true);
            string? when = reader.String("quando", required: true);
            double? speed = reader.Number("velocidade", required: false, 0.05, 20, 1);
            reader.ReportUnknownKeys();
            if (name is null || when is null || speed is null || !CheckExpression(reader, registry, "quando", when)) continue;
            if (clips.Any(c => c.Name == name))
                reader.ReportAt("nome", DiagnosticCodes.DuplicateNode, $"O clipe \"{name}\" já está em outro [[clipe]].");
            else
                clips.Add(new ClipSection(name, when, speed.Value));
        }

        return clips;
    }

    public static List<LightSection> ReadLights(TomlDocument document, IReadOnlyList<ValueDefinition> values, string fileName,
        ICollection<PackageDiagnostic> diagnostics)
    {
        StateRegistry registry = StateRegistry.Create(values);
        var lights = new List<LightSection>();
        foreach (TomlSection section in document.Sections.Where(s => s.Name == LightArrayName && s.IsArrayItem))
        {
            var reader = new SectionReader(section, fileName, diagnostics);
            string? node = reader.String("no", required: true);
            LightKind? kind = reader.Choice("tipo", required: true, LightKinds);
            string? when = reader.String("quando", required: true);
            string? color = reader.String("cor", required: false) ?? "#FFFFFF";
            double? intensity = reader.Number("intensidade", required: false, 0.01, 50, 2.0);
            double defaultRange = kind == LightKind.Point ? 4.0 : 25.0;
            double? range = reader.Number("alcance_m", required: false, 0.2, 200, defaultRange);
            bool hasAngle = section.Entries.Any(e => e.Key == "angulo");
            double? angle = reader.Number("angulo", required: false, 5, 175, 60);
            bool hasDirection = section.Entries.Any(e => e.Key == "direcao");
            BlenderAxis? direction = hasDirection ? reader.Choice("direcao", required: true, Axes) : null;
            double? atmosphere = reader.Number("atmosfera", required: false, 0, 3, 1.0);
            reader.ReportUnknownKeys();
            if (node is null || kind is null || when is null || intensity is null || range is null || angle is null || atmosphere is null) continue;
            if (hasDirection && direction is null) continue;

            bool valid = CheckExpression(reader, registry, "quando", when);
            if (Screens.Rgba.Parse(color) is null)
            {
                reader.ReportAt("cor", DiagnosticCodes.InvalidValue, $"Cor inválida \"{color}\"; use o formato \"#RRGGBB\".");
                valid = false;
            }
            if (kind == LightKind.Point && hasAngle)
            {
                reader.ReportAt("angulo", DiagnosticCodes.InvalidValue, "\"angulo\" só vale para luz do tipo \"spot\".");
                valid = false;
            }
            if (kind == LightKind.Point && hasDirection)
            {
                reader.ReportAt("direcao", DiagnosticCodes.InvalidValue, "\"direcao\" só vale para luz do tipo \"spot\".");
                valid = false;
            }
            if (valid)
                lights.Add(new LightSection(node, kind.Value, when, color, intensity.Value, range.Value, angle.Value, direction, atmosphere.Value));
        }

        return lights;
    }

    public static (List<ButtonSection> Buttons, List<AnimationSection> Animations) Read(TomlDocument document,
        IReadOnlyList<ValueDefinition> values, string fileName, ICollection<PackageDiagnostic> diagnostics)
    {
        StateRegistry registry = StateRegistry.Create(values);
        var buttons = new List<ButtonSection>();
        foreach (TomlSection section in document.Sections.Where(s => s.Name == ButtonArrayName && s.IsArrayItem))
            if (ReadButton(new SectionReader(section, fileName, diagnostics), registry) is { } button) buttons.Add(button);

        var animations = new List<AnimationSection>();
        foreach (TomlSection section in document.Sections.Where(s => s.Name == AnimationArrayName && s.IsArrayItem))
            if (ReadAnimation(new SectionReader(section, fileName, diagnostics), registry) is { } animation) animations.Add(animation);
        return (buttons, animations);
    }

    static ButtonSection? ReadButton(SectionReader reader, StateRegistry registry)
    {
        string? node = reader.String("no", required: true);
        string? title = reader.String("nome", required: true);
        ButtonKind? kind = reader.Choice("tipo", required: true, Kinds);
        string? state = reader.String("estado", required: false);
        GameAction? action = reader.Choice("acao", required: false, Actions, GameAction.None);
        string? requires = reader.String("requer", required: false);
        string? blocked = reader.String("bloqueado", required: false);
        string? evt = reader.String("evento", required: false);
        bool rotary = kind == ButtonKind.Rotary;
        double? travel = reader.Number("curso_mm", required: false, 0, 50, rotary ? 0 : 3);
        BlenderAxis? axis = reader.Choice("curso_eixo", required: false, Axes, new BlenderAxis(1, -1));
        double? rotateDeg = reader.Number("giro_graus", required: false, -360, 360, rotary ? 45 : 0);
        BlenderAxis defaultRotateAxis = rotary ? new BlenderAxis(1, 1) : (rotateDeg is not null and not 0 ? new BlenderAxis(0, 1) : default);
        BlenderAxis? rotateAxis = reader.Choice("giro_eixo", required: false, Axes, defaultRotateAxis);
        int? positions = reader.Integer("posicoes", required: false, 2, 12, 3);
        reader.ReportUnknownKeys();
        if (node is null || title is null || kind is null || action is null || travel is null || axis is null
            || rotateDeg is null || rotateAxis is null || positions is null) return null;

        bool valid = true;
        if (state is not null) valid &= rotary ? CheckPackageParameter(reader, registry, state) : CheckFlag(reader, registry, state);
        if (requires is not null) valid &= CheckExpression(reader, registry, "requer", requires);
        if (state is null && action == GameAction.None && evt is null)
        {
            reader.ReportAtSection(DiagnosticCodes.MissingRequired, "O botão precisa de \"estado\", \"acao\" ou \"evento\".");
            valid = false;
        }

        if (action == GameAction.Start && kind != ButtonKind.Hold)
        {
            reader.ReportAt("tipo", DiagnosticCodes.InvalidValue, "A partida só funciona com tipo = \"pressionar\".");
            valid = false;
        }

        if (action == GameAction.Horn && kind != ButtonKind.Hold)
        {
            reader.ReportAt("tipo", DiagnosticCodes.InvalidValue, "A buzina só funciona com tipo = \"pressionar\".");
            valid = false;
        }

        bool isSelectorAction = action is GameAction.HeadlightSelector or GameAction.WiperSelector or GameAction.GearSelector;
        if (isSelectorAction && !rotary)
        {
            reader.ReportAt("tipo", DiagnosticCodes.InvalidValue, "Ações de seletor só funcionam com tipo = \"giratorio\".");
            valid = false;
        }

        return valid
            ? new ButtonSection(node, title, kind.Value, state, action.Value, requires, blocked,
                travel.Value, axis.Value, evt, rotateDeg.Value, rotateAxis.Value, positions.Value)
            : null;
    }

    static AnimationSection? ReadAnimation(SectionReader reader, StateRegistry registry)
    {
        string? node = reader.String("no", required: true);
        AnimationKind? kind = reader.Choice("tipo", required: true, AnimationKinds);
        string? value = reader.String("valor", required: true);
        bool show = kind == AnimationKind.Show;
        BlenderAxis? axis = reader.Choice("eixo", required: !show && kind is not null, Axes, new BlenderAxis(2, 1));
        IReadOnlyList<double>? input = reader.NumberList("de", required: !show && kind is not null, 2, 2, -1e9, 1e9) ?? (show ? new double[] { 0, 1 } : null);
        IReadOnlyList<double>? output = reader.NumberList("para", required: !show && kind is not null, 2, 2, -1e6, 1e6) ?? (show ? new double[] { 0, 1 } : null);
        double? smoothing = reader.Number("suavizar_s", required: false, 0, 10, show ? 0 : 0.2);
        reader.ReportUnknownKeys();
        if (node is null || kind is null || value is null || axis is null || input is null || output is null || smoothing is null) return null;

        bool valid = CheckExpression(reader, registry, "valor", value);
        if (input[0] == input[1])
        {
            reader.ReportAt("de", DiagnosticCodes.InvalidValue, "Os dois valores de \"de\" precisam ser diferentes.");
            valid = false;
        }

        return valid ? new AnimationSection(node, kind.Value, axis.Value, value, input[0], input[1], output[0], output[1], smoothing.Value) : null;
    }

    static bool CheckFlag(SectionReader reader, StateRegistry registry, string name)
    {
        int index = registry.IndexOf(name);
        ValueDefinition? definition = index >= 0 ? registry.Definitions[index] : null;
        if (definition is { Kind: ValueKind.Flag, Origin: ValueOrigin.Package }) return true;
        reader.ReportAt("estado", DiagnosticCodes.InvalidValue,
            definition is null ? $"O estado \"{name}\" não foi declarado em [[estado]]." : $"\"{name}\" não é um [[estado]] do pacote.");
        return false;
    }

    static bool CheckPackageParameter(SectionReader reader, StateRegistry registry, string name)
    {
        int index = registry.IndexOf(name);
        ValueDefinition? definition = index >= 0 ? registry.Definitions[index] : null;
        if (definition is { Kind: ValueKind.Number, Origin: ValueOrigin.Package }) return true;
        reader.ReportAt("estado", DiagnosticCodes.InvalidValue,
            definition is null ? $"O parâmetro \"{name}\" não foi declarado em [[parametro]]." : $"No tipo \"giratorio\", \"{name}\" precisa ser um [[parametro]] numérico do pacote.");
        return false;
    }

    static bool CheckExpression(SectionReader reader, StateRegistry registry, string key, string text)
    {
        if (Expression.Compile(text, registry, out ExpressionError? error) is not null) return true;
        reader.ReportAt(key, DiagnosticCodes.InvalidValue, $"Expressão inválida na coluna {error!.Column}: {error.Message}"
            + (error.Suggestion is null ? "" : $" {error.Suggestion}"));
        return false;
    }
}
