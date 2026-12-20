using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MelonLoader;
using MelonLoader.Utils;
using PBSLoaderCommonInterface;
using PBSLoaderCommonMultiplayer.Protocol.Content;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Servers;
using PBSLoaderCommonMultiplayer.Protocol.Visual;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Discord;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonInterface.Localization;

namespace PBSLoaderCommonMultiplayer.Client
{
    internal sealed class MultiplayerFlow : IDisposable
    {
        ContentSession? _session;
        SessionClient? _attachedGame;
        readonly MelonPreferences_Entry<bool> _animateLoading;
        readonly MelonPreferences_Entry<bool> _chatVisible;
        readonly MelonPreferences_Entry<bool> _feedVisible;
        readonly MelonPreferences_Entry<int> _cacheQuotaMb;
        readonly MelonPreferences_Entry<int> _maxLod0;
        readonly MelonPreferences_Entry<int> _maxLod1;
        readonly MelonPreferences_Entry<int> _remoteAudioVolume;
        readonly MelonPreferences_Entry<bool> _acceptRides;
        readonly MelonPreferences_Entry<string> _directoryUrl;
        readonly MelonPreferences_Entry<string> _contentFolder;
        readonly string _legacyContentRoot;
        string? _contentRoot;
        string? _resolvedFor;
        bool _legacyDeleted;

        internal MultiplayerFlow()
        {
            string modRoot = Path.Combine(MelonEnvironment.UserDataDirectory, PBSLoaderCommonMultiplayerMod.ModName);
            _legacyContentRoot = Path.Combine(modRoot, "conteudo");
            Trust = new ServerTrustStore(modRoot);
            MelonPreferences_Category preferences = MelonPreferences.CreateCategory(PBSLoaderCommonMultiplayerMod.ModName, "Multiplayer");
            _contentFolder = preferences.CreateEntry("PastaConteudo", "", UiText.Get("mp.pref.content_folder"),
                UiText.Get("mp.pref.content_folder_hint1")
                + UiText.Get("mp.pref.content_folder_hint2"));
            _animateLoading = preferences.CreateEntry("AnimarCarregamento", true, UiText.Get("mp.pref.animate_loading"),
                UiText.Get("mp.pref.animate_loading_hint"));
            _chatVisible = preferences.CreateEntry("ChatVisivel", true, UiText.Get("mp.pref.chat"),
                UiText.Get("mp.pref.chat_hint"));
            _feedVisible = preferences.CreateEntry("FeedEventosVisivel", true, UiText.Get("mp.pref.feed"),
                UiText.Get("mp.pref.feed_hint"));
            _cacheQuotaMb = preferences.CreateEntry("CacheVisualMB", 5120, UiText.Get("mp.pref.cache"),
                UiText.Get("mp.pref.cache_hint"));
            _maxLod0 = preferences.CreateEntry("MaximoLod0", LodSettings.Default.MaxLod0, UiText.Get("mp.pref.lod0"),
                UiText.Format("mp.pref.lod0_hint", LodSettings.Default.MaxLod0));
            _maxLod1 = preferences.CreateEntry("MaximoLod1", LodSettings.Default.MaxLod1, UiText.Get("mp.pref.lod1"),
                UiText.Format("mp.pref.lod1_hint", LodSettings.Default.MaxLod1));
            MigrateLodDefaults(preferences);
            _remoteAudioVolume = preferences.CreateEntry("VolumeOutrosJogadores", 75, UiText.Get("mp.pref.remote_volume"),
                UiText.Get("mp.pref.remote_volume_hint"));
            _acceptRides = preferences.CreateEntry("AceitarCaronas", true, UiText.Get("mp.pref.rides"),
                UiText.Get("mp.pref.rides_hint"));
            _directoryUrl = preferences.CreateEntry("UrlDiretorio", DirectoryProtocol.DefaultDirectoryUrl, UiText.Get("mp.pref.directory"),
                UiText.Get("mp.pref.directory_hint"));
            Servers = new ServerScreen(Trust, OpenContent, () => _directoryUrl.Value, () => PrivateRooms!.OpenCreateRoom());
            Content = new ContentScreens(() => _session, () => Servers.Screen.Abrir(), EnterLine);
            PrivateRooms = new PrivateRoomScreens(() => Servers.PlayerName, () => Servers.Password, () => Servers.Screen.Abrir(), EnterPrivateLine, SwitchPrivateVehicle, () => Servers.OpenProfileModal());
            Join = new JoinFlow(() => Servers.PlayerName, () => Servers.Password, ReopenVehicleSelection, modRoot, () => ContentRoot);
            Players = new PlayersPanel(() => Join.Game, () => Join.SessionDisplayName, () => Join.MapDisplayName, () => Servers.PlayerName, _animateLoading, _remoteAudioVolume, _chatVisible, _feedVisible, _acceptRides, OpenInSessionVehicleSwitch, () => Join.LeaveToMenu(), () => Join.ActiveHost);
            Dock = new MultiplayerDock(() => Join.Joined, () => Players.IsOpen, OpenInSessionVehicleSwitch, () => Players.Toggle(), PlayersDockTooltip);
            Chat = new ChatHud(() => Join.Joined, () => _chatVisible.Value, text => Join.Game?.SendChat(text));
            Feed = new EventFeedHud(() => Join.Joined, () => _feedVisible.Value);
            Community = new CommunityPrompt();
            DiscordRoom = new DiscordRoomPublisher(Join);
            PresencaDiscord.EntradaPedida += OnDiscordJoinRequested;
            Menu.AcaoPrincipal(PBSLoaderCommonMultiplayerMod.ModName, "Multiplayer", UiText.Get("mp.menu.hint"), Servers.Open, 10);
            PainelMods.Nome(PBSLoaderCommonMultiplayerMod.ModName, "Multiplayer", Icones.Globo);
            PainelMods.Acao(PBSLoaderCommonMultiplayerMod.ModName, UiText.Get("mp.menu.switch"), OpenInSessionVehicleSwitch,
                UiText.Get("mp.menu.switch_hint"));
            PainelMods.Acao(PBSLoaderCommonMultiplayerMod.ModName, UiText.Get("mp.session"), () => Players.Toggle(),
                UiText.Format("mp.menu.session_hint", PlayersPanel.Shortcut));
        }

