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
    public const int MaxFileBytes = 64 * 1024;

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
    static readonly Dictionary<string, VehicleSide> Sides = new() { ["direito"] = VehicleSide.Right, ["esquerdo"] = VehicleSide.Left };
    static readonly Dictionary<string, DoorUse> DoorUses = new()
    {
        ["entrada"] = DoorUse.Entrance, ["saida"] = DoorUse.Exit, ["ambas"] = DoorUse.Both,
    };

    static readonly string[] TableNames = { "modelo", "chassi", "rodas", "volante", "bancos" };
    const string DoorsArrayName = "portas";
    const string StateArrayName = "estado";
    const string ParameterArrayName = "parametro";
    static readonly string[] ArrayNames = { DoorsArrayName, StateArrayName, ParameterArrayName };
    static readonly Regex ValueNamePattern = new(@"^[a-z][a-z0-9_]*(\.[a-z][a-z0-9_]*)*$", RegexOptions.CultureInvariant);

    /// <summary>Lê o <c>pacote.toml</c> de <paramref name="packageDirectory"/>.</summary>
    public static ManifestReadResult Read(string packageDirectory)
    {
        string path = Path.Combine(packageDirectory, FileName);
        if (!File.Exists(path))
            return Fail(new PackageDiagnostic(DiagnosticCodes.FileNotFound, DiagnosticSeverity.Error, FileName, 0, 0,
                $"O pacote não tem {FileName}."));

        string text;
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes)
                return Fail(new PackageDiagnostic(DiagnosticCodes.FileTooLarge, DiagnosticSeverity.Error, FileName, 0, 0,
                    $"{FileName} passa de {MaxFileBytes / 1024} KB."));
            text = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            string reason = e is UnauthorizedAccessException ? "sem permissão de leitura" : "o arquivo está em uso ou sumiu";
            return Fail(new PackageDiagnostic(DiagnosticCodes.FileNotFound, DiagnosticSeverity.Error, FileName, 0, 0,
                $"Não foi possível ler {FileName}: {reason}."));
        }

        return Parse(text, packageDirectory);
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
        List<ValueDefinition> values = ValueSectionsReader.Read(document, StateArrayName, ParameterArrayName, ValueNamePattern, diagnostics);

        CheckDuplicateNodes(wheels, steering, doors, seats, diagnostics);

        bool hasErrors = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
        if (hasErrors || model is null || chassis is null || wheels is null)
            return new ManifestReadResult(null, diagnostics);

        var manifest = new PackageManifest(format!.Value, id!, name!, author!, version!, model, chassis, wheels, steering, doors, seats, values);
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

    static Dictionary<string, TomlSection> CollectTables(TomlDocument document, ICollection<PackageDiagnostic> diagnostics)
    {
        var tables = new Dictionary<string, TomlSection>();
        foreach (TomlSection section in document.Sections)
        {
            if (ArrayNames.Contains(section.Name) && section.IsArrayItem) continue;
            if (CheckSectionName(section, diagnostics)) tables[section.Name] = section;
        }

        return tables;
    }

    static bool CheckSectionName(TomlSection section, ICollection<PackageDiagnostic> diagnostics)
    {
        if (ArrayNames.Contains(section.Name))
        {
            diagnostics.Add(SectionError(DiagnosticCodes.WrongType, section, $"[{section.Name}] usa colchetes duplos: [[{section.Name}]], um por item."));
            return false;
        }

        if (!TableNames.Contains(section.Name))
        {
            string? closest = NameSuggester.FindClosest(section.Name, TableNames.Concat(ArrayNames));
            diagnostics.Add(SectionError(DiagnosticCodes.UnknownKey, section, $"Seção desconhecida [{section.Name}].") with
            {
                Suggestion = closest is null ? null : $"Você quis dizer [{closest}]?",
            });
            return false;
        }

        if (!section.IsArrayItem) return true;
        diagnostics.Add(SectionError(DiagnosticCodes.WrongType, section, $"[{section.Name}] usa colchetes simples, não duplos."));
        return false;
    }

    static TomlSection? Required(Dictionary<string, TomlSection> tables, string name, ICollection<PackageDiagnostic> diagnostics)
    {
        if (tables.TryGetValue(name, out TomlSection? section)) return section;
        diagnostics.Add(new PackageDiagnostic(DiagnosticCodes.MissingRequired, DiagnosticSeverity.Error, FileName, 0, 0,
            $"Falta a seção [{name}]."));
        return null;
    }

    static TomlSection? Optional(Dictionary<string, TomlSection> tables, string name) =>
        tables.TryGetValue(name, out TomlSection? section) ? section : null;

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
        reader.ReportUnknownKeys();
        if (type is not null and not ChassisType.Rigid)
            reader.ReportAt("tipo", DiagnosticCodes.NotSupported, "Esta versão do Extra só monta chassi \"rigido\".");
        return type is null || mass is null ? null : new ChassisSection(type.Value, mass.Value);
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

    static void CheckDuplicateNodes(WheelsSection? wheels, SteeringWheelSection? steering, List<DoorSection> doors,
        SeatsSection? seats, ICollection<PackageDiagnostic> diagnostics)
    {
        var nodes = new List<string>();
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

    static PackageDiagnostic SectionError(string code, TomlSection section, string message) =>
        new(code, DiagnosticSeverity.Error, FileName, section.Line, section.Column, message);
}
