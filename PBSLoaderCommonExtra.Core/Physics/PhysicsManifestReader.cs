using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Physics.Suspension;
using PBSLoaderCommonExtra.Core.Physics.Systems;
using PBSLoaderCommonExtra.Core.Toml;

namespace PBSLoaderCommonExtra.Core.Physics;

/// <summary>Resultado da leitura do <c>fisica.toml</c>.</summary>
/// <param name="Manifest">A física validada, ou null.</param>
/// <param name="Diagnostics">Erros e avisos.</param>
/// <param name="Missing">O pacote não tem <c>fisica.toml</c>: o ônibus fica com o motor padrão da casca.</param>
public sealed record PhysicsReadResult(PhysicsManifest? Manifest, IReadOnlyList<PackageDiagnostic> Diagnostics, bool Missing)
{
    /// <summary>O arquivo existe e foi lido sem erro.</summary>
    public bool Succeeded => Manifest is not null;
}

/// <summary>Lê e valida o <c>fisica.toml</c> de um ônibus Extra.</summary>
public static class PhysicsManifestReader
{
    /// <summary>Nome do arquivo na pasta do pacote.</summary>
    public const string FileName = "fisica.toml";

    /// <summary>Versão do formato que esta versão do Extra entende.</summary>
    public const int SupportedFormat = 1;

    const double MaxRpm = 8000;

    static readonly string[] TableNames =
    {
        "motor", "cambio", "conversor", "embreagem", "retarder", "diferencial", "freios", "suspensao", "articulacao",
        "arrefecimento", "eletrico", "combustivel", "ar",
    };
    static readonly Dictionary<string, GearboxType> GearboxTypes = new()
    {
        ["manual"] = GearboxType.Manual, ["automatico"] = GearboxType.Automatic,
    };
    static readonly string[] AutomaticOnlyKeys = { "troca_s", "sobe_leve_kmh", "sobe_fundo_kmh", "histerese", "kickdown" };

    /// <summary>Lê o <c>fisica.toml</c> de <paramref name="packageDirectory"/>.</summary>
    public static PhysicsReadResult Read(string packageDirectory)
    {
        var diagnostics = new List<PackageDiagnostic>();
        string? text = TomlFiles.ReadText(Path.Combine(packageDirectory, FileName), FileName, diagnostics, out bool missing);
        if (missing) return new PhysicsReadResult(null, diagnostics, Missing: true);
        return text is null ? new PhysicsReadResult(null, diagnostics, false) : Parse(text);
    }

    /// <summary>Lê o conteúdo de um <c>fisica.toml</c>.</summary>
    public static PhysicsReadResult Parse(string text)
    {
        var diagnostics = new List<PackageDiagnostic>();
        TomlDocument? document = TomlDocumentParser.Parse(text, FileName, diagnostics);
        if (document is null) return new PhysicsReadResult(null, diagnostics, false);

        var root = new SectionReader(document.Root, FileName, diagnostics);
        int? format = root.Integer("formato", required: true);
        if (format is not null && format != SupportedFormat)
        {
            root.ReportAt("formato", DiagnosticCodes.UnsupportedFormat,
                $"Formato {format} não é suportado por esta versão do Extra (ela lê o formato {SupportedFormat}). Atualize o Extra.");
            return new PhysicsReadResult(null, diagnostics, false);
        }

        root.ReportUnknownKeys();

        var tables = TomlFiles.CollectTables(document, FileName, TableNames, Array.Empty<string>(), diagnostics);
        EngineSection? engine = ReadEngine(TomlFiles.Required(tables, "motor", FileName, diagnostics), diagnostics);
        GearboxSection? gearbox = ReadGearbox(TomlFiles.Required(tables, "cambio", FileName, diagnostics), diagnostics);
        (ConverterSection? converter, ClutchSection? clutch) = ReadCoupling(tables, gearbox, engine, diagnostics);
        RetarderSection? retarder = TomlFiles.Optional(tables, "retarder") is { } r ? ReadRetarder(r, diagnostics) : null;
        double? finalDrive = ReadFinalDrive(TomlFiles.Required(tables, "diferencial", FileName, diagnostics), diagnostics);
        BrakesSection? brakes = TomlFiles.Optional(tables, "freios") is { } b ? ReadBrakes(b, diagnostics) : null;
        SuspensionSection? suspension = TomlFiles.Optional(tables, "suspensao") is { } s
            ? SuspensionSectionsReader.ReadSuspension(s, FileName, diagnostics) : null;
        ArticulationSection? articulation = TomlFiles.Optional(tables, "articulacao") is { } a
            ? SuspensionSectionsReader.ReadArticulation(a, FileName, diagnostics) : null;
        CoolingSection? cooling = TomlFiles.Optional(tables, "arrefecimento") is { } c ? SystemsSectionsReader.ReadCooling(c, FileName, diagnostics) : null;
        ElectricalSection? electrical = TomlFiles.Optional(tables, "eletrico") is { } e ? SystemsSectionsReader.ReadElectrical(e, FileName, diagnostics) : null;
        FuelSection? fuel = TomlFiles.Optional(tables, "combustivel") is { } f ? SystemsSectionsReader.ReadFuel(f, FileName, diagnostics) : null;
        AirSection? air = TomlFiles.Optional(tables, "ar") is { } ar ? SystemsSectionsReader.ReadAir(ar, FileName, diagnostics) : null;

        bool hasErrors = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
        if (hasErrors || format is null || engine is null || gearbox is null || finalDrive is null)
            return new PhysicsReadResult(null, diagnostics, false);
        var manifest = new PhysicsManifest(format.Value, engine, gearbox, converter, clutch, retarder, finalDrive.Value, brakes, suspension, articulation,
            cooling, electrical, fuel, air);
        return new PhysicsReadResult(manifest, diagnostics, false);
    }