        internal DiscordRoomPublisher DiscordRoom { get; }

        ServerAddress? _pendingDiscordJoin;

        void OnDiscordJoinRequested(string secret)
        {
            if (!DiscordJoinSecret.TryParse(secret, out ServerAddress? address))
            {
                MelonLogger.Warning("[Multiplayer] convite do Discord ignorado: segredo desconhecido");
                return;
            }
            _pendingDiscordJoin = address;
        }

        // O convite espera o menu principal: no carregamento do jogo ou dirigindo, a tela de servidores não abre.
        void OpenPendingDiscordJoin()
        {
            if (_pendingDiscordJoin is not { } address) return;
            if (Join.Joined || Sdk.Fase != Fase.Menu)
            {
                PBSLoaderCommonUtils.Interface.Avisos.Notificar(PBSLoaderCommonMultiplayerMod.ModName, "discord", PBSLoaderCommonUtils.Interface.Gravidade.Info,
                    UiText.Get("mp.discord.invite"), UiText.Get("mp.discord.go_menu"), 8f);
                return;
            }
            _pendingDiscordJoin = null;
            string? problem = Servers.OpenForAddress(address);
            if (problem != null)
                PBSLoaderCommonUtils.Interface.Avisos.Notificar(PBSLoaderCommonMultiplayerMod.ModName, "discord", PBSLoaderCommonUtils.Interface.Gravidade.Aviso, UiText.Get("mp.discord.invite"), problem, 8f);
        }

        string PlayersDockTooltip()
        {
            int count = Players.TotalOnline();
            string role = Join.ActiveHost != null ? "Host · " : "";
            return UiText.Format("mp.session_status", role, count, PlayersPanel.Shortcut);
        }

        /// <summary>
        /// Raiz do conteúdo baixado, resolvida de novo quando o jogador muda a preferência. Durante uma partida ela não muda:
        /// o jogo está apontado para as pastas da raiz atual.
        /// </summary>
        internal string ContentRoot
        {
            get
            {
                string configured = _contentFolder.Value ?? "";
                bool inGame = Join.Joined || GameRedirect.Active;
                if (_contentRoot == null || (_resolvedFor != configured && !inGame)) ResolveContentRoot(configured);
                return _contentRoot!;
            }
        }

        void ResolveContentRoot(string configured)
        {
            ContentRootChoice choice = ContentRootResolver.Choose(configured, MelonEnvironment.GameRootDirectory, _legacyContentRoot,
                ContentRootResolver.CanUse);
            _resolvedFor = configured;
            _contentRoot = choice.Root;
            if (choice.IsFallback) MelonLogger.Warning($"[Multiplayer] {choice.Problem}; usando {choice.Root}");
            else MelonLogger.Msg($"[Multiplayer] conteúdo baixado em {choice.Root}");
            DeleteLegacyOnce(choice);
        }

