using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using MelonLoader;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Rendering;
using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonExtra.Core.State.Persistence;
using PBSLoaderCommonExtra.Core.State.Session;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Interface;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace PBSLoaderCommonExtra.State;

/// <summary>
/// Estado do ônibus Extra que o jogador dirige: lê os valores do jogo, avança a simulação e grava pela gaveta global da
/// Utils, numa chave por id de pacote. A gravação periódica só acontece quando algum valor salvo mudou; a da troca de
/// veículo e a do fechamento do jogo acontecem sempre.
/// </summary>
internal sealed class ExtraBusState
{
    // Chave pelo id do pacote, e não pela gaveta do ônibus: o nome que a Utils usa nela vem do jogo e pode faltar ou
    // repetir entre pacotes diferentes, e o salvo de um ônibus iria parar em outro.
    const string SaveKeyPrefix = "estado/";

    readonly string _modName;
    readonly MelonLogger.Instance _log;
    BusStateSession? _session;
    GameValueBinding? _gameValues;
    string? _saveKey;

    public ExtraBusState(string modName, MelonLogger.Instance log)
    {
        _modName = modName;
        _log = log;
    }

    /// <summary>Id do pacote do ônibus atual, ou null quando ele não é Extra.</summary>
    public string? BusId { get; private set; }

    /// <summary>Sessão do ônibus atual, ou null.</summary>
    public BusStateSession? Session => _session;

    /// <summary>O <c>pacote.toml</c> do ônibus Extra atual, enquanto há sessão de estado.</summary>
    public PackageManifest? Manifest { get; private set; }

    Gaveta Store => Salvos.Global(_modName);

    public void OnVehicleChanged()
    {
        Save();
        _session = null;
        Manifest = null;
        _gameValues = null;
        _saveKey = null;
        BusId = Veiculo.Existe ? ExtraShaders.ExtraBusId(Veiculo.Pasta) : null;
        if (BusId is not null && !TryStart(BusId)) BusId = null;
    }

    public void Tick()
    {
        if (_session is null) return;
        _gameValues!.Copy();
        if (_session.Tick(Time.deltaTime, Time.unscaledDeltaTime)) Write(_session.Capture(DateTimeOffset.UtcNow, onlyIfChanged: true));
    }

    /// <summary>Grava o estado atual, mudado ou não.</summary>
    public void Save() => Write(_session?.Capture(DateTimeOffset.UtcNow));

    bool TryStart(string busId)
    {
        string packageDirectory = Path.GetDirectoryName(Veiculo.Pasta.TrimEnd('/', '\\'))!;
        ManifestReadResult manifest = PackageManifestReader.Read(packageDirectory);
        if (!manifest.Succeeded)
        {
            _log.Error($"{busId}: pacote.toml inválido; o estado do ônibus não será simulado nem salvo");
            return false;
        }

        string saveKey = SaveKeyPrefix + busId;
        try
        {
            BusStateSession session = BusStateSession.Start(manifest.Manifest!.Values, Store.Ler<JsonElement>(saveKey), DateTimeOffset.UtcNow);
            var gameValues = new GameValueBinding(session.Registry, GameReaders());
            (_session, _gameValues, _saveKey) = (session, gameValues, saveKey);
            Manifest = manifest.Manifest;
        }
        catch (ArgumentException e)
        {
            _log.Error($"{busId}: estado do ônibus não iniciado: {e.Message}");
            return false;
        }

        Report(busId, _session.Restore);
        return true;
    }

    void Write(SavedState? saved)
    {
        if (saved is not null && _saveKey is not null) Store.Gravar(_saveKey, saved);
    }

    void Report(string busId, RestoreResult restore)
    {
        string offline = restore.OfflineSeconds > 0 ? $", {restore.OfflineSeconds / 60:0} min com o jogo fechado" : "";
        _log.Msg($"{busId}: estado {restore.Status}, {restore.Restored} valor(es) de volta{offline}");
        if (restore.IgnoredNames.Count > 0) _log.Warning($"{busId}: valores salvos que o pacote não declara mais: {string.Join(", ", restore.IgnoredNames)}");
        if (restore.InvalidNames.Count > 0) _log.Warning($"{busId}: valores salvos ilegíveis, descartados: {string.Join(", ", restore.InvalidNames)}");
        if (!restore.CanSave)
            Avisos.Notificar(_modName, "salvo-novo", Gravidade.Aviso, "Fase Extra: salvo de versão mais nova",
                $"{busId}: o estado não será gravado para não perder o salvo da versão mais nova");
    }

    static double AsNumber(bool value) => value ? 1 : 0;

    static Dictionary<string, Func<double>> GameReaders() => new()
    {
        [BuiltInValues.GameSpeed] = () => Veiculo.VelocidadeKmh,
        ["jogo.rpm"] = () => Veiculo.Motor.Rpm,
        ["jogo.marcha"] = () => Veiculo.Cambio.Marcha,
        [BuiltInValues.GameThrottle] = () => Veiculo.Pedais.Acelerador,
        ["jogo.freio"] = () => Veiculo.Pedais.Freio,
        ["jogo.eletrica"] = () => AsNumber(Veiculo.EletricaLigada),
        [BuiltInValues.GameEngine] = () => AsNumber(Veiculo.Motor.Ligado),
        ["jogo.freio_de_mao"] = () => AsNumber(Veiculo.Pedais.FreioDeMaoPuxado),
        ["jogo.portas_abertas"] = () => AsNumber(Veiculo.Portas.AlgumaAberta),
        ["jogo.farol"] = () => AsNumber(Veiculo.Luzes.Farol != Farol.Desligado),
        ["jogo.farol_alto"] = () => AsNumber(Veiculo.Luzes.Farol == Farol.Alto),
        ["jogo.seta_esquerda"] = () => AsNumber(Veiculo.Luzes.Seta is Seta.Esquerda or Seta.Alerta),
        ["jogo.seta_direita"] = () => AsNumber(Veiculo.Luzes.Seta is Seta.Direita or Seta.Alerta),
        ["jogo.pisca_aceso"] = () => AsNumber(Veiculo.Luzes.PiscaAceso),
        ["jogo.re"] = () => AsNumber(Veiculo.Luzes.Re),
        ["jogo.parada_solicitada"] = () => AsNumber(Veiculo.Cabine.ParadaSolicitada),
    };
}