    static EngineSection? ReadEngine(TomlSection? section, ICollection<PackageDiagnostic> diagnostics)
    {
        if (section is null) return null;
        var reader = new SectionReader(section, FileName, diagnostics);
        double? idle = reader.Number("marcha_lenta_rpm", required: true, 300, 1500);
        double? cutoff = reader.Number("corte_rpm", required: true, 800, MaxRpm);
        double? inertia = reader.Number("inercia_kgm2", required: false, 0.1, 50, 2.5);
        var torque = reader.PairList("torque", required: true, 2, 32, 0, MaxRpm, 0, 20000);
        var engineBrake = reader.PairList("freio_motor", required: false, 1, 32, 0, MaxRpm, 0, 5000);
        reader.ReportUnknownKeys();
        if (idle is null || cutoff is null || inertia is null || torque is null) return null;

        if (cutoff < idle + 200)
        {
            reader.ReportAt("corte_rpm", DiagnosticCodes.InvalidValue, "\"corte_rpm\" precisa ficar pelo menos 200 rpm acima da marcha lenta.");
            return null;
        }

        if (!CheckCurve(reader, "torque", torque) || (engineBrake is not null && !CheckCurve(reader, "freio_motor", engineBrake)))
            return null;
        if (torque[0].X > idle || torque[^1].X < cutoff)
        {
            reader.ReportAt("torque", DiagnosticCodes.InvalidValue,
                "A tabela \"torque\" precisa cobrir da marcha lenta ao corte (primeiro rpm ≤ marcha lenta, último ≥ corte).");
            return null;
        }

        IReadOnlyList<CurvePoint> brakeCurve = engineBrake is null ? DefaultEngineBrake(idle.Value, cutoff.Value, torque) : ToCurve(engineBrake);
        return new EngineSection(idle.Value, cutoff.Value, inertia.Value, ToCurve(torque), brakeCurve);
    }

    // Sem tabela, o freio motor fica entre 4% (marcha lenta) e 15% (corte) do torque máximo, faixa comum de diesel.
    static IReadOnlyList<CurvePoint> DefaultEngineBrake(double idle, double cutoff, IReadOnlyList<(double X, double Y)> torque)
    {
        double peak = torque.Max(p => p.Y);
        return new[] { new CurvePoint(idle, peak * 0.04), new CurvePoint(cutoff, peak * 0.15) };
    }

    static bool CheckCurve(SectionReader reader, string key, IReadOnlyList<(double X, double Y)> points)
    {
        for (int i = 1; i < points.Count; i++)
        {
            if (points[i].X > points[i - 1].X) continue;
            reader.ReportAt(key, DiagnosticCodes.InvalidValue, $"Os rpm de \"{key}\" precisam ser crescentes, sem repetir.");
            return false;
        }

        return true;
    }