        // A pasta antiga em UserData só guardava conteúdo baixado, que volta a ser baixado na raiz nova.
        void DeleteLegacyOnce(ContentRootChoice choice)
        {
            if (_legacyDeleted || Join.Joined || GameRedirect.Active || !ContentRootResolver.ShouldDeleteLegacy(_legacyContentRoot, choice)) return;
            _legacyDeleted = true;
            string legacy = _legacyContentRoot;
            Task.Run(() =>
            {
                try
                {
                    Directory.Delete(legacy, recursive: true);
                    MelonLogger.Msg($"[Multiplayer] pasta de conteúdo antiga apagada: {legacy}");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    MelonLogger.Warning($"[Multiplayer] não deu para apagar a pasta de conteúdo antiga {legacy}: {e.Message}");
                }
            });
        }

        internal ServerTrustStore Trust { get; }

        /// <summary>Falso só no autoteste, para o conteúdo vir pela rede mesmo que o jogador já o tenha.</summary>
        internal bool CopyFromPlayerMods { get; set; } = true;

        internal ServerScreen Servers { get; }

        internal ContentScreens Content { get; }

        internal PrivateRoomScreens PrivateRooms { get; }

        internal JoinFlow Join { get; }

        internal PlayersPanel Players { get; }

        internal MultiplayerDock Dock { get; }

        internal ChatHud Chat { get; }

        internal EventFeedHud Feed { get; }

        internal CommunityPrompt Community { get; }

        internal ContentSession? Session => _session;

        internal void Tick()
        {
            Community.Tick();
            Servers.Tick();
            Join.Tick();
            DiscordRoom.Tick();
            OpenPendingDiscordJoin();
            SyncSessionEvents();
            Dock.Tick();
            Chat.Tick();
            Feed.Tick();
            if (Content.InSessionMode && !Join.Joined)
            {
                Content.InSessionMode = false;
                if (Content.Skins.Aberta) Content.Skins.Fechar();
                if (Content.Vehicles.Aberta) Content.Vehicles.Fechar();
            }
            if (PrivateRooms.InSessionMode && !Join.Joined)
            {
                PrivateRooms.CloseAll();
            }
            if (Join.Game == null) return;
            Join.Game.Rides.AcceptRides = _acceptRides.Value;
            PuppetDirector puppets = Join.Game.Puppets;
            puppets.Animate = _animateLoading.Value;
            puppets.AudioVolume = Math.Clamp(_remoteAudioVolume.Value, 0, 100) / 100f;
            puppets.CacheQuotaBytes = (long)Math.Clamp(_cacheQuotaMb.Value, 256, 65536) << 20;
            int maxLod0 = Math.Clamp(_maxLod0.Value, 0, 32);
            int maxLod1 = Math.Clamp(_maxLod1.Value, 0, 64);
            if (puppets.LodSettings.MaxLod0 != maxLod0 || puppets.LodSettings.MaxLod1 != maxLod1)
                puppets.LodSettings = puppets.LodSettings with { MaxLod0 = maxLod0, MaxLod1 = maxLod1 };
        }

        // Roda uma vez só. Quem escolheu 6 de propósito também é migrado: o arquivo não distingue escolha de padrão antigo.
        void MigrateLodDefaults(MelonPreferences_Category preferences)
        {
            const int LegacyMaxLod0 = 6;
            MelonPreferences_Entry<int> version = preferences.CreateEntry("VersaoPadroesLod", 0, is_hidden: true);
            if (version.Value >= 1) return;
            if (_maxLod0.Value == LegacyMaxLod0) _maxLod0.Value = LodSettings.Default.MaxLod0;
            version.Value = 1;
        }

        void SyncSessionEvents()
        {
            SessionClient? current = Join.Game;
            if (ReferenceEquals(current, _attachedGame)) return;

            if (_attachedGame != null)
            {
                _attachedGame.ChatReceived -= OnChatReceived;
                _attachedGame.FeedEvent -= OnFeedEvent;
            }
            _attachedGame = current;
            if (current == null)
            {
                Chat.Clear();
                Feed.Clear();
                return;
            }
            current.ChatReceived += OnChatReceived;
            current.FeedEvent += OnFeedEvent;
            string welcome = Join.ActiveHost != null
                ? UiText.Format("mp.flow.room_open", Join.SessionDisplayName)
                : UiText.Format("mp.flow.connected_to", Join.SessionDisplayName);
            Feed.Push(welcome, FeedEventKind.System);
        }

        void OnChatReceived(ChatMessage message)
        {
            SessionClient? game = Join.Game;
            if (game == null) return;
            Chat.AddMessage(message, game.Roster.OwnId ?? 0);
        }

        void OnFeedEvent(string text, FeedEventKind kind) => Feed.Push(text, kind);

        void ReopenVehicleSelection(bool wasPrivate)
        {
            if (wasPrivate) PrivateRooms.Buses.Abrir();
            else Content.Skins.Abrir();
        }

