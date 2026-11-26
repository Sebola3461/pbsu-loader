using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonExtra.Core.Text;
using PBSLoaderCommonExtra.Core.Toml;

namespace PBSLoaderCommonExtra.Core.Manifest;

/// <summary>Resultado da leitura do <c>pacote.toml</c>.</summary>
/// <param name="Manifest">O pacote, ou null se houve erro.</param>
/// <param name="Diagnostics">Todos os problemas encontrados, não só o primeiro.</param>
public sealed record ManifestReadResult(PackageManifest? Manifest, IReadOnlyList<PackageDiagnostic> Diagnostics)
{
    /// <summary>O pacote foi lido sem erro.</summary>
    public bool Succeeded => Manifest is not null;
}

/// <summary>Lê e valida o <c>pacote.toml</c> de um ônibus Extra.</summary>
public static class PackageManifestReader
{
    /// <summary>Nome do arquivo na pasta do pacote.</summary>
    public const string FileName = "pacote.toml";

    /// <summary>Versão do formato que esta versão do Extra entende.</summary>
    public const int SupportedFormat = 1;

    /// <summary>Tamanho máximo do arquivo, em bytes.</summary>
    public const int MaxFileBytes = TomlFiles.MaxFileBytes;

    const int MaxDoorsPerSide = 6;

    static readonly Regex IdPattern = new("^[a-z0-9][a-z0-9-]{1,62}[a-z0-9]$", RegexOptions.CultureInvariant);

    /// <summary>O id segue a regra do <c>pacote.toml</c>; serve também para ids lidos de outros arquivos.</summary>
    public static bool IsValidId(string? id) => id is not null && IdPattern.IsMatch(id);
    static readonly Regex VersionPattern = new(@"^\d+\.\d+\.\d+$", RegexOptions.CultureInvariant);

    static readonly Dictionary<string, ModelFront> Fronts = new() { ["+z"] = ModelFront.PositiveZ, ["-z"] = ModelFront.NegativeZ };
    static readonly Dictionary<string, ChassisType> ChassisTypes = new()
    {
        ["rigido"] = ChassisType.Rigid, ["articulado"] = ChassisType.Articulated, ["biarticulado"] = ChassisType.BiArticulated,
    };
    static readonly Dictionary<string, Traction> Tractions = new() { ["empurrador"] = Traction.Pusher, ["puxador"] = Traction.Puller };
    static readonly Dictionary<string, VehicleSide> Sides = new() { ["direito"] = VehicleSide.Right, ["esquerdo"] = VehicleSide.Left };
    static readonly Dictionary<string, DoorUse> DoorUses = new()
    {
        ["entrada"] = DoorUse.Entrance, ["saida"] = DoorUse.Exit, ["ambas"] = DoorUse.Both,
    };

    static readonly string[] TableNames = { "modelo", "chassi", "rodas", "volante", "bancos" };
    const string DoorsArrayName = "portas";
    const string StateArrayName = "estado";
    const string ParameterArrayName = "parametro";
    const string PartsArrayName = "parte";
    static readonly string[] ArrayNames =
    {
        DoorsArrayName, StateArrayName, ParameterArrayName, PartsArrayName,
        Interaction.InteractionSectionsReader.ButtonArrayName, Interaction.InteractionSectionsReader.AnimationArrayName,
        Interaction.InteractionSectionsReader.ClipArrayName, Screens.ScreenSectionsReader.ArrayName,
    };
    static readonly Regex ValueNamePattern = new(@"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)*$", RegexOptions.CultureInvariant);

    /// <summary>Lê o <c>pacote.toml</c> de <paramref name="packageDirectory"/>.</summary>
    public static ManifestReadResult Read(string packageDirectory)
    {
        var diagnostics = new List<PackageDiagnostic>();
        string? text = TomlFiles.ReadText(Path.Combine(packageDirectory, FileName), FileName, diagnostics, out bool missing);
        if (missing)
            return Fail(new PackageDiagnostic(DiagnosticCodes.FileNotFound, DiagnosticSeverity.Error, FileName, 0, 0,
                $"O pacote não tem {FileName}."));
        return text is null ? new ManifestReadResult(null, diagnostics) : Parse(text, packageDirectory);
    }

