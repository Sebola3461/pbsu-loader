using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using MelonLoader;
using PBSLoaderCommonInterface;
using PBSLoaderCommonMultiplayer.Protocol.Content;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Security;
using PBSLoaderCommonMultiplayer.Protocol.Servers;
using PBSLoaderCommonMultiplayer.Protocol.Validation;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonInterface.Localization;

namespace PBSLoaderCommonMultiplayer.Client
{
    internal sealed class ServerScreen : IDisposable
    {
        internal static string[] Steps => new[] { UiText.Get("mp.step_server"), UiText.Get("mods.origin_bus"), UiText.Get("select.paint"), UiText.Get("select.line") };
        const string FavoritesKey = "favoritos";
        const string NameKey = "nome";
        const string DefaultName = "Jogador";

        enum ServerFilter
        {
            All = 0,
            Public = 1,
            Favorite = 2,
            Lan = 3,
        }

        static readonly Stopwatch Clock = Stopwatch.StartNew();

        readonly Gaveta _saved;
        readonly ServerTrustStore _trust;
        readonly ServerQueryTransport _transport;
        readonly Action<ServerEntry> _openContent;
        readonly Action _openCreatePrivateRoom;
        readonly Func<string> _directoryUrl;
        readonly HttpClient _http;
        readonly Dictionary<string, bool> _localMapCheckCache = new(StringComparer.OrdinalIgnoreCase);
        CancellationTokenSource? _directoryCts;
        ServerFilter _filter = ServerFilter.All;
        bool _directoryLoading;
        string? _directoryError;
        string _newAddress = "";
        string _playerName;
        string? _transportError;

