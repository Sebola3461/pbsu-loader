using System.Collections.Generic;
using System.Linq;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Toml;

namespace PBSLoaderCommonExtra.Core.Physics.Suspension;

/// <summary>Lê <c>[suspensao]</c> e <c>[articulacao]</c> do <c>fisica.toml</c>.</summary>
internal static class SuspensionSectionsReader
{
    static readonly Dictionary<string, SuspensionType> Types = new() { ["mola"] = SuspensionType.Spring, ["ar"] = SuspensionType.Air };
    static readonly Dictionary<string, bool> Sides = new() { ["direito"] = true, ["esquerdo"] = false };
    static readonly Dictionary<string, KneelAxles> Axles = new() { ["dianteiro"] = KneelAxles.Front, ["todos"] = KneelAxles.All };
    static readonly string[] SpringKeys = { "rigidez_kn_m", "amortecedor_kns_m" };
    static readonly string[] AirKeys =
    {
        "frequencia_hz", "amortecimento", "nivelamento_mm_s", "ajoelhar_mm", "ajoelhar_lado", "ajoelhar_eixos", "ajoelhar_mm_s", "elevar_mm",
    };

    public static SuspensionSection? ReadSuspension(TomlSection section, string fileName, ICollection<PackageDiagnostic> diagnostics)
    {
        var reader = new SectionReader(section, fileName, diagnostics);
        SuspensionType? type = reader.Choice("tipo", required: true, Types);
        SuspensionSection? result = type switch
        {
            SuspensionType.Spring => ReadSpring(reader, section),
            SuspensionType.Air => ReadAir(reader, section),
            _ => null,
        };
        foreach (string key in SpringKeys.Concat(AirKeys)) reader.Ignore(key);
        reader.ReportUnknownKeys();
        return result;
    }

    static SuspensionSection? ReadSpring(SectionReader reader, TomlSection section)
    {
        double? spring = reader.Number("rigidez_kn_m", required: true, 10, 2000);
        double? damper = reader.Number("amortecedor_kns_m", required: true, 0.5, 500);
        RejectOthers(reader, section, AirKeys, "ar");
        if (spring is null || damper is null) return null;
        return new SuspensionSection(SuspensionType.Spring, new SpringSuspension(spring.Value * 1000, damper.Value * 1000), null);
    }

    static SuspensionSection? ReadAir(SectionReader reader, TomlSection section)
    {
        double? frequency = reader.Number("frequencia_hz", required: false, 0.6, 3, 1.2);
        double? damping = reader.Number("amortecimento", required: false, 0.05, 1, 0.3);
        double? leveling = reader.Number("nivelamento_mm_s", required: false, 1, 200, 15);
        double? kneel = reader.Number("ajoelhar_mm", required: false, 0, 200, 0);
        bool? right = reader.Choice("ajoelhar_lado", required: false, Sides, true);
        KneelAxles? axles = reader.Choice("ajoelhar_eixos", required: false, Axles, KneelAxles.Front);
        double? kneelSpeed = reader.Number("ajoelhar_mm_s", required: false, 5, 300, 60);
        double? lift = reader.Number("elevar_mm", required: false, 0, 200, 0);
        RejectOthers(reader, section, SpringKeys, "mola");
        if (frequency is null || damping is null || leveling is null || kneel is null || right is null || axles is null
            || kneelSpeed is null || lift is null) return null;
        var air = new AirSuspension(frequency.Value, damping.Value, leveling.Value, kneel.Value, right.Value, axles.Value, kneelSpeed.Value, lift.Value);
        return new SuspensionSection(SuspensionType.Air, null, air);
    }

    static void RejectOthers(SectionReader reader, TomlSection section, IEnumerable<string> keys, string type)
    {
        foreach (string key in keys.Where(k => section.Entries.Any(e => e.Key == k)))
            reader.ReportAt(key, DiagnosticCodes.InvalidValue, $"\"{key}\" só vale com tipo = \"{type}\".");
    }

    public static ArticulationSection? ReadArticulation(TomlSection section, string fileName, ICollection<PackageDiagnostic> diagnostics)
    {
        var reader = new SectionReader(section, fileName, diagnostics);
        double? damping = reader.Number("amortecimento_knms_rad", required: false, 0, 300, 40);
        double? limit = reader.Number("limite_graus", required: false, 5, Shell.ShellGenerator.MaxArticulationDegrees, 45);
        // Padrão a 70% do batente: sobra folga livre em manobra normal e ainda freia a dobra bem antes do limite duro.
        double? softLimit = limit is { } l ? reader.Number("limite_suave_graus", required: false, 5, l, l * 0.7) : null;
        double? lateralDamping = reader.Number("lateral_amortecimento_knms_rad", required: false, 0, 300, 40);
        reader.ReportUnknownKeys();
        if (damping is null || limit is null || softLimit is null || lateralDamping is null) return null;
        // "limite_suave_graus" já não passa de "limite_graus": o Number() acima limita o máximo a ele.
        return new ArticulationSection(damping.Value * 1000, limit.Value, softLimit.Value, lateralDamping.Value * 1000);
    }
}
