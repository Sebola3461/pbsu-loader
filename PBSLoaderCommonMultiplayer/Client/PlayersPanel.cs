using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MelonLoader;
using PBSLoaderCommonInterface;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Sync;
using PBSLoaderCommonMultiplayer.Protocol.Validation;
using UnityEngine;
using PBSLoaderCommonInterface.Localization;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>Central da sessão multiplayer durante a partida: jogadores, controles do host, opções rápidas e saída.</summary>
    internal sealed class PlayersPanel
    {
        internal const string Shortcut = "Ctrl+Alt+J";

        readonly Func<SessionClient?> _game;
        readonly Func<string> _sessionName;
        readonly Func<string?> _mapName;
        readonly Func<string> _localPlayerName;
        readonly Func<PrivateRoomHost?> _activeHost;
        readonly Action _leaveToMenu;
        readonly Painel _panel;

        static readonly uint[] BanMinutes = { 60, 24 * 60, 7 * 24 * 60, 0 };

        ushort? _moderated;
        string _reason = "";
        int _duration;
        int _tab;
        bool _showDiagnostics;

        internal PlayersPanel(
            Func<SessionClient?> game,
            Func<string> sessionName,
            Func<string?> mapName,
            Func<string> localPlayerName,
            MelonPreferences_Entry<bool> animate,
            MelonPreferences_Entry<int> remoteVolume,
            MelonPreferences_Entry<bool> chatVisible,
            MelonPreferences_Entry<bool> feedVisible,
            MelonPreferences_Entry<bool> acceptRides,
            Action openVehicleSwitch,
            Action leaveToMenu,
            Func<PrivateRoomHost?>? activeHost = null)
        {
            _game = game;
            _sessionName = sessionName;
            _mapName = mapName;
            _localPlayerName = localPlayerName;
            _leaveToMenu = leaveToMenu;
            _activeHost = activeHost ?? (() => null);

            _panel = Paineis.Criar(PBSLoaderCommonMultiplayerMod.ModName, "jogadores", UiText.Get("mp.session"), Shortcut);
            _panel.Largura = 460f;
            _panel
                .Abas(() => _tab, i => _tab = Math.Clamp(i, 0, 1),
                    () => UiText.Format("mp.players.tab_players", TotalOnline()),
                    () => UiText.Get("mods.options"))
                .Se(() => _tab == 0 && _game() == null)
                .Alerta(() => UiText.Get("mp.players.not_in_session"), NivelAlerta.Info, UiText.Get("mp.players.out_of_session"))
                .FimSe()
                .Se(() => _tab == 0 && _game() != null)
                .Valor(UiText.Get("mp.players.session"), () => _activeHost() != null ? UiText.Format("mp.players.session_host", _sessionName()) : _sessionName())
                .Valor(UiText.Get("mods.origin_map"), () => _mapName() ?? "—")
                .FimSe()
                .Se(() => _tab == 0 && _activeHost() != null)
                .Secao(UiText.Get("mp.players.your_room"))
                .Valor(UiText.Get("mp.players.address"), HostAddressText)
                .BotaoAcao(UiText.Get("mp.players.copy_address"), CopyHostAddress, icone: Icones.Link)
                .Alerta(() => UiText.Get("mp.players.host_note"), NivelAlerta.Info)
                .FimSe()
                .Se(() => _tab == 0 && _game() != null)
                .Secao(UiText.Get("mp.players.on_road"))
                .Texto(Summary)
                .Lista(Rows, r => r.Name, OnRowClicked, detalhe: r => r.Detail, altura: 0f, vazio: UiText.Get("mp.players.none"))
                .FimSe()
                .Se(() => _tab == 0 && Moderated() != null)
                .Secao(UiText.Get("mp.moderation.title"))
                .Valor(UiText.Get("mp.moderation.player"), () => Moderated()?.Name ?? "—")
                .Campo(UiText.Get("mp.moderation.reason"), () => _reason, v => _reason = TextRules.NormalizeModerationReason(v), UiText.Get("mp.moderation.reason_hint"))
                .BotaoAcao(UiText.Get("mp.players.kick"), () => Punish(ModerationAction.Kick), icone: Icones.Desligar)
                .Texto(() => UiText.Get("mp.moderation.duration"))
                .Abas(() => _duration, i => _duration = Math.Clamp(i, 0, BanMinutes.Length - 1), Enumerable.Range(0, BanMinutes.Length).Select(i => (Func<string>)(() => DurationName(i))).ToArray())
                .BotaoAcao(UiText.Get("mp.moderation.ban"), () => Punish(ModerationAction.Ban), perigo: true, icone: Icones.Fechar)
                .BotaoAcao(UiText.Get("mp.moderation.close"), () => _moderated = null)
                .FimSe()
                .Se(() => _tab == 0 && _game() != null)
                .Secao(UiText.Get("mods.actions"))
                .BotaoAcao(UiText.Get("mp.menu.switch"), () =>
                {
                    _panel.Fechar();
                    openVehicleSwitch();
                }, icone: Icones.Onibus)
                .BotaoAcao(UiText.Get("mp.players.leave"), ConfirmLeave, perigo: true, icone: Icones.Desligar)
                .FimSe()
                .Se(() => _tab == 1)
                .Secao(UiText.Get("mp.players.rides"))
                .Preferencia(acceptRides)
                .Secao(UiText.Get("mp.players.audio_visual"))
                .Preferencia(remoteVolume, 0f, 100f, 5f)
                .Preferencia(chatVisible)
                .Preferencia(feedVisible)
                .Preferencia(animate)
                .SecaoRecolhivel(UiText.Get("mp.players.diagnostics"), () => _showDiagnostics, v => _showDiagnostics = v)
                .FimSe()
                .Se(() => _tab == 1 && _showDiagnostics)
                .Valor(UiText.Get("mp.players.spawn_protection"), () => _game() == null ? "—" : _game()!.IsLocalProtected ? UiText.Get("mp.players.protection_on") : UiText.Get("mp.players.protection_off"))
                .Valor(UiText.Get("mp.players.p2p_visual"), () => _game() is { IsPrivateRoom: true } g ? (g.LocalVisualStatus ?? "—") : UiText.Get("mp.players.dedicated"))
                .FimSe();
        }

        internal bool IsOpen => _panel.Aberto;

        internal void Toggle() => _panel.Alternar();

        internal void Close() => _panel.Fechar();

        internal int TotalOnline()
        {
            SessionClient? game = _game();
            return game == null ? 0 : game.Roster.Players.Count + 1;
        }

        sealed record Row(ushort PlayerId, bool IsLocal, string Name, string Detail, float Distance);

        string HostAddressText()
        {
            PrivateRoomHost? host = _activeHost();
            if (host == null) return "—";
            IReadOnlyList<ShareableAddress> addrs = PrivateRoomHost.DetectShareAddresses(host.Port);
            return addrs.Count > 0 ? $"{addrs[0].AddressText} ({addrs[0].Label})" : UiText.Format("mp.players.udp_port", host.Port);
        }

        void CopyHostAddress()
        {
            PrivateRoomHost? host = _activeHost();
            if (host == null) return;
            IReadOnlyList<ShareableAddress> addrs = PrivateRoomHost.DetectShareAddresses(host.Port);
            string addr = addrs.Count > 0 ? addrs[0].AddressText : $"127.0.0.1:{host.Port}";
            GUIUtility.systemCopyBuffer = addr;
            PBSLoaderCommonUtils.Interface.Avisos.Notificar(
                PBSLoaderCommonMultiplayerMod.ModName, "p2p-ip",
                PBSLoaderCommonUtils.Interface.Gravidade.Info,
                UiText.Get("mp.room.address_copied"),
                UiText.Format("mp.players.address_copied_body", addr));
        }

        void OnRowClicked(Row row)
        {
            if (row.IsLocal) return;
            SessionClient? game = _game();
            if (game != null && game.Roster.OwnId is ushort own && game.Rides.Rides.RideOf(row.PlayerId)?.DriverId == own)
            {
                Telas.Confirmar(
                    UiText.Get("mp.players.eject_title"),
                    UiText.Format("mp.players.eject_body", row.Name),
                    UiText.Get("mp.players.eject"),
                    () => game.Rides.Eject(row.PlayerId));
                return;
            }
            if (game?.Moderation.CanModerate(row.PlayerId) == true)
            {
                OpenModeration(row.PlayerId);
                return;
            }
            PrivateRoomHost? host = _activeHost();
            if (host == null) return;
            Telas.Confirmar(
                UiText.Get("mp.players.kick_title"),
                UiText.Format("mp.players.kick_body", row.Name),
                UiText.Get("mp.players.kick"),
                () => host.Kick(row.PlayerId));
        }

        internal void OpenModeration(ushort playerId, string reason = "", int duration = 0) => (_moderated, _reason, _duration) = (playerId, reason, duration);

        /// <summary>O jogador aberto na seção de moderação; null quando ele sai ou quando um dos dois muda de cargo.</summary>
        RemotePlayer? Moderated() =>
            _moderated is { } id && _game() is { } game && game.Moderation.CanModerate(id) && game.Roster.TryGet(id, out RemotePlayer player) ? player : null;

        static string DurationName(int index) => UiText.Get(index switch
        {
            0 => "mp.moderation.one_hour",
            1 => "mp.moderation.one_day",
            2 => "mp.moderation.seven_days",
            _ => "mp.moderation.forever",
        });

        internal void Punish(ModerationAction action)
        {
            if (Moderated() is not { } target || _game() is not { } game) return;
            bool ban = action == ModerationAction.Ban;
            (uint minutes, string reason) = (ban ? BanMinutes[_duration] : 0, _reason);
            Telas.Confirmar(
                UiText.Get(ban ? "mp.moderation.ban_title" : "mp.players.kick_title"),
                ban ? UiText.Format("mp.moderation.ban_body", target.Name, DurationName(_duration)) : UiText.Format("mp.moderation.kick_body", target.Name),
                UiText.Get(ban ? "mp.moderation.ban" : "mp.players.kick"),
                () =>
                {
                    if (_game() != game || !game.Moderation.CanModerate(target.Id)) return;
                    game.Moderation.Request(action, target.Id, minutes, reason);
                    _moderated = null;
                });
        }

        void ConfirmLeave()
        {
            bool isHost = _activeHost() != null;
            string title = isHost ? UiText.Get("mp.players.end_room_title") : UiText.Get("mp.players.leave_title");
            string body = isHost
                ? UiText.Get("mp.players.end_room_body")
                : UiText.Get("mp.players.leave_body");
            string confirm = isHost ? UiText.Get("mp.players.end_room") : UiText.Get("mp.players.leave_short");
            Telas.Confirmar(title, body, confirm, () =>
            {
                _panel.Fechar();
                _leaveToMenu();
            });
        }

        string Summary()
        {
            SessionClient? game = _game();
            if (game == null) return "";
            int others = game.Roster.Players.Count;
            if (game.IsPrivateRoom)
            {
                if (others == 0) return UiText.Get("mp.players.alone_room");
                string hint = _activeHost() != null ? UiText.Get("mp.players.click_to_kick") : "";
                return others == 1 ? UiText.Format("mp.players.one_friend", hint) : UiText.Format("mp.players.n_friends", others, hint);
            }
            string count = others == 1 ? UiText.Get("mp.players.one_player") : UiText.Format("mp.players.n_players", others);
            if (others == 0) return UiText.Get("mp.players.alone_server");
            return game.Moderation.IsOwnModerator ? count + UiText.Get("mp.moderation.click_name") : count;
        }

        IReadOnlyList<Row> Rows()
        {
            SessionClient? game = _game();
            if (game == null) return Array.Empty<Row>();
            bool p2p = game.IsPrivateRoom;
            bool isHost = _activeHost() != null;
            var rows = new List<Row>(game.Roster.Players.Count + 1);

            string rawLocal = (_localPlayerName() ?? "").Trim();
            string localBase = rawLocal.Length > 0 ? rawLocal : UiText.Get("mp.players.you");
            string localName = isHost ? UiText.Format("mp.players.you_host", localBase) : UiText.Format("mp.players.you_suffix", localBase);
            string localState = RideStatus(game, game.Roster.OwnId ?? 0) ?? (game.IsLocalWalking ? UiText.Get("mp.players.walking") : UiText.Get("mp.players.driving"));
            rows.Add(new Row(game.Roster.OwnId ?? 0, IsLocal: true, localName, $"{VehicleName(game.LocalVehicle.VehicleId)} · {localState}{ModeratorMark(game, game.Roster.OwnId ?? 0)}", -1f));

            var remotes = new List<Row>(game.Roster.Players.Count);
            foreach (RemotePlayer player in game.Roster.Players)
            {
                game.Puppets.TryGet(player.Id, out RemotePuppet? puppet);
                float? distance = puppet?.DistanceToCamera;
                string where = distance == null ? UiText.Get("mp.players.locating") : FormatDistance(distance.Value);
                string status = RideStatus(game, player.Id) ?? (game.IsPlayerWalking(player.Id) ? UiText.Get("mp.players.walking") : Status(puppet, p2p));
                if (game.Workshops.NeedsMechanic(player.Id)) status = $"{status} · {UiText.Get("mp.players.needs_mechanic")}";
                remotes.Add(new Row(player.Id, IsLocal: false, player.Name, $"{VehicleName(player.Vehicle.VehicleId)} · {where} · {status}{ModeratorMark(game, player.Id)}", distance ?? float.MaxValue));
            }
            remotes.Sort((a, b) =>
            {
                int cmp = a.Distance.CompareTo(b.Distance);
                return cmp != 0 ? cmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            rows.AddRange(remotes);
            return rows;
        }

        static string ModeratorMark(SessionClient game, ushort playerId) => game.Moderation.IsModerator(playerId) ? $" · {UiText.Get("mp.moderation.mark")}" : "";

        static string? RideStatus(SessionClient game, ushort playerId)
        {
            RideState? ride = game.Rides.Rides.RideOf(playerId);
            if (ride == null) return null;
            if (ride.DriverId == game.Roster.OwnId) return UiText.Get("mp.players.on_your_bus");
            string driver = game.Roster.TryGet(ride.DriverId, out RemotePlayer d) ? d.Name : UiText.Get("mp.another_player");
            return UiText.Format("mp.players.riding_with", driver);
        }

        static string FormatDistance(float metres) =>
            metres < 1000f
                ? $"{Math.Round(metres).ToString("0", CultureInfo.InvariantCulture)} m"
                : (metres / 1000f).ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',') + " km";

        static string VehicleName(string vehicleId) =>
            vehicleId.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) ? vehicleId.Substring(0, vehicleId.Length - 4) : vehicleId;

        static string Status(RemotePuppet? puppet, bool p2p)
        {
            if (puppet == null) return UiText.Get("mp.players.waiting");
            if (puppet.ActiveDisplay == Protocol.Visual.DisplayLod.Lod0) return UiText.Get("mp.players.visible");
            if (puppet.ActiveDisplay == Protocol.Visual.DisplayLod.Lod1) return UiText.Get("mp.players.visible_far");
            if (puppet.ActiveDisplay == Protocol.Visual.DisplayLod.Lod2) return UiText.Get("mp.players.visible_very_far");
            if (puppet.DesiredDisplay == Protocol.Visual.DisplayLod.Hidden && puppet.DistanceToCamera != null) return UiText.Get("mp.players.out_of_range");
            return puppet.Visual.State switch
            {
                VisualState.Fetching when puppet.Visual.Progress is float done => UiText.Format("mp.players.loading_pct", done * 100),
                VisualState.Fetching => UiText.Get("mp.players.checking_cache"),
                VisualState.Building => UiText.Get("mp.players.building"),
                VisualState.Ready => UiText.Get("mp.players.building"),
                VisualState.Unavailable => UiText.Get("mp.players.no_model"),
                VisualState.Failed => UiText.Get("mp.players.failed"),
                _ => p2p ? UiText.Get("mp.players.waiting_bus") : UiText.Get("mp.players.queued"),
            };
        }
    }
}
