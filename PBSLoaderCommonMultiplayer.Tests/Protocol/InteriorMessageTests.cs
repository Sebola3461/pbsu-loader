using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Wire;
using Xunit;

namespace PBSLoaderCommonMultiplayer.Tests.Protocol
{
    public class InteriorMessageTests
    {
        static readonly Vector3 Min = new(-1.3f, 0.3f, -6f), Max = new(1.3f, 3.2f, 6f);

        internal static VehicleInterior Interior() => VehicleInterior.Create(Min, Max,
            new[] { new[] { new Vector3(1.6f, 0.2f, 5f), new Vector3(0.9f, 0.8f, 5f), new Vector3(0f, 1.11f, 5f), new Vector3(0f, 1.11f, -5f) } },
            new[] { new InteriorDoor(0, IsLeft: false, 4.5f, 5.5f), new InteriorDoor(3, IsLeft: true, -1f, 0.25f) });

        [Fact]
        public void InteriorRoundTripsToTheCentimetre()
        {
            VehicleInterior sent = Interior() with { PlayerId = 9 };

            VehicleInterior read = VehicleInterior.Decode(sent.Encode());

            Assert.Equal(9, read.PlayerId);
            Assert.Equal(Min, read.BodyMin);
            Assert.Equal(Max, read.BodyMax);
            Assert.Equal(sent.Paths.Single(), read.Paths.Single());
            Assert.Equal(sent.Doors, read.Doors);
        }

        [Fact]
        public void CreateKeepsOnlyWhatCanBeSent()
        {
            Vector3[] Long(int points) => Enumerable.Repeat(Vector3.One, points).ToArray();
            var paths = new List<Vector3[]> { Array.Empty<Vector3>(), Long(256), new[] { new Vector3(float.NaN, 0, 0) }, Long(250), Long(250), Long(250), Long(100) };
            var doors = new[] { new InteriorDoor(8, false, 0, 1), new InteriorDoor(1, false, 1, 1), new InteriorDoor(2, false, 0, 1) };

            VehicleInterior interior = VehicleInterior.Create(Min, Max, paths, doors);

            Assert.Equal(new[] { 250, 250, 100 }, interior.Paths.Select(p => p.Count));
            Assert.Equal(2, Assert.Single(interior.Doors).MaskBit);
            Assert.Equal(VehicleInterior.MaxPaths, VehicleInterior.Create(Min, Max, Enumerable.Repeat(Long(1), 80), doors).Paths.Count);
            Assert.NotEmpty(interior.Encode());
        }

        [Fact]
        public void EncodeRefusesAnInvalidInterior()
        {
            Assert.Throws<ArgumentException>(() => (Interior() with { BodyMin = Max }).Encode());
            Assert.Throws<ArgumentException>(() => (Interior() with { Doors = new[] { new InteriorDoor(9, false, 0, 1) } }).Encode());
            Assert.Throws<ArgumentException>(() => (Interior() with { Paths = Enumerable.Repeat(new[] { Vector3.One }, 65).ToArray() }).Encode());
            Assert.Throws<ArgumentException>(() => (Interior() with { Paths = new[] { Array.Empty<Vector3>() } }).Encode());
        }

        static PacketWriter Body(short maxX = 130) => Offsets(MessageCodec.Begin(MessageType.VehicleInterior).WriteUInt16(0), -130, 30, -600, maxX, 320, 600);

        static PacketWriter Offsets(PacketWriter w, params short[] centimetres)
        {
            foreach (short value in centimetres) w.WriteUInt16(unchecked((ushort)value));
            return w;
        }

        public static IEnumerable<object[]> Forged() => new[]
        {
            Body().WriteByte(65),
            Body().WriteByte(1).WriteByte(0),
            Offsets(Body().WriteByte(1).WriteByte(1), 4100, 0, 0).WriteByte(0),
            Body().WriteByte(0).WriteByte(9),
            Offsets(Body().WriteByte(0).WriteByte(1).WriteByte(0).WriteByte(2), 0, 100),
            Offsets(Body().WriteByte(0).WriteByte(1).WriteByte(8).WriteByte(0), 0, 100),
            Offsets(Body().WriteByte(0).WriteByte(1).WriteByte(0).WriteByte(0), 100, 0),
            Body(maxX: -130).WriteByte(0).WriteByte(0),
            Body().WriteByte(0).WriteByte(0).WriteByte(0),
            Body().WriteByte(0),
        }.Select(w => new object[] { w.ToArray() });

        [Theory]
        [MemberData(nameof(Forged))]
        public void DecodeRefusesForgedInteriors(byte[] packet) => Assert.Throws<MalformedPacketException>(() => VehicleInterior.Decode(packet));

        [Fact]
        public void DecodeStopsAtTheTotalOfPoints()
        {
            PacketWriter w = Body().WriteByte(3);
            for (int path = 0; path < 3; path++)
            {
                w.WriteByte(250);
                for (int point = 0; point < 250; point++) Offsets(w, 0, 0, 0);
            }

            Assert.Throws<MalformedPacketException>(() => VehicleInterior.Decode(w.WriteByte(0).ToArray()));
        }

        [Fact]
        public void AboardRoundTrips()
        {
            var sent = new WalkerAboard(4, 7, WalkerFlags.Active | WalkerFlags.Crouching, new Vector3(-0.25f, 1.11f, 3.4f), 270f, 1.5f);

            Assert.Equal(sent, WalkerAboard.Decode(sent.Encode()));
            Assert.True(sent.IsCrouching);
            Assert.Throws<MalformedPacketException>(() => WalkerAboard.Decode((sent with { OwnerId = 0 }).Encode()));
            Assert.Throws<MalformedPacketException>(() => WalkerAboard.Decode(sent.Encode().Append((byte)0).ToArray()));
        }
    }
}