        void OpenInSessionVehicleSwitch()
        {
            if (!Join.Joined)
            {
                PBSLoaderCommonUtils.Interface.Avisos.Notificar(
                    PBSLoaderCommonMultiplayerMod.ModName, "troca",
                    PBSLoaderCommonUtils.Interface.Gravidade.Info,
                    UiText.Get("mp.flow.not_in_session"),
                    UiText.Get("mp.flow.switch_only_in_session"));
                return;
            }
            if (Join.IsPrivateRoom && Join.PrivateMap != null)
            {
                PrivateRooms.OpenInSessionSwitch(Join.PrivateMap);
                return;
            }
            if (_session == null) return;
            Content.InSessionMode = true;
            Content.Vehicles.Abrir();
        }

        string? EnterPrivateLine(PrivateRoomTarget target, LocalMapInfo map, LocalBusInfo bus, string? skin)
        {
            string? error = Join.OpenPrivateLineScreen(target, map, bus, skin);
            if (error == null) Servers.Screen.Fechar();
            return error;
        }

        string? SwitchPrivateVehicle(LocalMapInfo map, LocalBusInfo bus, string? skin)
        {
            string? error = Join.SwitchLocalVehicle(map, bus, skin);
            if (error == null) Players.Close();
            return error;
        }

        string? EnterLine(ContentRow vehicle, string? skin)
        {
            if (_session == null) return UiText.Get("mp.join.content_not_read");
            if (Content.InSessionMode && Join.Joined)
            {
                string? switchError = Join.SwitchVehicle(_session, vehicle, skin);
                if (switchError == null)
                {
                    Content.InSessionMode = false;
                    Content.Skins.Fechar();
                    Content.Vehicles.Fechar();
                    Players.Close();
                }
                return switchError;
            }
            string? error = Join.OpenLineScreen(_session, vehicle, skin);
            if (error == null)
            {
                Content.Skins.Fechar();
                Content.Vehicles.Fechar();
                Servers.Screen.Fechar();
            }
            return error;
        }

        internal void OpenContent(ServerEntry server)
        {
            Content.InSessionMode = false;
            if (server.Info != null)
            {
                TrustCheck check = Trust.Check(server.Address.ToString(), server.Info.ServerPublicKey);
                if (check.Outcome == TrustOutcome.Mismatch) return;
                if (check.Outcome == TrustOutcome.FirstUse) Trust.Trust(server.Address.ToString(), server.Info.ServerPublicKey);

                // Sala privada P2P: sem catálogo HTTP — usa mapa local + qualquer ônibus instalado do jogador.
                if (server.Info.CatalogSha256 is byte[] digest && CatalogDigest.IsPrivateRoom(digest))
                {
                    LocalMapInfo? localMap = LocalModCatalog.FindMap(Caminhos.ModsDeMapas, server.Info.MapName);
                    if (localMap == null)
                    {
                        PBSLoaderCommonUtils.Interface.Avisos.Notificar(
                            PBSLoaderCommonMultiplayerMod.ModName, "p2p-mapa",
                            PBSLoaderCommonUtils.Interface.Gravidade.Aviso,
                            UiText.Get("mp.flow.map_missing"),
                            UiText.Format("mp.flow.map_missing_body", server.Info.MapName));
                        return;
                    }
                    PrivateRooms.OpenJoin(server, localMap);
                    return;
                }
            }
            string contentRoot = ContentRoot;
            if (_session == null || !_session.Matches(server) || _session.CatalogError != null || _session.ContentRoot != contentRoot)
            {
                _session?.Dispose();
                _session = null;
                Directory.CreateDirectory(contentRoot);
                _session = new ContentSession(server, contentRoot, CopyFromPlayerMods ? PlayerModFolders() : Array.Empty<string>());
                _session.LoadCatalog();
            }
            Content.Vehicles.Abrir();
        }

        // O índice local copia em vez de baixar o que o jogador já tem; as pastas do jogo só são lidas.
        static string[] PlayerModFolders() =>
            new[] { Caminhos.ModsDeOnibus, Caminhos.ModsDeMapas }.Where(p => !string.IsNullOrEmpty(p) && Directory.Exists(p)).ToArray();

        public void Dispose()
        {
            if (_attachedGame != null)
            {
                _attachedGame.ChatReceived -= OnChatReceived;
                _attachedGame.FeedEvent -= OnFeedEvent;
                _attachedGame = null;
            }
            PresencaDiscord.EntradaPedida -= OnDiscordJoinRequested;
            PresencaDiscord.LimparSala();
            Chat.Dispose();
            Feed.Dispose();
            Dock.Dispose();
            Join.Dispose();
            PrivateRooms.Dispose();
            _session?.Dispose();
            Servers.Dispose();
        }
    }
}
