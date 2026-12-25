using System;
using PBSLoaderCommonMultiplayer.Protocol.Wire;

namespace PBSLoaderCommonMultiplayer.Protocol.Messages
{
    /// <summary>Servidor dedicado para todos, na entrada e quando o dono dá ou tira o cargo pelo console.</summary>
    public sealed record PlayerRole(ushort PlayerId, bool IsModerator)
    {
        public byte[] Encode() => MessageCodec.Begin(MessageType.PlayerRole).WriteUInt16(PlayerId).WriteByte(IsModerator ? (byte)1 : (byte)0).ToArray();

        public static PlayerRole Decode(ReadOnlySpan<byte> packet)
        {
            PacketReader r = MessageCodec.Open(packet, MessageType.PlayerRole);
            var message = new PlayerRole(r.ReadUInt16(), r.ReadByte() != 0);
            r.EnsureEnd();
            return message;
        }
    }

    public enum ModerationAction : byte { Kick = 0, Ban = 1 }

    /// <summary>
    /// Pedido de um moderador, assinado com a chave dele: o UDP da sessão não é autenticado, e quem estiver na mesma rede
    /// poderia mandar um pedido no lugar dele. <paramref name="Sequence"/> cresce a cada pedido, contra repetição.
    /// <paramref name="Minutes"/> é a duração do banimento, 0 para permanente.
    /// </summary>
    public sealed record ModerationRequest(ModerationAction Action, ushort TargetId, uint Minutes, string Reason, uint Sequence)
    {
        /// <param name="sign">Recebe o pedido sem assinatura e devolve a assinatura dele.</param>
        public byte[] Encode(Func<byte[], byte[]> sign)
        {
            byte[] body = MessageCodec.Begin(MessageType.ModerationRequest).WriteByte((byte)Action).WriteUInt16(TargetId).WriteUInt32(Minutes)
                .WriteString(Reason, ProtocolLimits.MaxModerationReasonBytes).WriteUInt32(Sequence).ToArray();
            byte[] signature = sign(body);
            if (signature.Length != ProtocolLimits.SignatureBytes) throw new ArgumentException("moderation signature size", nameof(sign));
            var packet = new byte[body.Length + signature.Length];
            body.CopyTo(packet, 0);
            signature.CopyTo(packet, body.Length);
            return packet;
        }

        /// <summary>Não confere a assinatura: quem recebe usa <see cref="Split"/> e a chave de quem mandou.</summary>
        public static ModerationRequest Decode(ReadOnlySpan<byte> packet)
        {
            Split(packet, out ReadOnlySpan<byte> body, out _);
            PacketReader r = MessageCodec.Open(body, MessageType.ModerationRequest);
            var action = (ModerationAction)r.ReadByte();
            if (action > ModerationAction.Ban) throw new MalformedPacketException("moderation action");
            var message = new ModerationRequest(action, r.ReadUInt16(), r.ReadUInt32(), r.ReadString(ProtocolLimits.MaxModerationReasonBytes), r.ReadUInt32());
            r.EnsureEnd();
            return message;
        }

        public static void Split(ReadOnlySpan<byte> packet, out ReadOnlySpan<byte> body, out ReadOnlySpan<byte> signature)
        {
            if (packet.Length <= ProtocolLimits.SignatureBytes) throw new MalformedPacketException("moderation signature");
            body = packet[..^ProtocolLimits.SignatureBytes];
            signature = packet[^ProtocolLimits.SignatureBytes..];
        }
    }

    public enum ModerationOutcome : byte
    {
        Done = 0,
        NotModerator = 1,
        /// <summary>O alvo já saiu do servidor.</summary>
        PlayerNotFound = 2,
        /// <summary>O alvo é outro moderador ou quem pediu; só o console pode.</summary>
        TargetIsProtected = 3,
        /// <summary>O servidor não conseguiu gravar o histórico, e o banimento não foi feito.</summary>
        NotSaved = 4,
    }

    public sealed record ModerationAnswer(ModerationAction Action, ModerationOutcome Outcome, string TargetName)
    {
        public byte[] Encode() => MessageCodec.Begin(MessageType.ModerationAnswer).WriteByte((byte)Action).WriteByte((byte)Outcome)
            .WriteString(TargetName, ProtocolLimits.MaxNameBytes).ToArray();

        public static ModerationAnswer Decode(ReadOnlySpan<byte> packet)
        {
            PacketReader r = MessageCodec.Open(packet, MessageType.ModerationAnswer);
            var message = new ModerationAnswer((ModerationAction)r.ReadByte(), (ModerationOutcome)r.ReadByte(), r.ReadString(ProtocolLimits.MaxNameBytes));
            r.EnsureEnd();
            return message;
        }
    }
}
