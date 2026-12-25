using System;
using System.Collections.Generic;
using System.Linq;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Security;
using PBSLoaderCommonMultiplayer.Protocol.Validation;
using PBSLoaderCommonMultiplayer.Server.Moderation;

namespace PBSLoaderCommonMultiplayer.Server.Session
{
    /// <summary>Alguém que está ou esteve há pouco no servidor, pela chave que provou ter.</summary>
    internal sealed record KnownPlayer(ushort PlayerId, string Name, string Key, string? Device);

    /// <summary>Identidade, cargo, expulsão e banimento (ADR-MP12). O console é o dono; moderador só age pelo jogo.</summary>
    internal sealed partial class GameSession
    {
        const int RecentlyLeftLimit = 30;
        const uint LongestBanMinutes = 10 * 365 * 24 * 60;

        readonly ModerationBook _moderation;
        readonly List<KnownPlayer> _recentlyLeft = new();

        internal ModerationBook Moderation => _moderation;

        /// <summary>O que um moderador fez pelo jogo, para o console mostrar.</summary>
        internal Action<string> ModerationNotice { get; set; } = _ => { };

        internal IReadOnlyList<KnownPlayer> KnownPlayers => Joined().Select(s => s.Known!).ToList();

        /// <summary>Do mais novo para o mais antigo: quem estraga e sai correndo ainda pode ser banido.</summary>
        internal IReadOnlyList<KnownPlayer> RecentlyLeft => _recentlyLeft;

        /// <summary>Falso se o jogador foi recusado.</summary>
        bool AdmitIdentity(PlayerSlot slot, Join join)
        {
            if (join.Player is not { } proof || !PlayerIdentity.Verify(proof, slot.Nonce, _identity.PublicKey))
            {
                Kick(slot.PeerId, RejectReason.InvalidIdentity);
                return false;
            }
            string? device = proof.DeviceCode.All(b => b == 0) ? null : Convert.ToHexString(proof.DeviceCode).ToLowerInvariant();
            slot.Known = new KnownPlayer(0, slot.Name, ServerIdentity.FingerprintOf(proof.PublicKey), device);
            slot.PublicKey = proof.PublicKey;
            if (_moderation.BanOf(slot.Known.Key, device) is not { } ban) return true;
            Kick(slot.PeerId, Notice(ban));
            return false;
        }

        static Rejected Notice(ModerationEntry ban) =>
            new(RejectReason.Banned, ban.Until is { } until ? checked((uint)new DateTimeOffset(until, TimeSpan.Zero).ToUnixTimeSeconds()) : 0, ban.Reason);

        void SendRolesTo(PlayerSlot slot)
        {
            foreach (PlayerSlot other in Joined())
                if (other != slot && _moderation.IsModerator(other.Known!.Key))
                    _transport.Send(slot.PeerId, new PlayerRole(other.PlayerId, true).Encode(), Delivery.ReliableOrdered);
            if (_moderation.IsModerator(slot.Known!.Key)) BroadcastToAll(new PlayerRole(slot.PlayerId, true).Encode());
        }

        void RememberWhoLeft(PlayerSlot slot)
        {
            _recentlyLeft.RemoveAll(p => p.Key == slot.Known!.Key);
            _recentlyLeft.Insert(0, slot.Known!);
            if (_recentlyLeft.Count > RecentlyLeftLimit) _recentlyLeft.RemoveAt(RecentlyLeftLimit);
        }

        /// <summary>Dá ou tira o cargo; só o console chama. Falso quando não deu para gravar.</summary>
        internal bool SetModerator(string key, string name, bool isModerator)
        {
            if (!_moderation.Record(FromConsole(isModerator ? ModerationOperation.Op : ModerationOperation.Deop, key, name))) return false;
            foreach (PlayerSlot slot in Joined().Where(s => s.Known!.Key == key).ToList())
                BroadcastToAll(new PlayerRole(slot.PlayerId, isModerator).Encode());
            return true;
        }

        internal bool Unban(ModerationEntry ban) => _moderation.Record(FromConsole(ModerationOperation.Unban, ban.Target, ban.TargetName));