    /// <summary>Lê o conteúdo de um <c>pacote.toml</c>; <paramref name="packageDirectory"/> resolve o caminho do modelo.</summary>
    /// <exception cref="ArgumentException"><paramref name="packageDirectory"/> vazio.</exception>
    public static ManifestReadResult Parse(string text, string packageDirectory)
    {
        if (string.IsNullOrWhiteSpace(packageDirectory))
            throw new ArgumentException("A pasta do pacote é obrigatória.", nameof(packageDirectory));

        var diagnostics = new List<PackageDiagnostic>();
        TomlDocument? document = TomlDocumentParser.Parse(text, FileName, diagnostics);
        if (document is null) return new ManifestReadResult(null, diagnostics);

        var root = new SectionReader(document.Root, FileName, diagnostics);
        int? format = root.Integer("formato", required: true);
        if (!CheckFormat(format, root)) return new ManifestReadResult(null, diagnostics);

        string? id = root.String("id", required: true);
        string? name = root.String("nome", required: true);
        string? author = root.String("autor", required: true);
        string? version = root.String("versao", required: true);
        root.ReportUnknownKeys();
        CheckPattern(id, IdPattern, root, "id", "só letras minúsculas sem acento, números e hífen, de 3 a 64 caracteres");
        if (name is not null && name.Any(char.IsControl))
            root.ReportAt("nome", DiagnosticCodes.InvalidValue, "\"nome\" não pode ter quebra de linha nem caractere de controle.");
        CheckPattern(version, VersionPattern, root, "versao", "no formato 1.0.0");

        var tables = CollectTables(document, diagnostics);
        ModelSection? model = ReadModel(Required(tables, "modelo", diagnostics), packageDirectory, diagnostics);
        ChassisSection? chassis = ReadChassis(Required(tables, "chassi", diagnostics), diagnostics);
        WheelsSection? wheels = ReadWheels(Required(tables, "rodas", diagnostics), diagnostics);
        SteeringWheelSection? steering = Optional(tables, "volante") is { } s ? ReadSteeringWheel(s, diagnostics) : null;
        SeatsSection? seats = Optional(tables, "bancos") is { } b ? ReadSeats(b, diagnostics) : null;
        List<DoorSection> doors = ReadDoors(document, diagnostics);
        List<PartSection> parts = ReadParts(document, chassis, diagnostics);
        List<ValueDefinition> values = ValueSectionsReader.Read(document, StateArrayName, ParameterArrayName, ValueNamePattern, diagnostics);

        var (buttons, animations) = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error)
            ? (new List<Interaction.ButtonSection>(), new List<Interaction.AnimationSection>())
            : Interaction.InteractionSectionsReader.Read(document, values, FileName, diagnostics);
        List<Interaction.ClipSection> clips = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error)
            ? new List<Interaction.ClipSection>()
            : Interaction.InteractionSectionsReader.ReadClips(document, values, FileName, diagnostics);
        List<Screens.ScreenSection> screens = Screens.ScreenSectionsReader.Read(document, packageDirectory, FileName, diagnostics);

        CheckDuplicateNodes(wheels, steering, doors, seats, parts, diagnostics);
        CheckInteractionNodes(buttons, animations, screens, wheels, steering, doors, seats, parts, diagnostics);

        bool hasErrors = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
        if (hasErrors || model is null || chassis is null || wheels is null)
            return new ManifestReadResult(null, diagnostics);

        var manifest = new PackageManifest(format!.Value, id!, name!, author!, version!, model, chassis, wheels, steering, doors, seats, values, parts, buttons, animations, clips, screens);
        return new ManifestReadResult(manifest, diagnostics);
    }

    static ManifestReadResult Fail(PackageDiagnostic diagnostic) => new(null, new[] { diagnostic });

    static bool CheckFormat(int? format, SectionReader root)
    {
        if (format is null || format == SupportedFormat) return true;
        root.ReportAt("formato", DiagnosticCodes.UnsupportedFormat,
            $"Formato {format} não é suportado por esta versão do Extra (ela lê o formato {SupportedFormat}). Atualize o Extra.");
        return false;
    }

    static void CheckPattern(string? value, Regex pattern, SectionReader reader, string key, string rule)
    {
        if (value is null || pattern.IsMatch(value)) return;
        reader.ReportAt(key, DiagnosticCodes.InvalidValue, $"\"{key}\" precisa ser {rule}.");
    }

    static Dictionary<string, TomlSection> CollectTables(TomlDocument document, ICollection<PackageDiagnostic> diagnostics) =>
        TomlFiles.CollectTables(document, FileName, TableNames, ArrayNames, diagnostics);

    static TomlSection? Required(Dictionary<string, TomlSection> tables, string name, ICollection<PackageDiagnostic> diagnostics) =>
        TomlFiles.Required(tables, name, FileName, diagnostics);

    static TomlSection? Optional(Dictionary<string, TomlSection> tables, string name) => TomlFiles.Optional(tables, name);

    static ModelSection? ReadModel(TomlSection? section, string packageDirectory, ICollection<PackageDiagnostic> diagnostics)
    {
        if (section is null) return null;
        var reader = new SectionReader(section, FileName, diagnostics);
        string? file = reader.String("arquivo", required: true);
        ModelFront? front = reader.Choice("frente", required: false, Fronts, ModelFront.PositiveZ);
        reader.ReportUnknownKeys();
        if (file is null || front is null || !CheckModelFile(file, packageDirectory, reader)) return null;
        return new ModelSection(file, front.Value);
    }

    static bool CheckModelFile(string file, string packageDirectory, SectionReader reader)
    {
        if (!file.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
        {
            reader.ReportAt("arquivo", DiagnosticCodes.InvalidValue, "O modelo precisa ser um arquivo .glb.");
            return false;
        }

        if (!IsInsideDirectory(file, packageDirectory))
        {
            reader.ReportAt("arquivo", DiagnosticCodes.UnsafePath,
                "O caminho do modelo precisa ser relativo e ficar dentro da pasta do pacote (sem \"..\" nem unidade).");
            return false;
        }

        if (File.Exists(Path.Combine(packageDirectory, file))) return true;
        reader.ReportAt("arquivo", DiagnosticCodes.FileNotFound, $"O modelo \"{file}\" não existe na pasta do pacote.");
        return false;
    }

    internal static bool IsInsideDirectory(string relativePath, string directory)
    {
        if (Path.IsPathRooted(relativePath)) return false;
        string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(root, relativePath));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    static ChassisSection? ReadChassis(TomlSection? section, ICollection<PackageDiagnostic> diagnostics)
    {
        if (section is null) return null;
        var reader = new SectionReader(section, FileName, diagnostics);
        ChassisType? type = reader.Choice<ChassisType>("tipo", required: true, ChassisTypes);
        double? mass = reader.Number("massa_kg", required: true, min: 1000, max: 60000);
        Traction? traction = reader.Choice<Traction>("tracao", required: false, Tractions, Traction.Pusher);
        reader.ReportUnknownKeys();
        if (type == ChassisType.Rigid && section.Entries.Any(e => e.Key == "tracao"))
            reader.ReportAt("tracao", DiagnosticCodes.InvalidValue, "\"tracao\" só vale no chassi articulado ou biarticulado.");
        if (type == ChassisType.BiArticulated && traction == Traction.Pusher && section.Entries.Any(e => e.Key == "tracao"))
            reader.ReportAt("tracao", DiagnosticCodes.NotSupported, "O biarticulado do jogo é puxador; tire \"tracao\" ou use \"puxador\".");
        if (type is null || mass is null || traction is null) return null;
        return new ChassisSection(type.Value, mass.Value, type == ChassisType.BiArticulated ? Traction.Puller : traction.Value);
    }

    static WheelsSection? ReadWheels(TomlSection? section, ICollection<PackageDiagnostic> diagnostics)
    {
        if (section is null) return null;
        var reader = new SectionReader(section, FileName, diagnostics);
        double? radius = reader.Number("raio_m", required: true, min: 0.2, max: 1.0);
        string? frontLeft = reader.String("dianteira_esquerda", required: true);
        string? frontRight = reader.String("dianteira_direita", required: true);
        string? rearLeft = reader.String("traseira_esquerda", required: true);
        string? rearRight = reader.String("traseira_direita", required: true);
        reader.ReportUnknownKeys();
        if (radius is null || frontLeft is null || frontRight is null || rearLeft is null || rearRight is null) return null;
        return new WheelsSection(radius.Value, frontLeft, frontRight, rearLeft, rearRight);
    }

    static SteeringWheelSection? ReadSteeringWheel(TomlSection section, ICollection<PackageDiagnostic> diagnostics)
    {
        var reader = new SectionReader(section, FileName, diagnostics);
        string? node = reader.String("no", required: true);
        double? turns = reader.Number("voltas", required: false, min: 0.5, max: 5, fallback: 2.5);
        reader.ReportUnknownKeys();
        return node is null || turns is null ? null : new SteeringWheelSection(node, turns.Value);
    }

    static SeatsSection? ReadSeats(TomlSection section, ICollection<PackageDiagnostic> diagnostics)
    {
        var reader = new SectionReader(section, FileName, diagnostics);
        string? prefix = reader.String("prefixo", required: true);
        reader.ReportUnknownKeys();
        return prefix is null ? null : new SeatsSection(prefix);
    }

    static List<DoorSection> ReadDoors(TomlDocument document, ICollection<PackageDiagnostic> diagnostics)
    {
        var doors = new List<DoorSection>();
        foreach (TomlSection section in document.Sections.Where(s => s.Name == DoorsArrayName && s.IsArrayItem))
        {
            var reader = new SectionReader(section, FileName, diagnostics);
            VehicleSide? side = reader.Choice<VehicleSide>("lado", required: true, Sides);
            IReadOnlyList<string>? leaves = reader.StringList("folhas", required: true, minCount: 1, maxCount: 2);
            DoorUse? use = reader.Choice<DoorUse>("uso", required: true, DoorUses);
            reader.ReportUnknownKeys();
            if (side is null || leaves is null || use is null) continue;

            if (doors.Count(d => d.Side == side) == MaxDoorsPerSide)
                reader.ReportAtSection(DiagnosticCodes.InvalidValue, $"O jogo aceita no máximo {MaxDoorsPerSide} portas por lado.");
            else
                doors.Add(new DoorSection(side.Value, leaves, use.Value));
        }

        return doors;
    }

    static List<PartSection> ReadParts(TomlDocument document, ChassisSection? chassis, ICollection<PackageDiagnostic> diagnostics)
    {
        var parts = new List<PartSection>();
        List<TomlSection> sections = document.Sections.Where(s => s.Name == PartsArrayName && s.IsArrayItem).ToList();
        foreach (TomlSection section in sections)
        {
            var reader = new SectionReader(section, FileName, diagnostics);
            double? mass = reader.Number("massa_kg", required: true, min: 500, max: 40000);
            string? prefix = reader.String("prefixo", required: true);
            string? left = reader.String("roda_esquerda", required: true);
            string? right = reader.String("roda_direita", required: true);
            string? joint = reader.String("junta", required: true);
            reader.ReportUnknownKeys();
            if (mass is not null && prefix is not null && left is not null && right is not null && joint is not null)
                parts.Add(new PartSection(mass.Value, prefix, left, right, joint));
        }

        int expected = chassis?.Type switch { ChassisType.Articulated => 1, ChassisType.BiArticulated => 2, _ => 0 };
        if (chassis is not null && sections.Count != expected)
            diagnostics.Add(new PackageDiagnostic(DiagnosticCodes.InvalidValue, DiagnosticSeverity.Error, FileName,
                sections.FirstOrDefault()?.Line ?? 0, sections.FirstOrDefault()?.Column ?? 0,
                $"O chassi \"{ChassisTypes.First(t => t.Value == chassis.Type).Key}\" precisa de {expected} [[parte]] (uma por parte depois da frente); há {sections.Count}."));
        return parts;
    }

    // Um nó só pode ser um botão ou uma animação, e nunca uma peça que o jogo já move (roda, volante, porta, junta).
    static void CheckInteractionNodes(List<Interaction.ButtonSection> buttons, List<Interaction.AnimationSection> animations,
        List<Screens.ScreenSection> screens,
        WheelsSection? wheels, SteeringWheelSection? steering, List<DoorSection> doors, SeatsSection? seats, List<PartSection> parts,
        ICollection<PackageDiagnostic> diagnostics)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        if (wheels is not null) taken.UnionWith(new[] { wheels.FrontLeft, wheels.FrontRight, wheels.RearLeft, wheels.RearRight });
        if (steering is not null) taken.Add(steering.Node);
        taken.UnionWith(doors.SelectMany(d => d.Leaves));
        taken.UnionWith(parts.SelectMany(p => new[] { p.LeftWheel, p.RightWheel, p.Joint }));

        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (string node in buttons.Select(b => b.Node).Concat(animations.Select(a => a.Node)).Concat(screens.Select(s => s.Node)))
        {
            if (taken.Contains(node))
                diagnostics.Add(NodeError($"O nó \"{node}\" já é uma peça do ônibus (roda, volante, porta ou junta); botão e animação precisam de nó próprio."));
            else if (!used.Add(node))
                diagnostics.Add(NodeError($"O nó \"{node}\" aparece em mais de um [[botao]]/[[animar]]."));
            else if (seats is not null && node.StartsWith(seats.Prefix, StringComparison.Ordinal))
                diagnostics.Add(NodeError($"O nó \"{node}\" começa com o prefixo dos bancos (\"{seats.Prefix}\") e viraria banco também."));
        }
    }

    static void CheckDuplicateNodes(WheelsSection? wheels, SteeringWheelSection? steering, List<DoorSection> doors,
        SeatsSection? seats, List<PartSection> parts, ICollection<PackageDiagnostic> diagnostics)
    {
        var nodes = new List<string>();
        foreach (PartSection part in parts) nodes.AddRange(new[] { part.LeftWheel, part.RightWheel, part.Joint });
        if (wheels is not null) nodes.AddRange(new[] { wheels.FrontLeft, wheels.FrontRight, wheels.RearLeft, wheels.RearRight });
        if (steering is not null) nodes.Add(steering.Node);
        nodes.AddRange(doors.SelectMany(d => d.Leaves));

        foreach (string node in nodes.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key))
            diagnostics.Add(NodeError($"O nó \"{node}\" foi usado em mais de um lugar (rodas, volante, portas)."));

        if (seats is null) return;
        foreach (string node in nodes.Distinct().Where(n => n.StartsWith(seats.Prefix, StringComparison.Ordinal)))
            diagnostics.Add(NodeError($"O nó \"{node}\" começa com o prefixo dos bancos (\"{seats.Prefix}\") e viraria banco também."));
    }

    static PackageDiagnostic NodeError(string message) =>
        new(DiagnosticCodes.DuplicateNode, DiagnosticSeverity.Error, FileName, 0, 0, message);
}