    static IReadOnlyList<CurvePoint> ToCurve(IReadOnlyList<(double X, double Y)> points) =>
        points.Select(p => new CurvePoint(p.X, p.Y)).ToList();

    static GearboxSection? ReadGearbox(TomlSection? section, ICollection<PackageDiagnostic> diagnostics)
    {
        if (section is null) return null;
        var reader = new SectionReader(section, FileName, diagnostics);
        GearboxType? type = reader.Choice("tipo", required: true, GearboxTypes);
        var ratios = reader.NumberList("relacoes", required: true, 1, 16, 0.1, 20);
        double? reverse = reader.Number("re", required: true, 0.1, 20);
        AutomaticShift? shift = type == GearboxType.Automatic && ratios is not null ? ReadShift(reader, ratios.Count) : null;
        if (type == GearboxType.Manual) RejectAutomaticKeys(reader, section);
        foreach (string key in AutomaticOnlyKeys) reader.Ignore(key);
        reader.ReportUnknownKeys();
        if (type is null || ratios is null || reverse is null) return null;

        for (int i = 1; i < ratios.Count; i++)
        {
            if (ratios[i] < ratios[i - 1]) continue;
            reader.ReportAt("relacoes", DiagnosticCodes.InvalidValue, "As relações das marchas precisam ser decrescentes (a 1ª é a maior).");
            return null;
        }

        if (type == GearboxType.Automatic && shift is null) return null;
        return new GearboxSection(type.Value, ratios, reverse.Value, shift);
    }

    static AutomaticShift? ReadShift(SectionReader reader, int gears)
    {
        int shifts = gears - 1;
        double? shiftSeconds = reader.Number("troca_s", required: false, 0, 3, 0.4);
        var light = reader.NumberList("sobe_leve_kmh", required: shifts > 0, shifts, shifts, 1, 200) ?? Array.Empty<double>();
        var full = reader.NumberList("sobe_fundo_kmh", required: shifts > 0, shifts, shifts, 1, 200) ?? Array.Empty<double>();
        double? factor = reader.Number("histerese", required: false, 0.3, 0.95, 0.7);
        bool? kickdown = reader.Bool("kickdown", required: false, true);
        if (shiftSeconds is null || factor is null || kickdown is null || light.Count != shifts || full.Count != shifts) return null;
        if (!Increasing(reader, "sobe_leve_kmh", light) || !Increasing(reader, "sobe_fundo_kmh", full)) return null;

        for (int i = 0; i < shifts; i++)
        {
            if (full[i] >= light[i]) continue;
            reader.ReportAt("sobe_fundo_kmh", DiagnosticCodes.InvalidValue,
                "Cada velocidade de \"sobe_fundo_kmh\" precisa ser maior ou igual à de \"sobe_leve_kmh\" na mesma posição.");
            return null;
        }

        return new AutomaticShift(shiftSeconds.Value, light, full, factor.Value, kickdown.Value);
    }

    static bool Increasing(SectionReader reader, string key, IReadOnlyList<double> values)
    {
        for (int i = 1; i < values.Count; i++)
        {
            if (values[i] > values[i - 1]) continue;
            reader.ReportAt(key, DiagnosticCodes.InvalidValue, $"As velocidades de \"{key}\" precisam ser crescentes.");
            return false;
        }

        return true;
    }

    static void RejectAutomaticKeys(SectionReader reader, TomlSection section)
    {
        foreach (string key in AutomaticOnlyKeys.Where(k => section.Entries.Any(e => e.Key == k)))
            reader.ReportAt(key, DiagnosticCodes.InvalidValue, $"\"{key}\" só vale com tipo = \"automatico\".");
    }

