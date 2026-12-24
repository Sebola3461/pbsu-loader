using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PBSLoaderCommonMultiplayer.Protocol.Wire;

namespace PBSLoaderCommonMultiplayer.Protocol.Messages
{
    /// <summary>Vão de porta ao longo do ônibus; <see cref="MaskBit"/> é o bit dela em <see cref="VehicleSnapshot.DoorsOpenMask"/>.</summary>
    public readonly record struct InteriorDoor(byte MaskBit, bool IsLeft, float MinZ, float MaxZ);

    /// <summary>
    /// Por onde dá para andar dentro do ônibus de <see cref="PlayerId"/>, em metros e nas coordenadas da seção da frente:
    /// carroceria, caminhos dos passageiros (na altura dos pés) e portas. O pacote visual não leva os caminhos, porque são
    /// objetos vazios do modelo. O cliente manda com <see cref="PlayerId"/> 0; o servidor preenche e repassa.
    /// </summary>
    public sealed record VehicleInterior(
        ushort PlayerId, Vector3 BodyMin, Vector3 BodyMax, IReadOnlyList<IReadOnlyList<Vector3>> Paths, IReadOnlyList<InteriorDoor> Doors)
    {
        public const int MaxPaths = 64;
        public const int MaxPoints = 600;
        public const int MaxDoors = 8;
        const float UnitsPerMetre = 100f;

        /// <summary>Interior pronto para enviar: descarta o que o <see cref="Decode"/> recusaria e corta no máximo de cada lista.</summary>
        public static VehicleInterior Create(
            Vector3 bodyMin, Vector3 bodyMax, IEnumerable<IReadOnlyList<Vector3>> paths, IEnumerable<InteriorDoor> doors)
        {
            var kept = new List<IReadOnlyList<Vector3>>();
            int points = 0;
            foreach (IReadOnlyList<Vector3> path in paths)
            {
                if (kept.Count == MaxPaths) break;
                if (path.Count is 0 or > byte.MaxValue || points + path.Count > MaxPoints || !path.All(IsOffset)) continue;
                kept.Add(path);
                points += path.Count;
            }
            return new VehicleInterior(0, bodyMin, bodyMax, kept, doors.Where(IsValid).Take(MaxDoors).ToArray());
        }

        public bool HasValidBody =>
            IsOffset(BodyMin) && IsOffset(BodyMax) && BodyMin.X < BodyMax.X && BodyMin.Y < BodyMax.Y && BodyMin.Z < BodyMax.Z;

        static bool IsValid(InteriorDoor door) => door.MaskBit < MaxDoors && IsOffset(door.MinZ) && IsOffset(door.MaxZ) && door.MinZ < door.MaxZ;

        static bool IsOffset(Vector3 v) => IsOffset(v.X) && IsOffset(v.Y) && IsOffset(v.Z);

        static bool IsOffset(float metres) => float.IsFinite(metres) && MathF.Abs(metres) <= VehicleLayout.MaxOffset;

        public byte[] Encode()
        {
            if (Paths.Count > MaxPaths || Paths.Sum(p => p.Count) > MaxPoints || Doors.Count > MaxDoors) throw new ArgumentException("interior too large; use Create");
            if (!HasValidBody || !Paths.All(p => p.Count is > 0 and <= byte.MaxValue && p.All(IsOffset)) || !Doors.All(IsValid))
                throw new ArgumentException("invalid interior; use Create");
            PacketWriter w = MessageCodec.Begin(MessageType.VehicleInterior).WriteUInt16(PlayerId);
            WritePoint(WritePoint(w, BodyMin), BodyMax).WriteByte((byte)Paths.Count);
            foreach (IReadOnlyList<Vector3> path in Paths)
            {
                w.WriteByte((byte)path.Count);
                foreach (Vector3 point in path) WritePoint(w, point);
            }
            w.WriteByte((byte)Doors.Count);
            foreach (InteriorDoor door in Doors)
                WriteOffset(WriteOffset(w.WriteByte(door.MaskBit).WriteByte(door.IsLeft ? (byte)1 : (byte)0), door.MinZ), door.MaxZ);
            return w.ToArray();
        }

        public static VehicleInterior Decode(ReadOnlySpan<byte> packet)
        {
            PacketReader r = MessageCodec.Open(packet, MessageType.VehicleInterior);
            ushort playerId = r.ReadUInt16();
            Vector3 min = ReadPoint(ref r), max = ReadPoint(ref r);
            IReadOnlyList<Vector3>[] paths = ReadPaths(ref r);
            InteriorDoor[] doors = ReadDoors(ref r);
            r.EnsureEnd();
            var interior = new VehicleInterior(playerId, min, max, paths, doors);
            return interior.HasValidBody ? interior : throw new MalformedPacketException("interior body");
        }

        static IReadOnlyList<Vector3>[] ReadPaths(ref PacketReader r)
        {
            int count = r.ReadByte(), points = 0;
            if (count > MaxPaths) throw new MalformedPacketException("interior paths");
            var paths = new IReadOnlyList<Vector3>[count];
            for (int i = 0; i < count; i++)
            {
                var path = new Vector3[r.ReadByte()];
                points += path.Length;
                if (path.Length == 0 || points > MaxPoints) throw new MalformedPacketException("interior points");
                for (int p = 0; p < path.Length; p++) path[p] = ReadPoint(ref r);
                paths[i] = path;
            }
            return paths;
        }

        static InteriorDoor[] ReadDoors(ref PacketReader r)
        {
            int count = r.ReadByte();
            if (count > MaxDoors) throw new MalformedPacketException("interior doors");
            var doors = new InteriorDoor[count];
            for (int i = 0; i < count; i++)
            {
                byte bit = r.ReadByte(), left = r.ReadByte();
                doors[i] = new InteriorDoor(bit, left == 1, ReadOffset(ref r), ReadOffset(ref r));
                if (left > 1 || !IsValid(doors[i])) throw new MalformedPacketException("interior door");
            }
            return doors;
        }

        internal static PacketWriter WritePoint(PacketWriter w, Vector3 v) => WriteOffset(WriteOffset(WriteOffset(w, v.X), v.Y), v.Z);

        internal static Vector3 ReadPoint(ref PacketReader r) => new(ReadOffset(ref r), ReadOffset(ref r), ReadOffset(ref r));

        static PacketWriter WriteOffset(PacketWriter w, float metres) => w.WriteUInt16(unchecked((ushort)(short)MathF.Round(metres * UnitsPerMetre)));

        static float ReadOffset(ref PacketReader r)
        {
            float metres = unchecked((short)r.ReadUInt16()) / UnitsPerMetre;
            return IsOffset(metres) ? metres : throw new MalformedPacketException("interior offset");
        }
    }

