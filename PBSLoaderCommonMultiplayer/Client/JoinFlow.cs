using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using MelonLoader;
using PBSLoaderCommonInterface;
using PBSLoaderCommonMultiplayer.Protocol.Content;
using PBSLoaderCommonMultiplayer.Protocol.Joining;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Security;
using PBSLoaderCommonMultiplayer.Protocol.Servers;
using PBSLoaderCommonMultiplayer.Protocol.Validation;
using PBSLoaderCommonUtils;
using UnityEngine.SceneManagement;
using PBSLoaderCommonInterface.Localization;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Do ônibus instalado até a sessão: aponta o jogo para o conteúdo do servidor, abre a tela de linha do jogo com
    /// UiText.Get("mp.join.enter_server"), conecta e, ao sair (menu, queda ou Voltar), devolve tudo ao jogador.
    /// </summary>
    internal sealed class JoinFlow : IDisposable
    {
        internal const string LineScene = "LOAD4_cenaEscolhaLinha";
        const int MenuSceneIndex = 0;

        static readonly Stopwatch Clock = Stopwatch.StartNew();

        /// <summary>Relógio da sessão, em ms: o mesmo que marca a chegada dos snapshots.</summary>
        internal static long NowMs => Clock.ElapsedMilliseconds;

        readonly Func<string> _playerName;
        readonly Func<string?> _password;
        readonly Action<bool> _reopenVehicles;
        readonly string _modRoot;
        readonly Func<string> _contentRoot;
        ContentSession? _session;
        PrivateRoomTarget? _privateTarget;
        LocalMapInfo? _privateMap;
        PrivateRoomHost? _activeHost;
        ServerConnection? _connection;
        PlayerIdentity? _identity;
        SessionClient? _game;
        Action<bool>? _respond;
        bool _reopenOnMenu;
        bool _reopenPrivateOnMenu;
        bool _recoveryChecked;

        internal JoinFlow(Func<string> playerName, Func<string?> password, Action<bool> reopenVehicles, string modRoot, Func<string> contentRoot)
        {
            _playerName = playerName;
            _password = password;
            _reopenVehicles = reopenVehicles;
            _modRoot = modRoot;
            _contentRoot = contentRoot;
            Sdk.FaseMudou += OnPhaseChanged;
        }

        internal bool Joined => _connection is { Lost: false } c && c.Handshake.State == JoinState.Joined;

        internal bool IsPrivateRoom => _privateTarget != null;

        internal LocalMapInfo? PrivateMap => _privateMap;

        internal PrivateRoomHost? ActiveHost => _activeHost;

        internal string SessionDisplayName =>
            _activeHost?.Config.RoomName
            ?? _privateTarget?.DisplayName
            ?? _session?.Catalog?.ServerName
            ?? _session?.Server.Address.ToString()
            ?? "Multiplayer";

        internal string? MapDisplayName =>
            _privateMap?.Name
            ?? _session?.Catalog?.Map.Name;

        /// <summary>O servidor dedicado da sessão atual; null numa sala privada.</summary>
        internal ServerEntry? ServerEntry => _session?.Server;

        internal ServerConnection? Connection => _connection;

        /// <summary>A partida, do UiText.Get("mp.join.enter_server") aceito até a saída.</summary>
        internal SessionClient? Game => _game;

        /// <summary>Último motivo de recusa ou queda, em português.</summary>
        internal string? LastMessage { get; private set; }

        /// <summary>Leva o ônibus e a pintura instalados à tela de linha do jogo; devolve o motivo se não der.</summary>
        internal string? OpenLineScreen(ContentSession session, ContentRow vehicleRow, string? skinName = null)
        {
            if (session.Catalog == null || vehicleRow.Vehicle == null) return UiText.Get("mp.join.content_not_read");
            CatalogMap map = session.Catalog.Map;
            string mapRoot = session.ItemRoot(ContentKind.Map, map.Name);
            string busRoot = session.ItemRoot(ContentKind.Bus, vehicleRow.ItemName);
            GameSelection selection;
            try
            {
                selection = GameSelection.Create(map, vehicleRow.Vehicle, skinName, mapRoot, busRoot);
            }
            catch (ContentRejectedException e)
            {
                MelonLogger.Warning($"[Multiplayer] escolha recusada: {e.Message}");
                return UiText.Get("mp.join.bad_catalog_name");
            }
            if (!File.Exists(Path.Combine(mapRoot, map.MapFile)) || !File.Exists(Path.Combine(busRoot, vehicleRow.Vehicle.Id)))
                return UiText.Get("mp.join.content_gone");

            Leave(null);
            _session = session;
            _privateTarget = null;
            _privateMap = null;
            LastMessage = null;
            GameRedirect.Apply(selection);
            Selecao.FluxoDaLinha(PBSLoaderCommonMultiplayerMod.ModName, UiText.Get("mp.join.enter_server"), Enter, BackToVehicles, ServerScreen.Steps, 3);
            SceneManager.LoadScene(LineScene);
            return null;
        }

        /// <summary>
        /// Abre a tela de linha do jogo para uma sala privada P2P (host ou convidado) usando mapa e ônibus locais do
        /// próprio jogador, sem catálogo estático nem download HTTP.
        /// </summary>
        internal string? OpenPrivateLineScreen(PrivateRoomTarget target, LocalMapInfo map, LocalBusInfo bus, string? skinName = null)
        {
            if (!target.IsHost && target.GuestEndPoint == null)
                return UiText.Get("mp.join.room_address");
            GameSelection selection;
            try
            {
                selection = GameSelection.CreateLocal(map, bus, skinName);
            }
            catch (ContentRejectedException e)
            {
                MelonLogger.Warning($"[Multiplayer] escolha P2P recusada: {e.Message}");
                return UiText.Get("mp.join.bad_local_name");
            }
            if (!File.Exists(Path.Combine(map.MapsFolder, map.MapFile)) || !File.Exists(Path.Combine(bus.BusesFolder, bus.Id)))
                return UiText.Get("mp.join.local_missing");

            Leave(null);
            _session = null;
            _privateTarget = target;
            _privateMap = map;
            LastMessage = null;
            GameRedirect.Apply(selection);
            string button = target.IsHost ? UiText.Get("mp.join.create_and_enter") : UiText.Get("mp.join.enter_room");
            Selecao.FluxoDaLinha(PBSLoaderCommonMultiplayerMod.ModName, button, Enter, BackToVehicles, ServerScreen.Steps, 3);
            SceneManager.LoadScene(LineScene);
            return null;
        }

        /// <summary>Troca de ônibus/pintura local dentro de uma sala privada P2P sem fechar a sala nem desconectar.</summary>
        internal string? SwitchLocalVehicle(LocalMapInfo map, LocalBusInfo bus, string? skinName = null)
        {
            if (_game == null || !Joined || _privateTarget == null) return UiText.Get("mp.join.not_in_room");
            GameSelection selection;
            try
            {
                selection = GameSelection.CreateLocal(map, bus, skinName);
            }
            catch (ContentRejectedException e)
            {
                MelonLogger.Warning($"[Multiplayer] troca P2P recusada: {e.Message}");
                return UiText.Get("mp.join.bad_bus_name");
            }
            if (!File.Exists(Path.Combine(bus.BusesFolder, bus.Id)))
                return UiText.Get("mp.join.bus_missing");

            LastMessage = null;
            GameRedirect.SwitchVehicle(selection);
            _game.PrepareForVehicleSwitch(selection.Vehicle);
            Il2Cpp.ProtonConstantes.CarregaMapaAgora();
            Notify(UiText.Get("mp.join.switching"), UiText.Format("mp.join.loading_in_room", bus.DisplayName), PBSLoaderCommonUtils.Interface.Gravidade.Info);
            return null;
        }

        /// <summary>
        /// Troca de ônibus ou pintura sem sair do servidor: atualiza as preferências da sessão preservando a linha atual,
        /// limpa fantoches, pré-visualizações e recursos ociosos da cena anterior e recarrega o mapa mantendo o UDP vivo.
        /// </summary>
        internal string? SwitchVehicle(ContentSession session, ContentRow vehicleRow, string? skinName = null)
        {
            if (_game == null || !Joined) return UiText.Get("mp.join.not_connected");
            if (session.Catalog == null || vehicleRow.Vehicle == null) return UiText.Get("mp.join.content_not_read");
            CatalogMap map = session.Catalog.Map;
            string mapRoot = session.ItemRoot(ContentKind.Map, map.Name);
            string busRoot = session.ItemRoot(ContentKind.Bus, vehicleRow.ItemName);
            GameSelection selection;
            try
            {
                selection = GameSelection.Create(map, vehicleRow.Vehicle, skinName, mapRoot, busRoot);
            }
            catch (ContentRejectedException e)
            {
                MelonLogger.Warning($"[Multiplayer] troca de veículo recusada: {e.Message}");
                return UiText.Get("mp.join.bad_catalog_name");
            }
            if (!File.Exists(Path.Combine(mapRoot, map.MapFile)) || !File.Exists(Path.Combine(busRoot, vehicleRow.Vehicle.Id)))
                return UiText.Get("mp.join.content_gone2");

            _session = session;
            LastMessage = null;
            GameRedirect.SwitchVehicle(selection);
            _game.PrepareForVehicleSwitch(selection.Vehicle);
            session.ClearPreviews();
            Il2Cpp.ProtonConstantes.CarregaMapaAgora();
            Notify(UiText.Get("mp.join.switching"), UiText.Format("mp.join.loading_in_server", vehicleRow.Name), PBSLoaderCommonUtils.Interface.Gravidade.Info);
            return null;
        }

        /// <summary>O UiText.Get("mp.join.enter_server") da tela de linha; <paramref name="respond"/> recebe se o jogo segue para o mapa.</summary>
        internal void Enter(Action<bool> respond)
        {
            ContentSession? session = _session;
            PrivateRoomTarget? privateTarget = _privateTarget;
            GameSelection? selection = GameRedirect.Selection;
            if ((session == null && privateTarget == null) || selection == null)
            {
                Refuse(respond, UiText.Get("mp.join.session_ended"));
                return;
            }
            try
            {
                _game?.Dispose();
                _game = null;
                _connection?.Dispose();
                _connection = null;
                _activeHost?.Dispose();
                _activeHost = null;

                System.Net.IPEndPoint endPoint;
                byte[] digest;
                byte[]? expectedKey;
                string? password;
                string logTarget;
                PlayerIdentity? identity = null;

                if (privateTarget != null)
                {
                    digest = CatalogDigest.CreatePrivateRoomDigest();
                    if (privateTarget.IsHost)
                    {
                        _activeHost = PrivateRoomHost.Start(privateTarget.HostConfig!, privateTarget.HostPort, _modRoot, Clock.ElapsedMilliseconds, privateTarget.MapsFolder);
                        endPoint = _activeHost.LoopbackEndPoint;
                        expectedKey = _activeHost.PublicKey;
                        password = privateTarget.Password;
                        logTarget = $"sala privada (host :{privateTarget.HostPort})";
                    }
                    else
                    {
                        endPoint = privateTarget.GuestEndPoint!;
                        expectedKey = privateTarget.ExpectedPublicKey;
                        password = privateTarget.Password ?? _password();
                        logTarget = $"sala privada ({endPoint})";
                    }
                }
                else
                {
                    endPoint = session!.EndPoint;
                    digest = session.CatalogDigest.ToArray();
                    expectedKey = session.ServerPublicKey.ToArray();
                    password = _password();
                    logTarget = session.Server.Address.ToString();
                    identity = _identity ??= PlayerIdentityStore.LoadOrCreate();
                }

                var handshake = new JoinHandshake(_playerName(), digest, password, selection.Vehicle, Clock.ElapsedMilliseconds, expectedKey, identity);
                _connection = new ServerConnection(endPoint, handshake);
                _respond = respond;
                MelonLogger.Msg($"[Multiplayer] entrando em {logTarget}");
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                _activeHost?.Dispose();
                _activeHost = null;
                string msg = e is ArgumentException
                    ? UiText.Get("mp.join.bad_player_name")
                    : (string.IsNullOrWhiteSpace(e.Message) ? UiText.Get("mp.join.network_failed") : e.Message);
                Refuse(respond, msg);
            }
        }

        void Refuse(Action<bool> respond, string message)
        {
            LastMessage = message;
            Notify(UiText.Get("mp.join.refused"), message);
            ErrorModal.Show(UiText.Get("mp.join.refused"), message);
            respond(false);
        }

        internal void Tick()
        {
            RecoverOnce();
            GameRedirect.Reapply();
            long nowMs = Clock.ElapsedMilliseconds;
            _activeHost?.Tick(nowMs);
            ServerConnection? connection = _connection;
            if (connection == null) return;
            connection.Poll(nowMs);
            JoinHandshake handshake = connection.Handshake;
            if (_respond != null && handshake.Finished) Answer(connection, handshake);
            else if (connection.Lost) LoseConnection(connection);
            else _game?.Tick(nowMs);
        }

        // As MepPrefs só podem ser lidas e gravadas depois que o jogo as inicializa.
        void RecoverOnce()
        {
            if (_recoveryChecked || !Il2Cpp.MepPrefs.hasInitialized) return;
            _recoveryChecked = true;
            if (!GameRedirect.Active) GameRedirect.RecoverInterruptedSession();
        }

        void Answer(ServerConnection connection, JoinHandshake handshake)
        {
            Action<bool> respond = _respond!;
            _respond = null;
            string? gameError = handshake.State == JoinState.Joined ? StartGame(connection, handshake) : null;
            if (handshake.State == JoinState.Joined && gameError == null)
            {
                LastMessage = null;
                GameRedirect.EnsureSessionPrefs();
                string where = _privateTarget != null ? _privateTarget.DisplayName : (_session?.Server.Address.ToString() ?? UiText.Get("mp.join.server_word"));
                MelonLogger.Msg($"[Multiplayer] entrou em {where} como {handshake.Welcome!.PlayerId}, com {handshake.Welcome.Players.Count} outro(s)");
                string title = _activeHost != null ? UiText.Get("mp.join.room_open") : UiText.Get("mp.join.connected");
                string body = _activeHost != null
                    ? UiText.Format("mp.join.room_active", _activeHost.Config.RoomName, _activeHost.Port, PlayersPanel.Shortcut)
                    : UiText.Format("mp.join.joined", where, handshake.Welcome.Players.Count);
                Notify(title, body, PBSLoaderCommonUtils.Interface.Gravidade.Info);
                respond(true);
                return;
            }
            string message = gameError ?? Describe(handshake);
            MelonLogger.Msg($"[Multiplayer] entrada recusada ({handshake.State}{(handshake.Reason is RejectReason r ? ", " + r : "")})");
            connection.Dispose();
            _connection = null;
            Refuse(respond, message);
        }

        /// <summary>Abre a partida; devolve o motivo, em português, quando não dá.</summary>
        string? StartGame(ServerConnection connection, JoinHandshake handshake)
        {
            GameSelection? selection = GameRedirect.Selection;
            ContentSession? session = _session;
            if (selection == null || (session == null && _privateTarget == null)) return UiText.Get("mp.join.session_ended");
            try
            {
                session?.ClearPreviews();
                _game = new SessionClient(connection, handshake.Welcome!, selection.Vehicle, () => Clock.ElapsedMilliseconds, session, _contentRoot());
                return null;
            }
            catch (InvalidOperationException e)
            {
                MelonLogger.Warning($"[Multiplayer] sessão recusada: {e.Message}");
                return UiText.Get("mp.join.bad_welcome");
            }
        }

        void LoseConnection(ServerConnection connection)
        {
            string message = connection.LostNotice is { } notice ? Describe(notice) : UiText.Get("mp.join.connection_lost");
            MelonLogger.Msg($"[Multiplayer] saiu ({connection.LostNotice?.Reason.ToString() ?? "queda"})");
            Notify(UiText.Get("mp.join.disconnected"), message);
            ErrorModal.Show(UiText.Get("mp.join.disconnected"), message);
            Leave(message);
            SceneManager.LoadScene(MenuSceneIndex);
        }

        void BackToVehicles()
        {
            _reopenPrivateOnMenu = _privateTarget != null;
            Leave(null);
            _reopenOnMenu = true;
            SceneManager.LoadScene(MenuSceneIndex);
        }

        void OnPhaseChanged(Fase phase)
        {
            if (phase != Fase.Menu) return;
            if (GameRedirect.Active || _connection != null || _activeHost != null) Leave(null);
            if (!_reopenOnMenu) return;
            _reopenOnMenu = false;
            bool wasPrivate = _reopenPrivateOnMenu;
            _reopenPrivateOnMenu = false;
            _reopenVehicles(wasPrivate);
        }

        /// <summary>Desconecta da sessão (ou encerra a sala se for Host) e volta ao menu principal.</summary>
        internal void LeaveToMenu()
        {
            Leave(null);
            SceneManager.LoadScene(MenuSceneIndex);
        }

        /// <summary>Fecha a conexão e devolve escolhas e pastas ao jogador.</summary>
        internal void Leave(string? message)
        {
            if (_connection != null || _activeHost != null) MelonLogger.Msg("[Multiplayer] saindo da sessão");
            _game?.Dispose();
            _game = null;
            _connection?.Dispose();
            _connection = null;
            _activeHost?.Dispose();
            _activeHost = null;
            _privateTarget = null;
            _privateMap = null;
            _respond?.Invoke(false);
            _respond = null;
            if (GameRedirect.Active) GameRedirect.Restore();
            Selecao.EncerrarFluxoDaLinha(PBSLoaderCommonMultiplayerMod.ModName);
            if (message != null) LastMessage = message;
        }

        static void Notify(string title, string text, PBSLoaderCommonUtils.Interface.Gravidade severity = PBSLoaderCommonUtils.Interface.Gravidade.Aviso) =>
            PBSLoaderCommonUtils.Interface.Avisos.Notificar(PBSLoaderCommonMultiplayerMod.ModName, "entrada", severity, title, text);

        internal static string Describe(JoinHandshake handshake) => handshake.State switch
        {
            JoinState.ContentChanged => UiText.Get("mp.join.content_changed"),
            JoinState.IdentityMismatch => UiText.Get("mp.join.identity_mismatch"),
            JoinState.PasswordRequired => UiText.Get("mp.join.password_required"),
            JoinState.Rejected when handshake.Rejection is { } notice => Describe(notice),
            JoinState.TimedOut => UiText.Get("mp.join.timed_out"),
            _ => UiText.Get("mp.join.failed"),
        };

        internal static string Describe(Rejected notice)
        {
            string text = notice.Reason == RejectReason.Banned && notice.UntilUnixSeconds > 0
                ? UiText.Format("mp.join.banned_until", LocalDate(notice.UntilUnixSeconds))
                : Describe(notice.Reason);
            string detail = TextRules.NormalizeModerationReason(notice.Detail);
            return detail.Length == 0 ? text : UiText.Format("mp.join.with_reason", text, detail);
        }

        static string LocalDate(uint unixSeconds) =>
            DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime().ToString(UiText.Current == UiLanguage.English ? "yyyy-MM-dd HH:mm" : "dd/MM/yyyy HH:mm",
                CultureInfo.InvariantCulture);

        static string Describe(RejectReason reason) => reason switch
        {
            RejectReason.ProtocolMismatch => UiText.Get("mp.join.protocol"),
            RejectReason.ServerFull => UiText.Get("mp.join.full"),
            RejectReason.WrongPassword => UiText.Get("mp.join.wrong_password"),
            RejectReason.InvalidName => UiText.Get("mp.join.name_refused"),
            RejectReason.InvalidVehicle => UiText.Get("mp.join.bus_refused"),
            RejectReason.TooManyFromAddress => UiText.Get("mp.join.too_many"),
            RejectReason.Flooding => UiText.Get("mp.join.flooding"),
            RejectReason.AuthTimeout => UiText.Get("mp.join.auth_timeout"),
            RejectReason.Kicked => UiText.Get("mp.join.kicked"),
            RejectReason.Banned => UiText.Get("mp.join.banned"),
            RejectReason.InvalidIdentity => UiText.Get("mp.join.invalid_identity"),
            RejectReason.ServerShutdown => UiText.Get("mp.join.shutdown"),
            RejectReason.MalformedHello => UiText.Get("mp.join.malformed"),
            _ => UiText.Format("mp.join.refused_code", (byte)reason),
        };

        public void Dispose()
        {
            Sdk.FaseMudou -= OnPhaseChanged;
            Leave(null);
            _identity?.Dispose();
        }
    }
}
