using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PBSLoaderCommonMultiplayer.Protocol.Wire;

namespace PBSLoaderCommonMultiplayer.Protocol.Messages
{
    /// <summary>
    /// Regras de falha do servidor dedicado ou de quem abriu a sala, para a sessão inteira. Os valores são os do mod de falhas,
    /// que é quem os entende.
    /// <see cref="RepairTimePercent"/> estica cada passo do conserto; 100 é o normal.
    /// </summary>
    public sealed record FailureRules(ulong Seed, bool Enabled, byte Frequency, ushort Allowed, ushort RepairTimePercent)
    {
        public const byte MaxFrequency = 3;
        public const ushort MinRepairTimePercent = 10, MaxRepairTimePercent = 1000;

        public static FailureRules Off { get; } = new(0, false, 0, 0, 100);

        public byte[] Encode() => MessageCodec.Begin(MessageType.FailureRules)
            .WriteUInt32((uint)Seed).WriteUInt32((uint)(Seed >> 32))
            .WriteByte(Enabled ? (byte)1 : (byte)0).WriteByte(Frequency).WriteUInt16(Allowed).WriteUInt16(RepairTimePercent).ToArray();

        public static FailureRules Decode(ReadOnlySpan<byte> packet)
        {
            PacketReader r = MessageCodec.Open(packet, MessageType.FailureRules);
            ulong seed = r.ReadUInt32() | (ulong)r.ReadUInt32() << 32;
            byte enabled = r.ReadByte();
            var rules = new FailureRules(seed, enabled == 1, r.ReadByte(), r.ReadUInt16(), r.ReadUInt16());
            r.EnsureEnd();
            bool valid = enabled <= 1 && rules.Frequency <= MaxFrequency && rules.RepairTimePercent is >= MinRepairTimePercent and <= MaxRepairTimePercent;
            return valid ? rules : throw new MalformedPacketException("failure rules");
        }
    }

    /// <summary>Uma peça na ficha: onde ela fica, em coordenadas da seção da frente, e o que o instrumento mostra nela.</summary>
    public readonly record struct SheetPart(byte Kind, byte Index, Vector3 Center, Vector3 Size, float Reading);

    [Flags]
    public enum BusSheetFlags : byte
    {
        None = 0,
        AcceptsMechanic = 1 << 0,
        /// <summary>A luz de manutenção do painel está acesa.</summary>
        HasFault = 1 << 1,
        /// <summary>Parado, com motor desligado e freio de mão puxado.</summary>
        IsSecured = 1 << 2,
    }

    /// <summary>
    /// O ônibus de <see cref="PlayerId"/> visto por um mecânico. Leva leituras, e não quais peças quebraram: descobrir é
    /// trabalho de quem mede. O cliente manda com <see cref="PlayerId"/> 0; o servidor preenche e repassa.
    /// <see cref="LeakLoudness"/> é o chiado do vazamento de ar, de 0 (sem vazamento) a 1.
    /// </summary>
    public sealed record BusSheet(ushort PlayerId, BusSheetFlags Flags, float LeakLoudness, Vector3 BodyMin, Vector3 BodyMax, IReadOnlyList<SheetPart> Parts)
    {
        public const int MaxParts = 48;
        const float LoudnessSteps = 10f;

        public bool AcceptsMechanic => (Flags & BusSheetFlags.AcceptsMechanic) != 0;
        public bool HasFault => (Flags & BusSheetFlags.HasFault) != 0;
        public bool IsSecured => (Flags & BusSheetFlags.IsSecured) != 0;

        /// <summary>Ficha pronta para enviar: descarta a peça que o <see cref="Decode"/> recusaria e corta no máximo.</summary>
        public static BusSheet Create(BusSheetFlags flags, float leakLoudness, Vector3 bodyMin, Vector3 bodyMax, IEnumerable<SheetPart> parts) =>
            new(0, flags, leakLoudness, bodyMin, bodyMax, parts.Where(IsValid).Take(MaxParts).ToArray());

        public bool HasValidBody =>
            IsOffset(BodyMin) && IsOffset(BodyMax) && BodyMin.X < BodyMax.X && BodyMin.Y < BodyMax.Y && BodyMin.Z < BodyMax.Z;

        public SheetPart? Find(byte kind, byte index)
        {
            foreach (SheetPart part in Parts)
                if (part.Kind == kind && part.Index == index) return part;
            return null;
        }