        internal ServerScreen(ServerTrustStore trust, Action<ServerEntry> openContent, Func<string>? directoryUrl = null, Action? openCreatePrivateRoom = null)
        {
            _trust = trust;
            _openContent = openContent;
            _openCreatePrivateRoom = openCreatePrivateRoom ?? (() => { });
            _directoryUrl = directoryUrl ?? (() => DirectoryProtocol.DefaultDirectoryUrl);
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("PBSLoaderCommonMultiplayer/0.5.0");
            _saved = Salvos.Global(PBSLoaderCommonMultiplayerMod.ModName);
            Servers = new ServerList(() => Clock.ElapsedMilliseconds, () => BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4)));
            Servers.LoadFavorites(_saved.Ler<string[]>(FavoritesKey, Array.Empty<string>()));
            _playerName = _saved.Ler<string>(NameKey, DefaultName) ?? DefaultName;
            _transport = new ServerQueryTransport((from, packet) => Servers.Receive(from, packet));
            Screen = Build();
        }

        internal ServerList Servers { get; }

        internal TelaCheia Screen { get; }

        internal ServerEntry? Selected
        {
            get => _selected;
            set
            {
                if (value == _selected) return;
                _selected = value;
                Password = "";
            }
        }

        ServerEntry? _selected;

        internal string NewAddress { get => _newAddress; set => _newAddress = value ?? ""; }

        /// <summary>Nome mostrado aos outros jogadores; só fica salvo se passar em <see cref="TextRules.NormalizePlayerName"/>.</summary>
        internal string PlayerName
        {
            get => _playerName;
            set
            {
                _playerName = value ?? "";
                if (TextRules.NormalizePlayerName(_playerName) != null) _saved.Gravar(NameKey, _playerName);
            }
        }

        /// <summary>Senha do servidor escolhido; some ao trocar de servidor. Só na memória: nunca vai para o disco.</summary>
        internal string Password { get; set; } = "";

        internal void Open()
        {
            _transportError = _transport.Start() ? null : UiText.Get("mp.srv.network_error");
            Refresh();
            Screen.Abrir();
        }

        /// <summary>Abre a tela com o servidor do convite do Discord selecionado; devolve o motivo se não der.</summary>
        internal string? OpenForAddress(ServerAddress address)
        {
            ServerEntry? entry = Servers.Entries.FirstOrDefault(e => e.Address == address);
            if (entry == null && !Servers.AddFavorite(address.ToString(), out entry, out string? error)) return error;
            Selected = entry;
            Open();
            return null;
        }

        internal void Refresh()
        {
            _localMapCheckCache.Clear();
            Servers.Refresh();
            if (_transportError == null) _transport.Broadcast(Servers.TakeBroadcast(), ServerAddress.DefaultPort);
            FetchDirectory();
        }

        void FetchDirectory()
        {
            _directoryCts?.Cancel();
            _directoryCts?.Dispose();
            _directoryCts = null;

            string url = (_directoryUrl() ?? "").Trim();
            if (url.Length == 0)
            {
                _directoryLoading = false;
                _directoryError = null;
                Servers.ApplyDirectory(Array.Empty<DirectoryServer>());
                return;
            }
            if (!DirectoryProtocol.IsValidDirectoryUrl(url))
            {
                _directoryLoading = false;
                _directoryError = UiText.Get("mp.srv.bad_directory_url");
                return;
            }

            var cts = new CancellationTokenSource();
            _directoryCts = cts;
            _directoryLoading = true;
            _directoryError = null;
            CancellationToken token = cts.Token;

            Task.Run(async () =>
            {
                try
                {
                    IReadOnlyList<DirectoryServer> list = await DirectoryClient.FetchAsync(_http, url, token).ConfigureAwait(false);
                    Telas.NaThreadPrincipal(() =>
                    {
                        if (token.IsCancellationRequested) return;
                        _directoryLoading = false;
                        _directoryError = null;
                        Servers.ApplyDirectory(list);
                    });
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    MelonLogger.Warning($"[Multiplayer] Diretório ({url}): {e.GetType().Name}: {e.Message}");
                    Telas.NaThreadPrincipal(() =>
                    {
                        if (token.IsCancellationRequested) return;
                        _directoryLoading = false;
                        _directoryError = UiText.Get("mp.srv.directory_down");
                    });
                }
            });
        }

        /// <summary>Chamado a cada quadro: entrega respostas, vence prazos, resolve nomes e envia as consultas em dia.</summary>
        internal void Tick()
        {
            if (!Screen.Aberta || _transportError != null) return;
            _transport.Poll();
            Servers.Tick();
            foreach (ServerEntry entry in Servers.TakeResolves()) Resolve(entry);
            foreach ((IPEndPoint target, byte[] packet) in Servers.TakeDueQueries()) _transport.Send(target, packet);
        }

        /// <summary>Adiciona o endereço digitado; devolve o erro para mostrar junto ao campo, ou null.</summary>
        internal string? AddTypedAddress()
        {
            if (!Servers.AddFavorite(_newAddress, out ServerEntry? entry, out string? error)) return error;
            _newAddress = "";
            Selected = entry;
            SaveFavorites();
            return null;
        }

        internal void SaveSelectedAsFavorite()
        {
            if (Selected == null || Selected.Origin == ServerOrigin.Favorite) return;
            if (!Servers.AddFavorite(Selected.Address.ToString(), out ServerEntry? entry, out string? error))
            {
                if (error != null) NotifyAddressRejected(error);
                return;
            }
            Selected = entry;
            SaveFavorites();
        }

        internal void RemoveSelected()
        {
            if (Selected == null) return;
            Servers.Remove(Selected);
            Selected = null;
            SaveFavorites();
        }

        internal void OpenProfileModal(Action? onConfirmed = null)
        {
            Telas.PedirTexto(
                UiText.Get("mp.srv.name_title"),
                UiText.Format("mp.srv.name_body", Protocol.ProtocolLimits.MaxNameChars),
                UiText.Get("mp.srv.name_example"),
                _playerName,
                UiText.Get("mp.srv.save_name"),
                ValidatePlayerName,
                text =>
                {
                    PlayerName = (text ?? "").Trim();
                    onConfirmed?.Invoke();
                },
                icone: Icones.Contato);
        }

        static string? ValidatePlayerName(string? text) =>
            TextRules.NormalizePlayerName(text ?? "") == null
                ? UiText.Format("mp.srv.name_rule", Protocol.ProtocolLimits.MaxNameChars)
                : null;

        internal bool IsNameValid() => TextRules.NormalizePlayerName(_playerName) != null;

        internal bool IsDefaultName() => string.Equals(_playerName.Trim(), DefaultName, StringComparison.OrdinalIgnoreCase);

        string PlayerNameDisplay() => IsNameValid() ? _playerName.Trim() : UiText.Get("mp.srv.invalid_name_short");

        void TryOpenCreatePrivateRoom()
        {
            if (!IsNameValid())
            {
                OpenProfileModal(_openCreatePrivateRoom);
                return;
            }
            _openCreatePrivateRoom();
        }

        void ConfirmRemoveSelected()
        {
            ServerEntry? entry = Selected;
            if (entry == null || entry.Origin != ServerOrigin.Favorite) return;
            string name = entry.Info?.ServerName ?? entry.DirectoryInfo?.Name ?? entry.Address.ToString();
            Telas.Confirmar(
                UiText.Get("mp.srv.remove_favorite"),
                UiText.Format("mp.srv.remove_favorite_body", name, entry.Address),
                UiText.Get("common.remove"),
                RemoveSelected);
        }

        internal void OpenAddServerModal()
        {
            Telas.PedirTexto(
                UiText.Get("mp.srv.add_title"),
                UiText.Get("mp.srv.add_body"),
                UiText.Get("mp.srv.add_example"),
                "",
                UiText.Get("mp.srv.add"),
                ValidateNewAddress,
                text =>
                {
                    if (!Servers.AddFavorite(text, out ServerEntry? entry, out string? error))
                    {
                        if (error != null) NotifyAddressRejected(error);
                        return;
                    }
                    Selected = entry;
                    SaveFavorites();
                },
                icone: Icones.Globo);
        }

        string? ValidateNewAddress(string? text)
        {
            if (!ServerAddress.TryParse(text, out ServerAddress? address, out string? error)) return error;
            if (Servers.Entries.Any(e => e.Origin == ServerOrigin.Favorite && e.Address == address))
                return UiText.Get("mp.srv.already_favorite");
            if (Servers.Entries.Count(e => e.Origin == ServerOrigin.Favorite) >= ServerList.MaxFavorites)
                return UiText.Format("mp.srv.favorites_full", ServerList.MaxFavorites);
            return null;
        }

        void SaveFavorites() => _saved.Gravar(FavoritesKey, Servers.FavoriteTexts.ToArray());

        void Resolve(ServerEntry entry)
        {
            string host = entry.Address.Host;
            Task.Run(async () =>
            {
                IPAddress? address = null;
                try
                {
                    IPAddress[] all = await Dns.GetHostAddressesAsync(host).ConfigureAwait(false);
                    address = all.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? all.FirstOrDefault();
                }
                catch (SocketException e)
                {
                    MelonLogger.Msg($"[Multiplayer] {host}: {e.SocketErrorCode}");
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    MelonLogger.Warning($"[Multiplayer] {host}: {e.GetType().Name}: {e.Message}");
                }
                Telas.NaThreadPrincipal(() => Servers.Resolved(entry, address));
            });
        }

        IReadOnlyList<ServerEntry> FilteredEntries() => _filter switch
        {
            ServerFilter.Public => Servers.Entries.Where(e => e.Origin == ServerOrigin.Public).ToList(),
            ServerFilter.Favorite => Servers.Entries.Where(e => e.Origin == ServerOrigin.Favorite).ToList(),
            ServerFilter.Lan => Servers.Entries.Where(e => e.Origin == ServerOrigin.Lan).ToList(),
            _ => Servers.Entries,
        };

        int CountOrigin(ServerOrigin origin) => Servers.Entries.Count(e => e.Origin == origin);

        string EmptyListMessage() => _filter switch
        {
            ServerFilter.Public => _directoryError != null
                ? UiText.Get("mp.srv.empty_public_down")
                : UiText.Get("mp.srv.empty_public"),
            ServerFilter.Favorite => UiText.Get("mp.srv.empty_favorites"),
            ServerFilter.Lan => UiText.Get("mp.srv.empty_lan"),
            _ => UiText.Get("mp.srv.empty_all"),
        };

        TelaCheia Build()
        {
            TelaCheia screen = Telas.Criar(PBSLoaderCommonMultiplayerMod.ModName, "servidores", UiText.Get("mp.srv.title"));
            screen.Trilha = "Multiplayer";
            screen.Etapas = Steps;
            screen.Etapa = 0;
            screen.Lista(FilteredEntries, e => e.Info?.ServerName ?? e.DirectoryInfo?.Name ?? e.Address.ToString(), e => Selected = e, e => e == Selected,
                    Summary, UiText.Get("mp.srv.empty_list"), busca: true)
                .Filtros(() => (int)_filter, i => _filter = (ServerFilter)Math.Clamp(i, 0, 3),
                    () => UiText.Format("mp.srv.tab_all", Servers.Entries.Count),
                    () => UiText.Format("mp.srv.tab_public", CountOrigin(ServerOrigin.Public)),
                    () => UiText.Format("mp.srv.tab_favorites", CountOrigin(ServerOrigin.Favorite)),
                    () => $"LAN ({CountOrigin(ServerOrigin.Lan)})")
                .TextoVazio(EmptyListMessage)
                .Situacao(() => null, () => _transportError)
                .AcaoDaLista(UiText.Get("mp.srv.create_room"), TryOpenCreatePrivateRoom, Icones.Pessoas, destaque: true)
                .AcaoDaLista(UiText.Get("mp.srv.add_ip"), OpenAddServerModal, Icones.Adicionar)
                .AcaoDaLista(UiText.Get("mp.refresh"), Refresh, Icones.Atualizar)
                .Previa(() => null, () => _directoryLoading
                    ? UiText.Get("mp.srv.loading_public")
                    : UiText.Get("mp.srv.pick_hint"))
                .Resumo(BuildServerHero, "Multiplayer")
                .Voltar(() => screen.Fechar())
                .Avancar(() => Selected != null && IsPrivateRoom(Selected) ? UiText.Get("mp.srv.choose_my_bus") : UiText.Get("mp.choose_bus"),
                    () => Blocker() == null, OpenSelectedContent)
                .Status(() => Blocker() ?? UiText.Format("mp.srv.status_line", Selected!.Info!.ServerName, Selected.Info.Players, Selected.Info.MaxPlayers));
            BuildDetails(screen.Detalhes);
            return screen;
        }

        ResumoCentral? BuildServerHero()
        {
            ServerEntry? entry = Selected;
            if (entry == null)
            {
                int online = Servers.Entries.Count(e => e.State == ServerState.Online);
                (string, string)[] hubMetrics =
                {
                    (UiText.Get("mp.driver"), PlayerNameDisplay()),
                    (UiText.Get("mp.srv.online"), $"{online}/{Servers.Entries.Count}"),
                    (UiText.Get("mp.srv.dedicated"), UiText.Get("mp.srv.auto_mods")),
                    (UiText.Get("mp.private_room"), UiText.Get("mp.srv.free_buses")),
                };
                string hubHighlight;
                bool hubAlert = false;
                if (!IsNameValid())
                {
                    hubAlert = true;
                    hubHighlight = UiText.Get("mp.srv.hub_invalid_name");
                }
                else if (_directoryError != null)
                {
                    hubAlert = true;
                    hubHighlight = _directoryError + UiText.Get("mp.srv.hub_still_works");
                }
                else if (_directoryLoading)
                {
                    hubHighlight = UiText.Get("mp.srv.hub_querying");
                }
                else if (IsDefaultName())
                {
                    hubHighlight = UiText.Get("mp.srv.hub_tip_name");
                }
                else
                {
                    hubHighlight = UiText.Get("mp.srv.hub_hint");
                }
                return new ResumoCentral(
                    "Multiplayer",
                    UiText.Get("mp.srv.hub_title"),
                    UiText.Get("mp.srv.hub_body"),
                    hubMetrics,
                    hubHighlight,
                    hubAlert);
            }

            string origin = IsPrivateRoom(entry) ? UiText.Get("mp.private_room_p2p") : OriginText(entry.Origin);
            string title = entry.Info?.ServerName ?? entry.DirectoryInfo?.Name ?? entry.Address.ToString();
            string? mapName = entry.Info?.MapName ?? entry.DirectoryInfo?.Map;
            string subtitle = !string.IsNullOrEmpty(mapName)
                ? UiText.Format("mp.srv.map_address", mapName, entry.Address)
                : entry.Address.ToString();

            string playersText = entry.Info != null
                ? $"{entry.Info.Players}/{entry.Info.MaxPlayers}"
                : entry.DirectoryInfo != null
                    ? $"{entry.DirectoryInfo.Players}/{entry.DirectoryInfo.MaxPlayers}"
                    : "—";
            string accessText = entry.Info != null
                ? (entry.Info.PasswordRequired ? UiText.Get("mp.with_password") : UiText.Get("mp.srv.open"))
                : entry.DirectoryInfo != null
                    ? (entry.DirectoryInfo.PasswordRequired ? UiText.Get("mp.with_password") : UiText.Get("mp.srv.open"))
                    : "—";

            (string, string)[] metrics =
            {
                (UiText.Get("mp.srv.state"), StateText(entry)),
                (UiText.Get("mp.players"), playersText),
                ("Ping", entry.PingMs is int ms ? $"{ms} ms" : "—"),
                (UiText.Get("mp.access"), accessText),
            };

            string? highlight;
            bool alert = false;
            if (HasKeyMismatch(entry))
            {
                alert = true;
                highlight = UiText.Format("mp.srv.identity_changed_hl", IdentityText(entry));
            }
            else if (entry.State == ServerState.Online && entry.Info != null)
            {
                if (IsPrivateRoom(entry))
                {
                    bool hasMap = HasLocalMap(entry.Info.MapName);
                    bool missingPassword = entry.Info.PasswordRequired && string.IsNullOrEmpty(Password);
                    alert = !hasMap || missingPassword;
                    highlight = !hasMap
                        ? UiText.Format("mp.srv.map_missing", entry.Info.MapName)
                        : missingPassword
                            ? UiText.Get("mp.srv.room_needs_password")
                            : UiText.Get("mp.srv.room_ready");
                }
                else if (entry.Info.PasswordRequired && string.IsNullOrEmpty(Password))
                {
                    alert = true;
                    highlight = UiText.Get("mp.srv.server_needs_password");
                }
                else
                {
                    string content = entry.Info.CatalogSha256 != null ? UiText.Get("mp.srv.auto_download") : UiText.Get("mp.srv.unavailable");
                    highlight = UiText.Format("mp.srv.identity_content", IdentityText(entry), content);
                }
            }
            else if (entry.State is ServerState.NoResponse or ServerState.Incompatible or ServerState.NotFound)
            {
                alert = true;
                highlight = Blocker();
            }
            else
            {
                highlight = UiText.Get("mp.srv.querying_info");
            }

            return new ResumoCentral(origin, title, subtitle, metrics, highlight, alert);
        }

        void BuildDetails(Painel details)
        {
            details
                .Alerta(
                    () => _directoryLoading ? UiText.Get("mp.srv.refreshing_public") : _directoryError,
                    () => _directoryError != null ? NivelAlerta.Aviso : NivelAlerta.Info,
                    () => _directoryError != null ? UiText.Get("mp.srv.public_down_title") : null)
                .Alerta(
                    () => !IsNameValid()
                        ? UiText.Get("mp.srv.set_valid_name")
                        : IsDefaultName()
                            ? UiText.Get("mp.srv.default_name_warning")
                            : null,
                    () => !IsNameValid() ? NivelAlerta.Perigo : NivelAlerta.Aviso,
                    () => !IsNameValid() ? UiText.Get("mp.srv.invalid_name") : UiText.Get("mp.srv.your_nickname"))
                .Secao(UiText.Get("mp.your_profile"))
                .Valor(UiText.Get("mp.driver"), PlayerNameDisplay)
                .BotaoAcao(UiText.Get("mp.srv.change_name"), () => OpenProfileModal(), icone: Icones.Contato)
                .Se(() => Selected?.Info?.PasswordRequired == true)
                .Secao(UiText.Get("mp.srv.protected_access"))
                .Alerta(() => string.IsNullOrEmpty(Password) ? UiText.Get("mp.srv.password_prompt") : null, NivelAlerta.Aviso)
                .Campo(UiText.Get("mp.password"), () => Password, v => Password = v ?? "", UiText.Get("mp.srv.password_not_saved"))
                .FimSe()
                .Se(() => HasKeyMismatch(Selected))
                .Secao(UiText.Get("mp.srv.security"))
                .Alerta(() => UiText.Get("mp.srv.key_changed_alert"), NivelAlerta.Perigo, UiText.Get("mp.srv.identity_changed"))
                .BotaoAcao(UiText.Get("mp.srv.review_key"), ConfirmNewIdentity, perigo: true, icone: Icones.Alerta)
                .FimSe()
                .Se(() => Selected != null)
                .Secao(UiText.Get("mp.srv.actions"))
                .Valor(UiText.Get("mp.srv.identity"), () => IdentityShortText(Selected!))
                .FimSe()
                .Se(() => Selected != null && Selected.Origin != ServerOrigin.Favorite)
                .BotaoAcao(UiText.Get("mp.srv.save_favorite"), SaveSelectedAsFavorite, icone: Icones.Estrela)
                .FimSe()
                .Se(() => Selected?.Origin == ServerOrigin.Favorite)
                .BotaoAcao(UiText.Get("mp.srv.remove_favorite"), ConfirmRemoveSelected, perigo: true, icone: Icones.Excluir)
                .FimSe();
        }

        string IdentityShortText(ServerEntry entry)
        {
            if (entry.Info == null) return "—";
            TrustCheck check = _trust.Check(entry.Address.ToString(), entry.Info.ServerPublicKey);
            return check.Outcome switch
            {
                TrustOutcome.Trusted => UiText.Get("mp.srv.trust_confirmed"),
                TrustOutcome.Mismatch => UiText.Get("mp.srv.trust_changed"),
                _ => UiText.Get("mp.srv.trust_first"),
            };
        }

        static void NotifyAddressRejected(string text) =>
            PBSLoaderCommonUtils.Interface.Avisos.Notificar(PBSLoaderCommonMultiplayerMod.ModName, "endereco", PBSLoaderCommonUtils.Interface.Gravidade.Aviso,
                UiText.Get("mp.srv.address_not_added"), text);

        void OpenSelectedContent()
        {
            if (Selected?.Info == null || HasKeyMismatch(Selected)) return;
            _trust.Trust(Selected.Address.ToString(), Selected.Info.ServerPublicKey);
            _openContent(Selected);
        }

        bool HasKeyMismatch(ServerEntry? entry) =>
            entry is { State: ServerState.Online, Info: not null }
            && _trust.Check(entry.Address.ToString(), entry.Info.ServerPublicKey).Outcome == TrustOutcome.Mismatch;

        string IdentityText(ServerEntry entry)
        {
            if (entry.Info == null) return "—";
            TrustCheck check = _trust.Check(entry.Address.ToString(), entry.Info.ServerPublicKey);
            string shown = ServerIdentity.ShortFingerprintOf(check.PresentedFingerprint);
            return check.Outcome switch
            {
                TrustOutcome.Trusted => UiText.Format("mp.srv.identity_confirmed", shown),
                TrustOutcome.Mismatch => UiText.Format("mp.srv.identity_changed_detail", shown, ServerIdentity.ShortFingerprintOf(check.SavedFingerprint!)),
                _ => UiText.Format("mp.srv.identity_first", shown),
            };
        }

        void ConfirmNewIdentity()
        {
            ServerEntry? entry = Selected;
            if (entry?.Info == null) return;
            TrustCheck check = _trust.Check(entry.Address.ToString(), entry.Info.ServerPublicKey);
            if (check.Outcome != TrustOutcome.Mismatch) return;
            Telas.Confirmar(
                UiText.Get("mp.srv.key_changed_title"),
                UiText.Format("mp.srv.key_changed_l1", entry.Address) +
                UiText.Format("mp.srv.key_changed_l2", ServerIdentity.ShortFingerprintOf(check.SavedFingerprint!)) +
                UiText.Format("mp.srv.key_changed_l3", ServerIdentity.ShortFingerprintOf(check.PresentedFingerprint)) +
                UiText.Get("mp.srv.key_changed_l4"),
                UiText.Get("mp.srv.accept_key"),
                () => _trust.Trust(entry.Address.ToString(), entry.Info.ServerPublicKey));
        }

        /// <summary>Por que não dá para avançar, ou null.</summary>
        internal string? Blocker()
        {
            if (_transportError != null) return _transportError;
            if (!IsNameValid()) return UiText.Get("mp.srv.block_name");
            if (Selected == null) return UiText.Get("mp.srv.block_pick");
            return Selected.State switch
            {
                ServerState.Online when Selected.Info!.CatalogSha256 == null => UiText.Get("mp.srv.block_no_catalog"),
                ServerState.Online when IsPrivateRoom(Selected) && !HasLocalMap(Selected.Info!.MapName) =>
                    UiText.Format("mp.srv.map_missing", Selected.Info.MapName),
                ServerState.Online when HasKeyMismatch(Selected) => UiText.Get("mp.srv.block_key"),
                ServerState.Online when Selected.Info!.PasswordRequired && string.IsNullOrEmpty(Password) =>
                    UiText.Get("mp.srv.block_password"),
                ServerState.Online => null,
                ServerState.Incompatible => UiText.Get("mp.srv.block_version"),
                ServerState.NoResponse => UiText.Get("mp.srv.block_no_response"),
                ServerState.NotFound => UiText.Get("mp.srv.block_not_found"),
                _ => UiText.Get("mp.srv.block_querying"),
            };
        }

        static bool IsPrivateRoom(ServerEntry? entry) =>
            entry?.Info?.CatalogSha256 is byte[] d && CatalogDigest.IsPrivateRoom(d);

        bool HasLocalMap(string? mapName)
        {
            if (string.IsNullOrWhiteSpace(mapName)) return false;
            if (_localMapCheckCache.TryGetValue(mapName, out bool found)) return found;
            found = LocalModCatalog.FindMap(Caminhos.ModsDeMapas, mapName) != null;
            _localMapCheckCache[mapName] = found;
            return found;
        }

        static string OriginText(ServerOrigin origin) => origin switch
        {
            ServerOrigin.Favorite => UiText.Get("mp.srv.origin_favorite"),
            ServerOrigin.Public => UiText.Get("mp.srv.origin_public"),
            _ => UiText.Get("mp.srv.origin_lan"),
        };

        static string Summary(ServerEntry e)
        {
            string tag = e.Origin switch
            {
                ServerOrigin.Lan => UiText.Get("mp.srv.tag_lan"),
                ServerOrigin.Public => UiText.Get("mp.srv.tag_public"),
                _ => "",
            };
            if (e.State == ServerState.Online && e.Info != null)
                return $"{e.Info.MapName} · {e.Info.Players}/{e.Info.MaxPlayers} · {e.PingMs} ms{tag}";
            if (e.DirectoryInfo != null)
                return $"{e.DirectoryInfo.Map} · {e.DirectoryInfo.Players}/{e.DirectoryInfo.MaxPlayers} · {StateText(e)}{tag}";
            return StateText(e) + tag;
        }

        static string StateText(ServerEntry e) => e.State switch
        {
            ServerState.Resolving => UiText.Get("mp.srv.state_resolving"),
            ServerState.Querying => UiText.Get("mp.srv.state_querying"),
            ServerState.Online => UiText.Get("mp.srv.state_online"),
            ServerState.NoResponse => UiText.Get("mp.srv.state_no_response"),
            ServerState.Incompatible => UiText.Get("mp.srv.state_incompatible"),
            _ => UiText.Get("mp.srv.state_not_found"),
        };

        public void Dispose()
        {
            _directoryCts?.Cancel();
            _directoryCts?.Dispose();
            _directoryCts = null;
            _http.Dispose();
            _transport.Dispose();
        }
    }
}