        /// <summary>Expulsa ou bane a mando do console, que também alcança moderadores; o banido perde o cargo.</summary>
        internal bool PunishFromConsole(ModerationAction action, KnownPlayer target, uint minutes, string reason)
        {
            if (action == ModerationAction.Ban && _moderation.IsModerator(target.Key) && !SetModerator(target.Key, target.Name, false)) return false;
            return Punish(action, ModerationEntry.Console, ModerationEntry.Console, target, minutes, reason);
        }

        bool IsSignedBy(PlayerSlot slot, ReadOnlySpan<byte> packet)
        {
            // Quem não tem cargo já é recusado sem gastar uma conferência de assinatura.
            if (!_moderation.IsModerator(slot.Known!.Key)) return false;
            ModerationRequest.Split(packet, out ReadOnlySpan<byte> body, out ReadOnlySpan<byte> signature);
            return PlayerIdentity.VerifyRequest(slot.PublicKey, body, signature, slot.Nonce, _identity.PublicKey);
        }

        void HandleModerationRequest(PlayerSlot slot, ModerationRequest request, bool isSigned)
        {
            if (_moderation.IsModerator(slot.Known!.Key))
            {
                if (!isSigned || request.Sequence <= slot.LastModerationSequence)
                {
                    Log("moderation_forged", slot, reason: $"{request.Action} {request.TargetId}");
                    return;
                }
                slot.LastModerationSequence = request.Sequence;
            }
            PlayerSlot? target = Joined().FirstOrDefault(s => s.PlayerId == request.TargetId);
            ModerationOutcome outcome = Judge(slot, target);
            string name = target?.Name ?? "";
            if (outcome == ModerationOutcome.Done && !Punish(request.Action, slot.Known!.Key, slot.Name, target!.Known!, request.Minutes, request.Reason))
                outcome = ModerationOutcome.NotSaved;
            if (outcome == ModerationOutcome.Done)
                ModerationNotice($"[Moderação] {slot.Name} {(request.Action == ModerationAction.Ban ? "baniu" : "expulsou")} {name}.");
            else Log("moderation_refused", slot, reason: $"{request.Action} {name}: {outcome}");
            _transport.Send(slot.PeerId, new ModerationAnswer(request.Action, outcome, name).Encode(), Delivery.ReliableOrdered);
        }

        ModerationOutcome Judge(PlayerSlot moderator, PlayerSlot? target)
        {
            if (!_moderation.IsModerator(moderator.Known!.Key)) return ModerationOutcome.NotModerator;
            if (target == null) return ModerationOutcome.PlayerNotFound;
            return target == moderator || _moderation.IsModerator(target.Known!.Key) ? ModerationOutcome.TargetIsProtected : ModerationOutcome.Done;
        }

        bool Punish(ModerationAction action, string actor, string actorName, KnownPlayer target, uint minutes, string reason)
        {
            bool ban = action == ModerationAction.Ban;
            DateTime now = _utcNow();
            var entry = new ModerationEntry(now, ban ? ModerationOperation.Ban : ModerationOperation.Kick, actor, actorName, target.Key, target.Name,
                ban ? target.Device : null, ban && minutes > 0 ? now.AddMinutes(Math.Min(minutes, LongestBanMinutes)) : null, TextRules.NormalizeModerationReason(reason));
            if (!_moderation.Record(entry) && ban) return false;

            Rejected notice = ban ? Notice(entry) : new Rejected(RejectReason.Kicked, Detail: entry.Reason);
            List<PlayerSlot> hit = Joined().Where(s => ban ? _moderation.BanOf(s.Known!.Key, s.Known.Device) == entry : s.Known!.Key == target.Key).ToList();
            foreach (PlayerSlot slot in hit)
            {
                Kick(slot.PeerId, notice);
                BroadcastSystemMessage($"{slot.Name} foi {(ban ? "banido" : "expulso")} do servidor.");
            }
            return true;
        }

        ModerationEntry FromConsole(ModerationOperation operation, string key, string name) =>
            new(_utcNow(), operation, ModerationEntry.Console, ModerationEntry.Console, key, name);

        void BroadcastToAll(byte[] packet)
        {
            foreach (PlayerSlot slot in Joined()) _transport.Send(slot.PeerId, packet, Delivery.ReliableOrdered);
        }
    }
}
