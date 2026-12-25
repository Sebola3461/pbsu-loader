using System;
using System.Collections.Generic;
using MelonLoader;
using PBSLoaderCommonInterface.Localization;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Sync;
using PBSLoaderCommonMultiplayer.Protocol.Validation;
using PBSLoaderCommonMultiplayer.Protocol.Wire;
using PBSLoaderCommonUtils.Interface;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Quem é moderador neste servidor e os pedidos de expulsar e banir. O cargo aqui só decide o que o painel mostra: o servidor
    /// confere de novo cada pedido (ADR-MP12).
    /// </summary>
    internal sealed class ModerationLink
    {
        readonly ServerConnection _connection;
        readonly RemoteRoster _roster;
        readonly HashSet<ushort> _moderators = new();
        uint _sequence;

        internal ModerationLink(ServerConnection connection, RemoteRoster roster)
        {
            (_connection, _roster) = (connection, roster);
            roster.PlayerRemoved += p => _moderators.Remove(p.Id);
        }

        internal ModerationAnswer? LastAnswer { get; private set; }

        internal bool IsOwnModerator => _roster.OwnId is { } own && IsModerator(own);

        internal bool IsModerator(ushort playerId) => _moderators.Contains(playerId);

        internal bool CanModerate(ushort playerId) => IsOwnModerator && !IsModerator(playerId) && _roster.TryGet(playerId, out _);

        internal void Request(ModerationAction action, ushort targetId, uint minutes, string reason) =>
            _connection.Send(new ModerationRequest(action, targetId, minutes, TextRules.NormalizeModerationReason(reason), ++_sequence)
                .Encode(_connection.Handshake.Sign), reliable: true);

        internal bool Receive(MessageType? type, ReadOnlySpan<byte> packet)
        {
            if (type is not (MessageType.PlayerRole or MessageType.ModerationAnswer)) return false;
            try
            {
                if (type == MessageType.PlayerRole) Apply(PlayerRole.Decode(packet));
                else Show(LastAnswer = ModerationAnswer.Decode(packet));
            }
            catch (MalformedPacketException)
            {
            }
            return true;
        }

        void Apply(PlayerRole role)
        {
            bool changed = role.IsModerator ? _moderators.Add(role.PlayerId) : _moderators.Remove(role.PlayerId);
            if (!changed || role.PlayerId != _roster.OwnId) return;
            MelonLogger.Msg($"[Multiplayer] moderador: {(role.IsModerator ? "sim" : "não")}");
            Notify(Gravidade.Info, UiText.Get(role.IsModerator ? "mp.moderation.granted" : "mp.moderation.revoked"),
                role.IsModerator ? UiText.Format("mp.moderation.granted_body", PlayersPanel.Shortcut) : UiText.Get("mp.moderation.revoked_body"));
        }

        static void Show(ModerationAnswer answer)
        {
            bool ban = answer.Action == ModerationAction.Ban;
            if (answer.Outcome == ModerationOutcome.Done)
            {
                Notify(Gravidade.Info, UiText.Get("mp.moderation.title"), UiText.Format(ban ? "mp.moderation.banned" : "mp.moderation.kicked", answer.TargetName));
                return;
            }
            Notify(Gravidade.Aviso, UiText.Get("mp.moderation.title"), UiText.Get(answer.Outcome switch
            {
                ModerationOutcome.NotModerator => "mp.moderation.not_moderator",
                ModerationOutcome.PlayerNotFound => "mp.moderation.player_left",
                ModerationOutcome.TargetIsProtected => "mp.moderation.protected",
                _ => "mp.moderation.not_saved",
            }));
        }

        static void Notify(Gravidade severity, string title, string text) =>
            Avisos.Notificar(PBSLoaderCommonMultiplayerMod.ModName, "moderacao", severity, title, text);
    }
}
