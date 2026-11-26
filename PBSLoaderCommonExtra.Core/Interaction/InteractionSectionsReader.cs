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

    static readonly Dictionary<string, ButtonKind> Kinds = new() { ["alternar"] = ButtonKind.Toggle, ["pressionar"] = ButtonKind.Hold };
    static readonly Dictionary<string, GameAction> Actions = new()
    {
        ["partida"] = GameAction.Start, ["eletrica"] = GameAction.Electrics, ["freio_de_mao"] = GameAction.ParkingBrake,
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
        double? travel = reader.Number("curso_mm", required: false, 0, 50, 3);
        BlenderAxis? axis = reader.Choice("curso_eixo", required: false, Axes, new BlenderAxis(1, -1));
        reader.ReportUnknownKeys();
        if (node is null || title is null || kind is null || action is null || travel is null || axis is null) return null;

        bool valid = true;
        if (state is not null) valid &= CheckFlag(reader, registry, state);
        if (requires is not null) valid &= CheckExpression(reader, registry, "requer", requires);
        if (state is null && action == GameAction.None && evt is null)
        {
            reader.ReportAtSection(DiagnosticCodes.MissingRequired, "O botão precisa de \"estado\", \"acao\" ou \"evento\".");
            valid = false;
        }

        if (action == GameAction.Start && kind == ButtonKind.Toggle)
        {
            reader.ReportAt("tipo", DiagnosticCodes.InvalidValue, "A partida só funciona com tipo = \"pressionar\".");
            valid = false;
        }

        return valid ? new ButtonSection(node, title, kind.Value, state, action.Value, requires, blocked, travel.Value, axis.Value, evt) : null;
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

    static bool CheckExpression(SectionReader reader, StateRegistry registry, string key, string text)
    {
        if (Expression.Compile(text, registry, out ExpressionError? error) is not null) return true;
        reader.ReportAt(key, DiagnosticCodes.InvalidValue, $"Expressão inválida na coluna {error!.Column}: {error.Message}"
            + (error.Suggestion is null ? "" : $" {error.Suggestion}"));
        return false;
    }
}