    /// <summary>
    /// Jogador a pé dentro do ônibus de <see cref="OwnerId"/>. Vai em coordenadas do ônibus porque, com ele andando, uma
    /// posição do mapa chegaria atrasada e o boneco sairia pela parede. Quem desce volta a mandar <see cref="PlayerWalkerState"/>.
    /// </summary>
    public sealed record WalkerAboard(ushort PlayerId, ushort OwnerId, WalkerFlags Flags, Vector3 Local, float YawDegrees, float SpeedMs)
    {
        public bool IsCrouching => (Flags & WalkerFlags.Crouching) != 0;

        public byte[] Encode() => VehicleInterior.WritePoint(
                MessageCodec.Begin(MessageType.WalkerAboard).WriteUInt16(PlayerId).WriteUInt16(OwnerId).WriteByte((byte)Flags), Local)
            .WriteUInt16(AngleCodec.Pack(YawDegrees))
            .WriteByte((byte)Math.Clamp((int)MathF.Round(SpeedMs * 10f), 0, 255))
            .ToArray();

        public static WalkerAboard Decode(ReadOnlySpan<byte> packet)
        {
            PacketReader r = MessageCodec.Open(packet, MessageType.WalkerAboard);
            var aboard = new WalkerAboard(r.ReadUInt16(), r.ReadUInt16(), (WalkerFlags)r.ReadByte(), VehicleInterior.ReadPoint(ref r),
                AngleCodec.Unpack(r.ReadUInt16()), r.ReadByte() / 10f);
            r.EnsureEnd();
            return aboard.OwnerId != 0 ? aboard : throw new MalformedPacketException("aboard owner");
        }
    }
}