        public byte[] Encode()
        {
            if (!HasValidBody || Parts.Count > MaxParts || !Parts.All(IsValid)) throw new ArgumentException("invalid sheet; use Create");
            PacketWriter w = MessageCodec.Begin(MessageType.BusSheet).WriteUInt16(PlayerId).WriteByte((byte)Flags)
                .WriteByte((byte)MathF.Round(Math.Clamp(LeakLoudness, 0f, 1f) * LoudnessSteps));
            VehicleInterior.WritePoint(VehicleInterior.WritePoint(w, BodyMin), BodyMax).WriteByte((byte)Parts.Count);
            foreach (SheetPart part in Parts)
                VehicleInterior.WritePoint(VehicleInterior.WritePoint(w.WriteByte(part.Kind).WriteByte(part.Index), part.Center), part.Size).WriteSingle(part.Reading);
            return w.ToArray();
        }

        public static BusSheet Decode(ReadOnlySpan<byte> packet)
        {
            PacketReader r = MessageCodec.Open(packet, MessageType.BusSheet);
            ushort playerId = r.ReadUInt16();
            var flags = (BusSheetFlags)r.ReadByte();
            float loudness = r.ReadByte() / LoudnessSteps;
            Vector3 min = VehicleInterior.ReadPoint(ref r), max = VehicleInterior.ReadPoint(ref r);
            int count = r.ReadByte();
            if (loudness > 1f || count > MaxParts) throw new MalformedPacketException("bus sheet");
            var parts = new SheetPart[count];
            for (int i = 0; i < count; i++)
            {
                parts[i] = new SheetPart(r.ReadByte(), r.ReadByte(), VehicleInterior.ReadPoint(ref r), VehicleInterior.ReadPoint(ref r), r.ReadFiniteSingle());
                if (!IsValid(parts[i])) throw new MalformedPacketException("sheet part");
            }
            r.EnsureEnd();
            var sheet = new BusSheet(playerId, flags, loudness, min, max, parts);
            return sheet.HasValidBody ? sheet : throw new MalformedPacketException("sheet body");
        }

        static bool IsValid(SheetPart part) =>
            float.IsFinite(part.Reading) && IsOffset(part.Center)
            && IsSide(part.Size.X) && IsSide(part.Size.Y) && IsSide(part.Size.Z);

        static bool IsOffset(Vector3 v) => IsOffset(v.X) && IsOffset(v.Y) && IsOffset(v.Z);

        static bool IsOffset(float metres) => MathF.Abs(metres) <= VehicleLayout.MaxOffset;

        static bool IsSide(float metres) => metres is >= 0f and <= VehicleLayout.MaxOffset;
    }

    /// <summary>O mecânico terminou de trocar uma peça do ônibus de <see cref="OwnerId"/>. O cliente manda com <see cref="MechanicId"/> 0.</summary>
    public sealed record RepairPart(ushort MechanicId, ushort OwnerId, byte Kind, byte Index)
    {
        public byte[] Encode() => MessageCodec.Begin(MessageType.RepairPart)
            .WriteUInt16(MechanicId).WriteUInt16(OwnerId).WriteByte(Kind).WriteByte(Index).ToArray();

        public static RepairPart Decode(ReadOnlySpan<byte> packet)
        {
            PacketReader r = MessageCodec.Open(packet, MessageType.RepairPart);
            var repair = new RepairPart(r.ReadUInt16(), r.ReadUInt16(), r.ReadByte(), r.ReadByte());
            r.EnsureEnd();
            return repair.OwnerId != 0 ? repair : throw new MalformedPacketException("repair owner");
        }
    }

    public enum RepairOutcome : byte
    {
        Done = 0,
        /// <summary>O dono não aceita mecânico, saiu ou não tem oficina.</summary>
        NotAccepted = 1,
        TooFar = 2,
        /// <summary>O ônibus andou, ligou ou soltou o freio antes do fim.</summary>
        NotSecured = 3,
        TooSoon = 4,
    }

    /// <summary>Resposta a <see cref="RepairPart"/>, do servidor ou do dono, só para o mecânico.</summary>
    public sealed record RepairAnswer(ushort MechanicId, ushort OwnerId, byte Kind, byte Index, RepairOutcome Outcome)
    {
        public byte[] Encode() => MessageCodec.Begin(MessageType.RepairAnswer)
            .WriteUInt16(MechanicId).WriteUInt16(OwnerId).WriteByte(Kind).WriteByte(Index).WriteByte((byte)Outcome).ToArray();

        public static RepairAnswer Decode(ReadOnlySpan<byte> packet)
        {
            PacketReader r = MessageCodec.Open(packet, MessageType.RepairAnswer);
            var answer = new RepairAnswer(r.ReadUInt16(), r.ReadUInt16(), r.ReadByte(), r.ReadByte(), (RepairOutcome)r.ReadByte());
            r.EnsureEnd();
            return answer.Outcome <= RepairOutcome.TooSoon ? answer : throw new MalformedPacketException("repair outcome");
        }
    }
}
