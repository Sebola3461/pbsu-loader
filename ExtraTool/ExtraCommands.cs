using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using PBSLoaderCommonExtra.Core.Conversion;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Shell;

namespace ExtraTool;

/// <summary>Comandos do <c>extra</c>. Saída 0 sem erro, 1 com erro no pacote, 2 com uso errado.</summary>
internal static class ExtraCommands
{
    public const int Ok = 0;
    public const int PackageError = 1;
    public const int UsageError = 2;

    const string Usage = """
        uso:
          extra validar <pasta do pacote>               confere pacote.toml e modelo, sem gravar nada
          extra gerar <pasta do pacote> [--forcar]      gera a casca do pacote na pasta buses (a pasta-mãe)
          extra gerar-todos <pasta buses> [--forcar]    gera todos os pacotes de buses e remove cascas sem pacote
        """;

    public static int Run(string[] args, TextWriter output)
    {
        if (args.Length < 2 || args.Skip(2).Any(a => a != "--forcar"))
        {
            output.WriteLine(Usage);
            return UsageError;
        }

        bool force = args.Contains("--forcar");
        string path = args[1];
        if (!Directory.Exists(path))
        {
            output.WriteLine($"pasta não encontrada: {path}");
            return UsageError;
        }

        return args[0] switch
        {
            "validar" => Validate(path, output),
            "gerar" => Print(new[] { PackageBuilder.BuildSingle(path, force) }, output),
            "gerar-todos" => Print(PackageBuilder.BuildAll(path, force), output),
            _ => UnknownCommand(output),
        };
    }

    static int UnknownCommand(TextWriter output)
    {
        output.WriteLine(Usage);
        return UsageError;
    }

    static int Validate(string packageDirectory, TextWriter output)
    {
        (PackageManifest? manifest, ModelLayout? layout, IReadOnlyList<PackageDiagnostic> diagnostics) = PackageBuilder.Validate(packageDirectory);

        foreach (PackageDiagnostic diagnostic in diagnostics) output.WriteLine(diagnostic);
        if (manifest is null || layout is null)
        {
            output.WriteLine("pacote com erro.");
            return PackageError;
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"ok: {manifest.Id}, {layout.Doors.Count} porta(s), {layout.SeatCount} banco(s), "
            + $"roda dianteira esquerda em ({layout.WheelFrontLeft.X:0.###}; {layout.WheelFrontLeft.Y:0.###}; {layout.WheelFrontLeft.Z:0.###})"));
        return Ok;
    }

    static int Print(IReadOnlyList<PackageBuildResult> results, TextWriter output)
    {
        foreach (PackageBuildResult result in results)
        {
            output.WriteLine($"{Status(result.Status)}: {Path.GetFileName(result.PackageDirectory)} ({result.Id ?? "sem id"})");
            foreach (PackageDiagnostic diagnostic in result.Diagnostics) output.WriteLine("  " + diagnostic);
        }

        if (results.Count == 0) output.WriteLine("nenhum pacote (pasta com pacote.toml) encontrado.");
        return results.Any(r => r.Status == BuildStatus.Failed) ? PackageError : Ok;
    }

    static string Status(BuildStatus status) => status switch
    {
        BuildStatus.Built => "gerado",
        BuildStatus.UpToDate => "atualizado",
        _ => "erro",
    };
}
