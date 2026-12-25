using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Wire;
using Xunit;

namespace PBSLoaderCommonMultiplayer.Tests.Protocol
{
    public class WorkshopMessageTests
    {
        internal const byte Tyre = 1, Gearbox = 5;

        static readonly Vector3 Min = new(-1.3f, 0.3f, -6f), Max = new(1.3f, 3.2f, 6f);

        internal static BusSheet Sheet(BusSheetFlags flags = BusSheetFlags.AcceptsMechanic) => BusSheet.Create(flags, 0.4f, Min, Max, new[]
        {
            new SheetPart(Tyre, 0, new Vector3(-1.2f, 0.5f, 4f), new Vector3(0.4f, 1f, 1f), 2.25f),
            new SheetPart(Tyre, 1, new Vector3(1.2f, 0.5f, 4f), new Vector3(0.4f, 1f, 1f), 8f),
            new SheetPart(Gearbox, 0, new Vector3(0f, 1.1f, 3f), new Vector3(0.62f, 0.4f, 0.7f), 0.75f),
        });

        [Fact]
        public void SheetRoundTrips()
        {
            BusSheet sent = Sheet(BusSheetFlags.HasFault | BusSheetFlags.IsSecured) with { PlayerId = 9 };

            BusSheet read = BusSheet.Decode(sent.Encode());

            Assert.Equal((9, 0.4f, Min, Max), (read.PlayerId, read.LeakLoudness, read.BodyMin, read.BodyMax));
            Assert.True(read.HasFault && read.IsSecured && !read.AcceptsMechanic);
            Assert.Equal(sent.Parts, read.Parts);
            Assert.Equal(8f, read.Find(Tyre, 1)!.Value.Reading);
            Assert.Null(read.Find(Tyre, 2));
        }

        [Fact]
        public void CreateKeepsOnlyWhatCanBeSent()
        {
            var good = new SheetPart(0, 0, Vector3.Zero, Vector3.One, 1f);
            SheetPart[] bad =
            {
                good with { Reading = float.NaN }, good with { Center = new Vector3(41f, 0, 0) }, good with { Center = new Vector3(0, float.NaN, 0) },
                good with { Size = new Vector3(1f, -1f, 1f) }, good with { Size = new Vector3(1f, 1f, float.PositiveInfinity) },
            };

            Assert.Equal(good, Assert.Single(BusSheet.Create(BusSheetFlags.None, 0f, Min, Max, bad.Append(good)).Parts));
            Assert.Equal(BusSheet.MaxParts, BusSheet.Create(BusSheetFlags.None, 0f, Min, Max, Enumerable.Repeat(good, 60)).Parts.Count);
            Assert.Throws<ArgumentException>(() => (Sheet() with { Parts = bad }).Encode());
            Assert.Throws<ArgumentException>(() => (Sheet() with { BodyMin = Max }).Encode());
            Assert.Throws<ArgumentException>(() => (Sheet() with { Parts = Enumerable.Repeat(good, 60).ToArray() }).Encode());
        }

        static PacketWriter SheetStart(byte loudness, byte count, short roof = 320) => Centimetres(
            MessageCodec.Begin(MessageType.BusSheet).WriteUInt16(0).WriteByte(0).WriteByte(loudness), -130, 30, -600, 130, roof, 600).WriteByte(count);

        static PacketWriter Centimetres(PacketWriter w, params short[] values)
        {
            foreach (short value in values) w.WriteUInt16(unchecked((ushort)value));
            return w;
        }

        static PacketWriter Part(PacketWriter w, short sizeX, float reading) => Centimetres(w.WriteByte(0).WriteByte(0), 0, 0, 0, sizeX, 10, 10).WriteSingle(reading);

        public static IEnumerable<object[]> ForgedSheets() => new[]
        {
            SheetStart(11, 0), SheetStart(0, 0, roof: 30), SheetStart(0, 49), SheetStart(0, 1), Part(SheetStart(0, 1), -10, 1f), Part(SheetStart(0, 1), 10, float.NaN),
            Part(SheetStart(0, 0), 10, 1f),
        }.Select(w => new object[] { w.ToArray() });

        [Theory]
        [MemberData(nameof(ForgedSheets))]
        public void DecodeRefusesForgedSheets(byte[] packet) => Assert.Throws<MalformedPacketException>(() => BusSheet.Decode(packet));

        [Fact]
        public void RulesRoundTripAndRefuseValuesOutOfRange()
        {
            var rules = new FailureRules(0xFEDC_BA98_7654_3210, true, 3, 0xFF, 250);

            Assert.Equal(rules, FailureRules.Decode(rules.Encode()));
            Assert.Equal(rules with { Enabled = false }, FailureRules.Decode((rules with { Enabled = false }).Encode()));
            Assert.Throws<MalformedPacketException>(() => FailureRules.Decode((rules with { Frequency = 4 }).Encode()));
            Assert.Throws<MalformedPacketException>(() => FailureRules.Decode((rules with { RepairTimePercent = 9 }).Encode()));
            Assert.Throws<MalformedPacketException>(() => FailureRules.Decode((rules with { RepairTimePercent = 1001 }).Encode()));
        }

        [Fact]
        public void RepairAndAnswerRoundTrip()
        {
            var repair = new RepairPart(4, 7, Tyre, 3);
            var answer = new RepairAnswer(4, 7, Tyre, 3, RepairOutcome.TooSoon);

            Assert.Equal(repair, RepairPart.Decode(repair.Encode()));
            Assert.Equal(answer, RepairAnswer.Decode(answer.Encode()));
            Assert.Throws<MalformedPacketException>(() => RepairPart.Decode((repair with { OwnerId = 0 }).Encode()));
            Assert.Throws<MalformedPacketException>(() => RepairAnswer.Decode((answer with { Outcome = (RepairOutcome)5 }).Encode()));
        }
    }
}