    static (ConverterSection?, ClutchSection?) ReadCoupling(Dictionary<string, TomlSection> tables, GearboxSection? gearbox,
        EngineSection? engine, ICollection<PackageDiagnostic> diagnostics)
    {
        TomlSection? converter = TomlFiles.Optional(tables, "conversor");
        TomlSection? clutch = TomlFiles.Optional(tables, "embreagem");
        if (gearbox is null)
        {
            // Sem câmbio válido não dá para saber qual das duas vale, mas os erros delas aparecem já nesta leitura.
            if (converter is not null) ReadConverter(converter, null, engine, diagnostics);
            if (clutch is not null) ReadClutch(clutch, diagnostics);
            return (null, null);
        }

        bool automatic = gearbox.Type == GearboxType.Automatic;
        TomlSection? wrong = automatic ? clutch : converter;
        if (wrong is not null)
            diagnostics.Add(TomlFiles.SectionError(DiagnosticCodes.InvalidValue, wrong, FileName,
                $"[{wrong.Name}] não combina com tipo = \"{(automatic ? "automatico" : "manual")}\" em [cambio]."));

        string needed = automatic ? "conversor" : "embreagem";
        TomlSection? section = TomlFiles.Required(tables, needed, FileName, diagnostics);
        if (section is null) return (null, null);
        return automatic ? (ReadConverter(section, gearbox.Ratios.Count, engine, diagnostics), null) : (null, ReadClutch(section, diagnostics));
    }

    static ConverterSection? ReadConverter(TomlSection section, int? gears, EngineSection? engine, ICollection<PackageDiagnostic> diagnostics)
    {
        var reader = new SectionReader(section, FileName, diagnostics);
        double? stallRatio = reader.Number("multiplicacao_estol", required: true, 1, 4);
        double? stallRpm = reader.Number("rpm_estol", required: true, 500, MaxRpm);
        double? coupling = reader.Number("acoplamento", required: false, 0.5, 0.98, 0.85);
        bool hasLock = section.Entries.Any(e => e.Key == "trava_desde_marcha");
        int? lockFrom = reader.Integer("trava_desde_marcha", required: false);
        reader.ReportUnknownKeys();
        if (stallRatio is null || stallRpm is null || coupling is null || gears is null || (hasLock && lockFrom is null)) return null;

        lockFrom ??= Math.Min(2, gears.Value);
        if (lockFrom < 1 || lockFrom > gears)
        {
            reader.ReportAt("trava_desde_marcha", DiagnosticCodes.InvalidValue, $"\"trava_desde_marcha\" precisa ficar entre 1 e {gears}.");
            return null;
        }

        if (engine is not null && (stallRpm <= engine.IdleRpm || stallRpm > engine.CutoffRpm))
        {
            reader.ReportAt("rpm_estol", DiagnosticCodes.InvalidValue, "\"rpm_estol\" precisa ficar acima da marcha lenta e até o corte do motor.");
            return null;
        }

        return new ConverterSection(stallRatio.Value, stallRpm.Value, coupling.Value, lockFrom.Value);
    }

    static ClutchSection? ReadClutch(TomlSection section, ICollection<PackageDiagnostic> diagnostics)
    {
        var reader = new SectionReader(section, FileName, diagnostics);
        double? maxTorque = reader.Number("torque_max_nm", required: true, 100, 20000);
        reader.ReportUnknownKeys();
        return maxTorque is null ? null : new ClutchSection(maxTorque.Value);
    }

    static RetarderSection? ReadRetarder(TomlSection section, ICollection<PackageDiagnostic> diagnostics)
    {
        var reader = new SectionReader(section, FileName, diagnostics);
        int? levels = reader.Integer("niveis", required: true);
        double? maxTorque = reader.Number("torque_max_nm", required: true, 100, 20000);
        reader.ReportUnknownKeys();
        if (levels is null || maxTorque is null) return null;
        if (levels is >= 1 and <= 10) return new RetarderSection(levels.Value, maxTorque.Value);
        reader.ReportAt("niveis", DiagnosticCodes.InvalidValue, "\"niveis\" precisa ficar entre 1 e 10.");
        return null;
    }

    static double? ReadFinalDrive(TomlSection? section, ICollection<PackageDiagnostic> diagnostics)
    {
        if (section is null) return null;
        var reader = new SectionReader(section, FileName, diagnostics);
        double? ratio = reader.Number("relacao", required: true, 1, 20);
        reader.ReportUnknownKeys();
        return ratio;
    }

    static BrakesSection? ReadBrakes(TomlSection section, ICollection<PackageDiagnostic> diagnostics)
    {
        var reader = new SectionReader(section, FileName, diagnostics);
        double? service = reader.Number("torque_max_nm", required: false, 100, 200000);
        double? parking = reader.Number("freio_de_mao_nm", required: false, 0, 200000);
        reader.ReportUnknownKeys();
        return new BrakesSection(service, parking);
    }
}
