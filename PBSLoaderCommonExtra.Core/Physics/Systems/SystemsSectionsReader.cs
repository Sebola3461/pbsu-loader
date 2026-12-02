using System.Collections.Generic;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Toml;

namespace PBSLoaderCommonExtra.Core.Physics.Systems;

/// <summary>Lê <c>[arrefecimento]</c>, <c>[eletrico]</c> e <c>[combustivel]</c> do <c>fisica.toml</c>.</summary>
internal static class SystemsSectionsReader
{
    public static CoolingSection? ReadCooling(TomlSection section, string fileName, ICollection<PackageDiagnostic> diagnostics)
    {
        var reader = new SectionReader(section, fileName, diagnostics);
        double? open = reader.Number("termostato_abre_c", required: false, 60, 110, 83);
        double? full = reader.Number("termostato_aberto_c", required: false, 65, 120, 95);
        double? fanOn = reader.Number("ventoinha_liga_c", required: false, 60, 125, 97);
        double? fanOff = reader.Number("ventoinha_desliga_c", required: false, 55, 120, 92);
        double? radiator = reader.Number("radiador_kw_c", required: false, 0.1, 20, 2.8);
        double? mass = reader.Number("massa_termica_kj_c", required: false, 20, 5000, 300);
        double? warning = reader.Number("alarme_c", required: false, 80, 140, 105);
        double? derate = reader.Number("reducao_c", required: false, 80, 145, 108);
        double? shutdown = reader.Number("corte_c", required: false, 85, 150, 120);
        double? ambient = reader.Number("ambiente_c", required: false, -30, 50, 25);
        reader.ReportUnknownKeys();
        if (open is null || full is null || fanOn is null || fanOff is null || radiator is null || mass is null
            || warning is null || derate is null || shutdown is null || ambient is null) return null;

        bool valid = true;
        valid &= Ordered(reader, open.Value, full.Value, "termostato_aberto_c", "\"termostato_aberto_c\" precisa ficar acima de \"termostato_abre_c\".");
        valid &= Ordered(reader, fanOff.Value, fanOn.Value, "ventoinha_liga_c", "\"ventoinha_liga_c\" precisa ficar acima de \"ventoinha_desliga_c\".");
        valid &= Ordered(reader, warning.Value, derate.Value, "reducao_c", "\"reducao_c\" precisa ficar acima de \"alarme_c\".");
        valid &= Ordered(reader, derate.Value, shutdown.Value, "corte_c", "\"corte_c\" precisa ficar acima de \"reducao_c\".");
        valid &= Ordered(reader, full.Value, warning.Value, "alarme_c", "\"alarme_c\" precisa ficar acima de \"termostato_aberto_c\".");
        if (!valid) return null;
        return new CoolingSection(open.Value, full.Value, fanOn.Value, fanOff.Value, radiator.Value * 1000, mass.Value * 1000,
            warning.Value, derate.Value, shutdown.Value, ambient.Value);
    }

    public static ElectricalSection? ReadElectrical(TomlSection section, string fileName, ICollection<PackageDiagnostic> diagnostics)
    {
        var reader = new SectionReader(section, fileName, diagnostics);
        double? voltage = reader.Number("tensao_v", required: false, 12, 24, 24);
        double? capacity = reader.Number("bateria_ah", required: false, 20, 1000, 170);
        double? alternator = reader.Number("alternador_a", required: false, 20, 1000, 150);
        double? load = reader.Number("consumo_a", required: false, 0, 500, 25);
        double? starter = reader.Number("partida_a", required: false, 50, 3000, 700);
        reader.ReportUnknownKeys();
        if (voltage is null || capacity is null || alternator is null || load is null || starter is null) return null;
        if (voltage.Value is not (12 or 24))
        {
            reader.ReportAt("tensao_v", DiagnosticCodes.InvalidValue, "\"tensao_v\" é 12 ou 24.");
            return null;
        }

        return new ElectricalSection(voltage.Value, capacity.Value, alternator.Value, load.Value, starter.Value);
    }

    public static FuelSection? ReadFuel(TomlSection section, string fileName, ICollection<PackageDiagnostic> diagnostics)
    {
        var reader = new SectionReader(section, fileName, diagnostics);
        double? tank = reader.Number("tanque_l", required: true, 20, 2000);
        double? best = reader.Number("consumo_g_kwh", required: false, 150, 400, 205);
        double? idle = reader.Number("marcha_lenta_l_h", required: false, 0.2, 20, 2.5);
        reader.ReportUnknownKeys();
        return tank is null || best is null || idle is null ? null : new FuelSection(tank.Value, best.Value, idle.Value);
    }

    public static AirSection? ReadAir(TomlSection section, string fileName, ICollection<PackageDiagnostic> diagnostics)
    {
        var reader = new SectionReader(section, fileName, diagnostics);
        double? compressor = reader.Number("compressor_fator", required: false, 0.2, 10, 1);
        double? reservoir = reader.Number("reservatorio_fator", required: false, 0.2, 10, 1);
        reader.ReportUnknownKeys();
        return compressor is null || reservoir is null ? null : new AirSection(compressor.Value, reservoir.Value);
    }

    static bool Ordered(SectionReader reader, double lower, double upper, string key, string message)
    {
        if (upper > lower) return true;
        reader.ReportAt(key, DiagnosticCodes.InvalidValue, message);
        return false;
    }
}
