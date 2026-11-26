using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MelonLoader;
using MelonLoader.Utils;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Shell;
using PBSLoaderCommonExtra.Physics;
using PBSLoaderCommonExtra.Rendering;
using PBSLoaderCommonExtra.State;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Interface;
using PBSLoaderCommonUtils.Partida;

[assembly: MelonInfo(typeof(PBSLoaderCommonExtra.PBSLoaderCommonExtraMod), "PBSLoaderCommonExtra", "0.1.0", "nzrn")]
[assembly: MelonGame(null, "Proton Bus Simulator")]
[assembly: MelonAdditionalDependencies("PBSLoaderCommonUtils", "PBSLoaderCommonInterface")]

namespace PBSLoaderCommonExtra;

/// <summary>
/// Fase Extra: gera a casca dos pacotes de ônibus Extra antes de o jogo listar os ônibus e, com um ônibus Extra em uso,
/// cuida dos materiais e do estado dele.
/// </summary>
public sealed class PBSLoaderCommonExtraMod : MelonMod
{
    const string ModName = "PBSLoaderCommonExtra";

    static string ReportPath => Path.Combine(MelonEnvironment.UserDataDirectory, ModName, "relatorio.txt");

    bool _enabled;
    bool _built;
    ExtraBusRenderer? _busRenderer;
    ExtraBusState? _busState;
    ExtraPowertrain? _powertrain;
    ExtraSuspension? _suspension;
    ExtraSystemsState? _systemsState;
    Interaction.ExtraInteraction? _interaction;
    Screens.ExtraScreens? _screens;
#if FMOD
    Audio.ExtraAudio? _audio;
#endif

    /// <inheritdoc />
    public override void OnInitializeMelon()
    {
        _enabled = Sdk.Requer("2.2", ModName);
        if (!_enabled) return;
        _busRenderer = new ExtraBusRenderer(new ShaderLibrary(LoggerInstance), LoggerInstance);
        _busState = new ExtraBusState(ModName, LoggerInstance);
        _powertrain = new ExtraPowertrain(LoggerInstance);
        _suspension = new ExtraSuspension(ModName, LoggerInstance, _powertrain);
        _systemsState = new ExtraSystemsState(_busState, _powertrain);
        _interaction = new Interaction.ExtraInteraction(LoggerInstance, _busState);
        _powertrain.StartLock = _interaction.StartLockReason;
        _screens = new Screens.ExtraScreens(LoggerInstance, _busState);
        _interaction.ButtonEvent += _screens.OnButtonEvent;
        Sdk.VeiculoTrocou += _busRenderer.OnVehicleChanged;
        Sdk.VeiculoTrocou += _busState.OnVehicleChanged;
        Sdk.VeiculoTrocou += _powertrain.OnVehicleChanged;
        Sdk.VeiculoTrocou += _suspension.OnVehicleChanged;
        Sdk.QuadroTardio += _busRenderer.Tick;
        Sdk.QuadroTardio += _busState.Tick;
        Sdk.Quadro += _powertrain.Tick;
        Sdk.Quadro += _suspension.Tick;
        Sdk.Quadro += _systemsState.Tick;
        Sdk.VeiculoTrocou += _interaction.OnVehicleChanged;
        Sdk.Quadro += _interaction.Tick;
        Sdk.VeiculoTrocou += _screens.OnVehicleChanged;
        Sdk.Quadro += _screens.Tick;
#if FMOD
        _audio = new Audio.ExtraAudio(LoggerInstance, _busState, _powertrain);
        _audio.Start();
        Sdk.VeiculoTrocou += _audio.OnVehicleChanged;
        Sdk.QuadroTardio += _audio.Tick;
        Ganchos.DepoisDoSomDoMotor += _audio.OnGameEngineSound;
#endif
    }

    /// <inheritdoc />
    public override void OnLateInitializeMelon()
    {
        if (_busState is not null) _ = new StateInspector(ModName, _busState);
    }

    // A Utils escreve as gavetas pendentes ao fechar, mas só o que já foi gravado nelas; o estado desde a última
    // gravação periódica entra aqui.
    /// <inheritdoc />
    public override void OnGUI() => _interaction?.OnGUI();

    public override void OnApplicationQuit()
    {
#if FMOD
        _audio?.Stop();
#endif
        _busState?.Save();
        Salvos.GravarAgora();
    }

    // A lista de ônibus já está montada quando a tela de escolha carrega (visto no jogo), então a geração acontece uma
    // vez, assim que o jogo define a pasta de mods no menu. Gerar de novo com a lista montada poderia apagar a casca de
    // um ônibus já listado.
    /// <inheritdoc />
    public override void OnUpdate()
    {
        if (!_enabled || _built) return;
        string buses = Caminhos.ModsDeOnibus;
        if (string.IsNullOrEmpty(buses) || !Directory.Exists(buses)) return;

        _built = true;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            Report(PackageBuilder.BuildAll(buses), clock.ElapsedMilliseconds);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LoggerInstance.Error("não foi possível gerar os pacotes Extra: " + e.Message);
            Avisos.Notificar(ModName, "build", Gravidade.Falha, "Fase Extra: ônibus não gerados", "Pasta de ônibus inacessível; veja o log");
        }
    }

    void Report(IReadOnlyList<PackageBuildResult> results, long elapsedMs)
    {
        int failed = results.Count(r => r.Status == BuildStatus.Failed);
        LoggerInstance.Msg($"{results.Count} pacote(s): {results.Count(r => r.Status == BuildStatus.Built)} gerado(s), "
            + $"{results.Count(r => r.Status == BuildStatus.UpToDate)} atualizado(s), {failed} com erro, {elapsedMs} ms");

        var text = new StringBuilder();
        foreach (PackageBuildResult result in results)
        {
            string folder = Path.GetFileName(result.PackageDirectory);
            text.AppendLine($"[{result.Status}] {folder} ({result.Id ?? "sem id"})");
            foreach (PackageDiagnostic diagnostic in result.Diagnostics)
            {
                text.AppendLine("  " + diagnostic);
                if (diagnostic.Severity == DiagnosticSeverity.Error) LoggerInstance.Error($"{folder}: {diagnostic}");
                else LoggerInstance.Warning($"{folder}: {diagnostic}");
            }
        }

        WriteReport(text.ToString());
        if (failed > 0)
            Avisos.Notificar(ModName, "build", Gravidade.Falha, $"Fase Extra: {failed} ônibus com erro", "Detalhes em UserData/PBSLoaderCommonExtra/relatorio.txt");
    }

    void WriteReport(string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath)!);
            File.WriteAllText(ReportPath, text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LoggerInstance.Warning("não foi possível gravar o relatório: " + e.Message);
        }
    }
}
