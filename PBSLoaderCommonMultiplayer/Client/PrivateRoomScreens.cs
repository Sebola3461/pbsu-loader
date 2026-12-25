using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using PBSLoaderCommonInterface;
using PBSLoaderCommonMultiplayer.Protocol.Content;
using PBSLoaderCommonMultiplayer.Protocol.Host;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Servers;
using PBSLoaderCommonUtils.Partida;
using UnityEngine;
using PBSLoaderCommonInterface.Localization;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>Destino de uma entrada em sala privada P2P: ou o próprio jogador abrindo a sala, ou entrando num amigo.</summary>
    internal sealed record PrivateRoomTarget(
        bool IsHost,
        PrivateRoomConfig? HostConfig,
        int HostPort,
        IPEndPoint? GuestEndPoint,
        byte[]? ExpectedPublicKey,
        string? Password,
        string DisplayName,
        string? MapsFolder = null);

    /// <summary>
    /// Telas do modo Sala Privada P2P (LAN / Radmin VPN / Hamachi): escolha de mapa + configurações da sala pelo host,
    /// e seleção livre de qualquer ônibus e pintura instalados na pasta local do jogador (sem lista estática de mods).
    /// </summary>
    internal sealed class PrivateRoomScreens : IDisposable
    {
        static string[] HostSteps => new[] { UiText.Get("mp.room"), UiText.Get("mods.origin_bus"), UiText.Get("select.paint"), UiText.Get("select.line") };
        static string[] GuestSteps => new[] { UiText.Get("mp.step_server"), UiText.Get("mods.origin_bus"), UiText.Get("select.paint"), UiText.Get("select.line") };
        static readonly byte[] MaxPlayerOptions = { 4, 8, 12, 16 };
        const string DefaultSkinLabel = "(Pintura padrão)";

        readonly Func<string> _playerName;
        readonly Func<string> _guestPassword;
        readonly Action _backToServers;
        readonly Action _openProfileModal;
        readonly Func<PrivateRoomTarget, LocalMapInfo, LocalBusInfo, string?, string?> _enterLine;
        readonly Func<LocalMapInfo, LocalBusInfo, string?, string?> _switchVehicle;

        readonly Dictionary<string, PreviewImage> _busPreviews = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, PreviewImage> _skinPreviews = new(StringComparer.OrdinalIgnoreCase);

        IReadOnlyList<LocalMapInfo> _maps = Array.Empty<LocalMapInfo>();
        IReadOnlyList<LocalBusInfo> _buses = Array.Empty<LocalBusInfo>();
        IReadOnlyList<ShareableAddress> _shareAddresses = Array.Empty<ShareableAddress>();

        bool _isHostFlow;
        bool _inSessionMode;
        bool _showAdvancedNetwork;
        bool _showDrivingOptions;
        ServerEntry? _guestServer;
        LocalMapInfo? _selectedMap;
        LocalBusInfo? _selectedBus;
        string? _selectedSkin;
        string _roomName = "";
        string _roomPassword = "";
        int _maxPlayersIndex = 1; // 8 jogadores
        RoomTrafficLevel _trafficLevel = RoomTrafficLevel.Normal;
        byte _failureFrequency;
        string _portText = ServerAddress.DefaultPort.ToString(CultureInfo.InvariantCulture);
        string? _enterError;

        internal PrivateRoomScreens(
            Func<string> playerName,
            Func<string> guestPassword,
            Action backToServers,
            Func<PrivateRoomTarget, LocalMapInfo, LocalBusInfo, string?, string?> enterLine,
            Func<LocalMapInfo, LocalBusInfo, string?, string?> switchVehicle,
            Action? openProfileModal = null)
        {
            _playerName = playerName;
            _guestPassword = guestPassword;
            _backToServers = backToServers;
            _openProfileModal = openProfileModal ?? (() => { });
            _enterLine = enterLine;
            _switchVehicle = switchVehicle;

            CreateRoom = BuildCreateRoom();
            Buses = BuildBuses();
            Skins = BuildSkins();
        }

        internal TelaCheia CreateRoom { get; }
        internal TelaCheia Buses { get; }
        internal TelaCheia Skins { get; }
        internal bool InSessionMode => _inSessionMode;

        /// <summary>Abre o assistente para criar uma nova sala privada P2P.</summary>
        internal void OpenCreateRoom()
        {
            _isHostFlow = true;
            _inSessionMode = false;
            _guestServer = null;
            _enterError = null;
            if (string.IsNullOrWhiteSpace(_roomName))
            {
                string who = (_playerName() ?? "").Trim();
                _roomName = who.Length > 0 ? UiText.Format("mp.room.default_name", who) : UiText.Get("mp.room.default_name_plain");
            }
            RefreshLocalMaps();
            RefreshShareAddresses();
            CreateRoom.Abrir();
        }

        /// <summary>Abre o seletor de ônibus local para entrar numa sala privada de um amigo.</summary>
        internal void OpenJoin(ServerEntry server, LocalMapInfo localMap)
        {
            _isHostFlow = false;
            _inSessionMode = false;
            _guestServer = server;
            _selectedMap = localMap;
            _enterError = null;
            RefreshLocalBuses();
            ConfigureBusAndSkinChrome();
            Buses.Abrir();
        }

        /// <summary>Abre o seletor de ônibus local durante uma sala privada ativa para trocar de veículo sem desconectar.</summary>
        internal void OpenInSessionSwitch(LocalMapInfo currentMap)
        {
            _inSessionMode = true;
            _selectedMap = currentMap;
            _enterError = null;
            RefreshLocalBuses();
            ConfigureBusAndSkinChrome();
            Buses.Abrir();
        }

        void ConfigureBusAndSkinChrome()
        {
            if (_inSessionMode)
            {
                Buses.Titulo = UiText.Get("mp.room.switch_bus");
                Buses.Trilha = UiText.Get("mp.room.trail_switch");
                Buses.Etapas = null;
                Skins.Titulo = UiText.Get("mp.room.switch_skin");
                Skins.Trilha = UiText.Get("mp.room.trail_switch");
                Skins.Etapas = null;
            }
            else
            {
                string[] steps = _isHostFlow ? HostSteps : GuestSteps;
                Buses.Titulo = UiText.Get("mp.room.pick_your_bus");
                Buses.Trilha = UiText.Get("mp.room.trail");
                Buses.Etapas = steps;
                Skins.Titulo = UiText.Get("mp.pick_skin");
                Skins.Trilha = UiText.Get("mp.room.trail");
                Skins.Etapas = steps;
            }
        }

        internal void CloseAll()
        {
            _inSessionMode = false;
            if (Skins.Aberta) Skins.Fechar();
            if (Buses.Aberta) Buses.Fechar();
            if (CreateRoom.Aberta) CreateRoom.Fechar();
        }

        internal void ClearPreviews()
        {
            foreach (PreviewImage img in _busPreviews.Values) img.Dispose();
            _busPreviews.Clear();
            foreach (PreviewImage img in _skinPreviews.Values) img.Dispose();
            _skinPreviews.Clear();
        }

        void RefreshLocalMaps()
        {
            _maps = LocalModCatalog.ScanMaps(Caminhos.ModsDeMapas);
            if (_selectedMap == null || !_maps.Any(m => string.Equals(m.MapFile, _selectedMap.MapFile, StringComparison.OrdinalIgnoreCase)))
                _selectedMap = _maps.FirstOrDefault();
        }

        void RefreshLocalBuses()
        {
            ClearPreviews();
            _buses = LocalModCatalog.ScanBuses(Caminhos.ModsDeOnibus);
            if (_selectedBus == null || !_buses.Any(b => string.Equals(b.Id, _selectedBus.Id, StringComparison.OrdinalIgnoreCase)))
                SelectBus(_buses.FirstOrDefault());
            else
                SelectBus(_buses.First(b => string.Equals(b.Id, _selectedBus.Id, StringComparison.OrdinalIgnoreCase)));
        }

        void RefreshShareAddresses() => _shareAddresses = PrivateRoomHost.DetectShareAddresses(ParsedPort());

        void SelectBus(LocalBusInfo? bus)
        {
            _selectedBus = bus;
            _enterError = null;
            _selectedSkin = bus is { Skins.Count: > 0 } ? bus.Skins[0] : DefaultSkinLabel;
            if (bus != null) EnsureBusPreview(bus);
        }

        void SelectSkin(string skin)
        {
            _selectedSkin = skin;
            _enterError = null;
            if (_selectedBus != null && skin != DefaultSkinLabel) EnsureSkinPreview(_selectedBus, skin);
        }

        int ParsedPort() =>
            int.TryParse(_portText?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int p) && p is >= 1024 and <= 65535
                ? p
                : ServerAddress.DefaultPort;

        bool IsPortValid() =>
            int.TryParse(_portText?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int p) && p is >= 1024 and <= 65535;

        string PrimaryShareAddress() =>
            _shareAddresses.Count > 0
                ? _shareAddresses[0].AddressText
                : $"127.0.0.1:{ParsedPort()}";

        void CopyPrimaryAddress()
        {
            RefreshShareAddresses();
            string addr = PrimaryShareAddress();
            GUIUtility.systemCopyBuffer = addr;
            PBSLoaderCommonUtils.Interface.Avisos.Notificar(
                PBSLoaderCommonMultiplayerMod.ModName, "p2p-ip",
                PBSLoaderCommonUtils.Interface.Gravidade.Info,
                UiText.Get("mp.room.address_copied"),
                UiText.Format("mp.room.address_copied_body", addr));
        }

        bool HasVpnAddress() =>
            _shareAddresses.Any(a =>
                a.Label.Contains("Radmin", StringComparison.OrdinalIgnoreCase)
                || a.Label.Contains("Hamachi", StringComparison.OrdinalIgnoreCase)
                || a.Label.Contains("VPN", StringComparison.OrdinalIgnoreCase)
                || a.Label.Contains("ZeroTier", StringComparison.OrdinalIgnoreCase)
                || a.Label.Contains("Tailscale", StringComparison.OrdinalIgnoreCase));

        bool IsPlayerNameDefaultOrInvalid()
        {
            string name = (_playerName() ?? "").Trim();
            return Protocol.Validation.TextRules.NormalizePlayerName(name) == null
                || string.Equals(name, "Jogador", StringComparison.OrdinalIgnoreCase);
        }

        string NetworkAlertTitle() =>
            _shareAddresses.Count == 0 ? UiText.Get("mp.room.net_none")
            : HasVpnAddress() ? UiText.Get("mp.room.net_vpn")
            : UiText.Get("mp.room.net_lan");

        NivelAlerta NetworkAlertLevel() =>
            _shareAddresses.Count == 0 ? NivelAlerta.Perigo
            : HasVpnAddress() ? NivelAlerta.Info
            : NivelAlerta.Aviso;

        string NetworkAlertBody() =>
            _shareAddresses.Count == 0
                ? UiText.Get("mp.room.net_none_body")
                : HasVpnAddress()
                    ? UiText.Format("mp.room.net_vpn_body", _shareAddresses[0].Label)
                    : UiText.Get("mp.room.net_lan_body");

        string TrafficNote() =>
            RoomTraffic.ConfigOf(_trafficLevel) is { } config
                ? UiText.Format("mp.room.traffic_note", config.MaxVehicles)
                : UiText.Get("mp.room.traffic_off_note");

        FailureRules RoomFailures() =>
            _failureFrequency > 0 && BusWorkshop.AllowedFailures is { } allowed
                ? new FailureRules((ulong)System.Random.Shared.NextInt64(), true, _failureFrequency, allowed(), 100)
                : FailureRules.Off;

        TelaCheia BuildCreateRoom()
        {
            TelaCheia screen = Telas.Criar(PBSLoaderCommonMultiplayerMod.ModName, "criar-sala", UiText.Get("mp.room.create_title"));
            screen.Trilha = UiText.Get("mp.room.trail");
            screen.Etapas = HostSteps;
            screen.Etapa = 0;
            screen.Lista(() => _maps, m => m.Name, m => { _selectedMap = m; _enterError = null; }, m => m == _selectedMap,
                    m => m.MapFile, UiText.Get("mp.room.no_maps"), busca: true)
                .AcaoDaLista(UiText.Get("mp.room.refresh_maps"), () => { RefreshLocalMaps(); RefreshShareAddresses(); }, Icones.Atualizar)
                .Resumo(BuildCreateHero, UiText.Get("mp.private_room"))
                .Voltar(_backToServers)
                .Avancar(() => UiText.Get("mp.choose_bus"), () => CreateRoomBlocker() == null, () =>
                {
                    RefreshLocalBuses();
                    ConfigureBusAndSkinChrome();
                    Buses.Abrir();
                })
                .Status(() => CreateRoomBlocker() ?? UiText.Format("mp.room.status_map", _selectedMap!.Name, MaxPlayerOptions[_maxPlayersIndex]));

            screen.Detalhes
                .Se(IsPlayerNameDefaultOrInvalid)
                .Alerta(
                    () => Protocol.Validation.TextRules.NormalizePlayerName((_playerName() ?? "").Trim()) == null
                        ? UiText.Get("mp.room.name_invalid")
                        : UiText.Get("mp.room.name_default"),
                    () => Protocol.Validation.TextRules.NormalizePlayerName((_playerName() ?? "").Trim()) == null ? NivelAlerta.Perigo : NivelAlerta.Aviso,
                    () => UiText.Get("mp.your_profile"))
                .BotaoAcao(UiText.Get("mp.room.change_my_name"), _openProfileModal, icone: Icones.Contato)
                .FimSe()
                .Secao(UiText.Get("mp.room.settings"))
                .Campo(UiText.Get("mp.room.name"), () => _roomName, v => _roomName = v ?? "", UiText.Get("mp.room.name_hint"),
                    v => string.IsNullOrWhiteSpace(v) ? UiText.Get("mp.room.name_required") : null)
                .Campo(UiText.Get("mp.room.password_optional"), () => _roomPassword, v => _roomPassword = v ?? "", UiText.Get("mp.room.password_hint"))
                .Secao(UiText.Get("mp.room.player_limit"))
                .Abas(() => _maxPlayersIndex, i => _maxPlayersIndex = Math.Clamp(i, 0, MaxPlayerOptions.Length - 1),
                    () => "4", () => "8", () => "12", () => "16")
                .Secao(UiText.Get("mp.room.traffic"))
                .Abas(() => (int)_trafficLevel, i => _trafficLevel = (RoomTrafficLevel)Math.Clamp(i, 0, (int)RoomTrafficLevel.Heavy),
                    () => UiText.Get("mp.room.traffic_off"), () => UiText.Get("mp.room.traffic_light"),
                    () => UiText.Get("mp.room.traffic_normal"), () => UiText.Get("mp.room.traffic_heavy"))
                .Alerta(TrafficNote, NivelAlerta.Info)
                .Se(() => BusWorkshop.AllowedFailures != null)
                .Secao(UiText.Get("failures.title"))
                .Abas(() => _failureFrequency, i => _failureFrequency = (byte)Math.Clamp(i, 0, FailureRules.MaxFrequency),
                    () => UiText.Get("failures.frequency.off"), () => UiText.Get("failures.frequency.rare"),
                    () => UiText.Get("failures.frequency.normal"), () => UiText.Get("failures.frequency.frequent"))
                .Alerta(() => UiText.Get(_failureFrequency == 0 ? "mp.room.failures_off_note" : "mp.room.failures_note"), NivelAlerta.Info)
                .FimSe()
                .Secao(UiText.Get("mp.room.invite"))
                .Alerta(NetworkAlertBody, NetworkAlertLevel, NetworkAlertTitle)
                .Valor(UiText.Get("mp.room.your_address"), () => _shareAddresses.Count > 0 ? $"{_shareAddresses[0].AddressText} ({_shareAddresses[0].Label})" : UiText.Get("mp.room.no_ipv4"))
                .BotaoAcao(UiText.Get("mp.room.copy_address"), CopyPrimaryAddress, icone: Icones.Link)
                .SecaoRecolhivel(UiText.Get("mp.room.advanced"), () => _showAdvancedNetwork, v => _showAdvancedNetwork = v)
                .Se(() => _showAdvancedNetwork)
                .Campo(UiText.Get("mp.room.udp_port"), () => _portText, v => { _portText = v ?? ""; RefreshShareAddresses(); }, UiText.Get("mp.room.port_hint"),
                    _ => IsPortValid() ? null : UiText.Get("mp.room.port_rule"))
                .FimSe()
                .Se(() => _showAdvancedNetwork && _shareAddresses.Count > 1)
                .Valor(UiText.Get("mp.room.alternative"), () => $"{_shareAddresses[1].AddressText} ({_shareAddresses[1].Label})")
                .FimSe();

            return screen;
        }

        TelaCheia BuildBuses()
        {
            TelaCheia screen = Telas.Criar(PBSLoaderCommonMultiplayerMod.ModName, "p2p-onibus", UiText.Get("mp.room.pick_your_bus"));
            screen.Trilha = UiText.Get("mp.room.trail");
            screen.Etapas = HostSteps;
            screen.Etapa = 1;
            screen.Lista(() => _buses, b => b.DisplayName, SelectBus, b => b == _selectedBus,
                    b => b.Skins.Count > 0 ? UiText.Format("mp.n_skins", b.Skins.Count) : UiText.Get("meta.default_paint"),
                    UiText.Get("mp.room.no_buses"), busca: true)
                .AcaoDaLista(UiText.Get("mp.refresh"), RefreshLocalBuses, Icones.Atualizar)
                .Previa(() => BusPreviewTexture(_selectedBus), () => _selectedBus == null ? UiText.Get("mp.room.pick_any_bus") : _selectedBus.DisplayName)
                .Resumo(BuildBusHero, UiText.Get("fullscreen.preview"))
                .Voltar(() =>
                {
                    if (_inSessionMode)
                    {
                        _inSessionMode = false;
                        ClearPreviews();
                        screen.Fechar();
                    }
                    else if (_isHostFlow)
                    {
                        CreateRoom.Abrir();
                    }
                    else
                    {
                        _backToServers();
                    }
                })
                .Avancar(() => _selectedBus is { Skins.Count: > 0 } ? UiText.Get("select.choose_paint") : (_inSessionMode ? UiText.Get("mp.room.switch_bus") : UiText.Get("mp.choose_line")),
                    () => _selectedBus != null && _selectedMap != null,
                    () =>
                    {
                        if (_selectedBus == null) return;
                        if (_selectedBus.Skins.Count > 0)
                        {
                            if (_selectedSkin == null || !_selectedBus.Skins.Contains(_selectedSkin, StringComparer.Ordinal))
                                _selectedSkin = _selectedBus.Skins[0];
                            EnsureSkinPreview(_selectedBus, _selectedSkin);
                            Skins.Abrir();
                        }
                        else
                        {
                            FinishSelection(null);
                        }
                    })
                .Status(() => _enterError ?? (_selectedBus == null
                    ? UiText.Get("mp.room.pick_installed_bus")
                    : _inSessionMode
                        ? UiText.Format("mp.room.switch_to", _selectedBus.DisplayName)
                        : UiText.Format("mp.room.bus_p2p", _selectedBus.DisplayName)));

            screen.Detalhes
                .Se(() => _inSessionMode)
                .Alerta(
                    () => _isHostFlow
                        ? UiText.Get("mp.room.switch_note_host")
                        : UiText.Get("mp.room.switch_note_guest"),
                    NivelAlerta.Aviso,
                    UiText.Get("mp.room.switch_in_session"))
                .FimSe()
                .Secao(UiText.Get("mp.private_room"))
                .Valor(UiText.Get("mp.room"), CurrentRoomDisplayName)
                .Valor(UiText.Get("mods.origin_map"), () => _selectedMap?.Name ?? "—")
                .Alerta(() => UiText.Get("mp.room.any_bus_note"), NivelAlerta.Info)
                .SecaoRecolhivel(() => UiText.Format("mp.driving_options", ContentScreens.VehicleOptionsSummary()), () => _showDrivingOptions, v => _showDrivingOptions = v)
                .Se(() => _showDrivingOptions);
            ContentScreens.AddVehicleOptions(screen.Detalhes);
            screen.Detalhes.FimSe();
            return screen;
        }

        TelaCheia BuildSkins()
        {
            TelaCheia screen = Telas.Criar(PBSLoaderCommonMultiplayerMod.ModName, "p2p-pintura", UiText.Get("mp.pick_skin"));
            screen.Trilha = UiText.Get("mp.room.trail");
            screen.Etapas = HostSteps;
            screen.Etapa = 2;
            screen.Lista(SkinList, SkinDisplayName, SelectSkin, s => s == _selectedSkin,
                    s => s == DefaultSkinLabel ? UiText.Get("select.default") : UiText.Get("mp.room.local_skin"),
                    UiText.Get("mp.no_skins"), busca: true)
                .Previa(SkinPreviewTexture, () => _selectedBus?.DisplayName ?? "")
                .Resumo(BuildSkinHero, UiText.Get("select.paint"))
                .Voltar(() => Buses.Abrir())
                .Avancar(() => _inSessionMode ? UiText.Get("mp.room.switch_bus") : (_isHostFlow ? UiText.Get("mp.room.choose_line_create") : UiText.Get("mp.choose_line")),
                    () => _selectedBus != null && _selectedMap != null,
                    () => FinishSelection(_selectedSkin == DefaultSkinLabel ? null : _selectedSkin))
                .Status(() => _enterError ?? (_selectedSkin != null ? UiText.Format("mp.skin_value", SkinDisplayName(_selectedSkin)) : UiText.Get("mp.pick_a_skin")));

            screen.Detalhes
                .Se(() => _inSessionMode)
                .Alerta(
                    () => _isHostFlow
                        ? UiText.Get("mp.room.switch_note_host2")
                        : UiText.Get("mp.room.switch_note_guest2"),
                    NivelAlerta.Aviso,
                    UiText.Get("mp.room.switch_in_session"))
                .FimSe()
                .Secao(UiText.Get("mp.summary"))
                .Valor(UiText.Get("mp.room"), CurrentRoomDisplayName)
                .Valor(UiText.Get("mods.origin_map"), () => _selectedMap?.Name ?? "—")
                .Valor(UiText.Get("mods.origin_bus"), () => _selectedBus?.DisplayName ?? "—")
                .Valor(UiText.Get("select.paint"), () => _selectedSkin != null ? SkinDisplayName(_selectedSkin) : UiText.Get("select.default"))
                .SecaoRecolhivel(() => UiText.Format("mp.driving_options", ContentScreens.VehicleOptionsSummary()), () => _showDrivingOptions, v => _showDrivingOptions = v)
                .Se(() => _showDrivingOptions);
            ContentScreens.AddVehicleOptions(screen.Detalhes);
            screen.Detalhes.FimSe();
            return screen;
        }

        void FinishSelection(string? skin)
        {
            if (_selectedMap == null || _selectedBus == null) return;
            _enterError = null;
            if (_inSessionMode)
            {
                LocalMapInfo map = _selectedMap;
                LocalBusInfo bus = _selectedBus;
                string extra = _isHostFlow
                    ? UiText.Get("mp.room.switch_confirm_host")
                    : UiText.Get("mp.room.switch_confirm_guest");
                Telas.Confirmar(
                    UiText.Get("mp.room.switch_now"),
                    UiText.Format("mp.room.switch_confirm", bus.DisplayName, skin != null ? $" ({SkinDisplayName(skin)})" : "", extra),
                    UiText.Get("mp.room.switch_bus"),
                    () =>
                    {
                        string? err = _switchVehicle(map, bus, skin);
                        if (err != null)
                        {
                            _enterError = err;
                            ErrorModal.Show(UiText.Get("mp.room.switch_failed"), err);
                            return;
                        }
                        ClearPreviews();
                        CloseAll();
                    });
                return;
            }

            PrivateRoomTarget target = _isHostFlow
                ? new PrivateRoomTarget(
                    IsHost: true,
                    HostConfig: new PrivateRoomConfig(_roomName.Trim(), _selectedMap.Name, MaxPlayerOptions[_maxPlayersIndex], string.IsNullOrEmpty(_roomPassword) ? null : _roomPassword,
                        Traffic: _trafficLevel, Failures: RoomFailures()),
                    HostPort: ParsedPort(),
                    GuestEndPoint: null,
                    ExpectedPublicKey: null,
                    Password: string.IsNullOrEmpty(_roomPassword) ? null : _roomPassword,
                    DisplayName: _roomName.Trim(),
                    MapsFolder: _selectedMap.MapsFolder)
                : new PrivateRoomTarget(
                    IsHost: false,
                    HostConfig: null,
                    HostPort: 0,
                    GuestEndPoint: _guestServer?.EndPoint,
                    ExpectedPublicKey: _guestServer?.Info?.ServerPublicKey,
                    Password: _guestPassword(),
                    DisplayName: CurrentRoomDisplayName());

            string? error = _enterLine(target, _selectedMap, _selectedBus, skin);
            if (error != null)
            {
                _enterError = error;
                ErrorModal.Show(UiText.Get("mp.room.join_failed"), error);
                return;
            }
            ClearPreviews();
            CloseAll();
        }

        string? CreateRoomBlocker()
        {
            if (Protocol.Validation.TextRules.NormalizePlayerName((_playerName() ?? "").Trim()) == null)
                return UiText.Get("mp.room.block_name");
            if (_selectedMap == null) return UiText.Get("mp.room.block_map");
            if (string.IsNullOrWhiteSpace(_roomName)) return UiText.Get("mp.room.name_required");
            if (!IsPortValid()) return UiText.Get("mp.room.block_port");
            return null;
        }

        ResumoCentral? BuildCreateHero()
        {
            if (_selectedMap == null) return null;
            string netKind = _shareAddresses.Count == 0 ? UiText.Get("mp.room.no_ipv4_short") : HasVpnAddress() ? _shareAddresses[0].Label : UiText.Get("mp.room.local_lan");
            (string, string)[] metrics =
            {
                (UiText.Get("mods.origin_map"), _selectedMap.Name),
                (UiText.Get("mp.room.limit"), UiText.Format("mp.room.up_to", MaxPlayerOptions[_maxPlayersIndex])),
                (UiText.Get("mp.access"), string.IsNullOrEmpty(_roomPassword) ? UiText.Get("mp.room.open") : UiText.Get("mp.with_password")),
                (UiText.Get("mp.room.network"), netKind),
            };
            string addr = _shareAddresses.Count > 0 ? $"{_shareAddresses[0].AddressText} ({_shareAddresses[0].Label})" : UiText.Get("mp.room.configure_network");
            bool alert = _shareAddresses.Count == 0 || !HasVpnAddress();
            string highlight = _shareAddresses.Count == 0
                ? UiText.Get("mp.room.hero_no_net")
                : !HasVpnAddress()
                    ? UiText.Get("mp.room.hero_lan")
                    : UiText.Get("mp.room.hero_ok");
            return new ResumoCentral(UiText.Get("mp.private_room_p2p"), string.IsNullOrWhiteSpace(_roomName) ? UiText.Get("mp.room.default_name_plain") : _roomName.Trim(),
                UiText.Format("mp.room.suggested_address", addr), metrics, highlight, alert);
        }

        ResumoCentral? BuildBusHero()
        {
            if (_selectedBus == null) return null;
            (string, string)[] metrics =
            {
                (UiText.Get("mods.origin_map"), _selectedMap?.Name ?? "—"),
                (UiText.Get("meta.paints"), _selectedBus.Skins.Count.ToString(CultureInfo.InvariantCulture)),
                (UiText.Get("mp.mode"), UiText.Get("mp.room.mode_full")),
            };
            return new ResumoCentral(UiText.Get("mp.room.your_local_bus"), _selectedBus.DisplayName, _selectedBus.Id, metrics,
                UiText.Get("mp.room.bus_shared_note"));
        }

        ResumoCentral? BuildSkinHero()
        {
            if (_selectedBus == null) return null;
            string skinName = _selectedSkin != null ? SkinDisplayName(_selectedSkin) : UiText.Get("select.default");
            (string, string)[] metrics =
            {
                (UiText.Get("mods.origin_bus"), _selectedBus.DisplayName),
                (UiText.Get("mods.origin_map"), _selectedMap?.Name ?? "—"),
                (UiText.Get("mp.mode"), UiText.Get("mp.room.mode_no_lod")),
            };
            return new ResumoCentral(UiText.Get("mp.room.selected_skin"), skinName, _selectedBus.DisplayName, metrics,
                _inSessionMode
                    ? UiText.Get("mp.room.click_switch")
                    : UiText.Get("mp.room.go_line"));
        }

        IReadOnlyList<string> SkinList() =>
            _selectedBus is { Skins.Count: > 0 } ? _selectedBus.Skins : new[] { DefaultSkinLabel };

        string CurrentRoomDisplayName() =>
            _isHostFlow
                ? (string.IsNullOrWhiteSpace(_roomName) ? UiText.Get("mp.room.default_name_plain") : _roomName.Trim())
                : (_guestServer?.Info?.ServerName ?? _guestServer?.Address.ToString() ?? UiText.Get("mp.room.default_name_plain"));

        static string SkinDisplayName(string skinFile)
        {
            if (skinFile == DefaultSkinLabel) return UiText.Get("mp.room.default_skin_label");
            string stem = Path.GetFileNameWithoutExtension(skinFile);
            return string.IsNullOrWhiteSpace(stem) ? skinFile : stem;
        }

        void EnsureBusPreview(LocalBusInfo bus)
        {
            if (string.IsNullOrEmpty(bus.PreviewPath) || _busPreviews.ContainsKey(bus.Id)) return;
            var img = new PreviewImage();
            _busPreviews[bus.Id] = img;
            string path = bus.PreviewPath;
            Task.Run(() =>
            {
                try
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    Telas.NaThreadPrincipal(() => img.Load(bytes));
                }
                catch
                {
                }
            });
        }

        void EnsureSkinPreview(LocalBusInfo bus, string skinFile)
        {
            string key = bus.Id + "|" + skinFile;
            if (_skinPreviews.ContainsKey(key)) return;
            string? path = LocalModCatalog.FindSkinPreview(bus, skinFile);
            if (path == null) return;
            var img = new PreviewImage();
            _skinPreviews[key] = img;
            Task.Run(() =>
            {
                try
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    Telas.NaThreadPrincipal(() => img.Load(bytes));
                }
                catch
                {
                }
            });
        }

        Texture? BusPreviewTexture(LocalBusInfo? bus) =>
            bus != null && _busPreviews.TryGetValue(bus.Id, out PreviewImage? img) ? img.Texture : null;

        Texture? SkinPreviewTexture()
        {
            if (_selectedBus == null) return null;
            if (_selectedSkin != null && _skinPreviews.TryGetValue(_selectedBus.Id + "|" + _selectedSkin, out PreviewImage? skinImg) && skinImg.Texture != null)
                return skinImg.Texture;
            return BusPreviewTexture(_selectedBus);
        }

        public void Dispose() => ClearPreviews();
    }
}
