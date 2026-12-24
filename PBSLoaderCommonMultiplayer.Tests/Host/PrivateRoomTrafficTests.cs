using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PBSLoaderCommonMultiplayer.Protocol.Host;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Security;
using PBSLoaderCommonMultiplayer.Protocol.Traffic;
using Xunit;

namespace PBSLoaderCommonMultiplayer.Tests.Host
{
    public class PrivateRoomTrafficTests
    {
        const long RoomOpenedMs = 5_000;
        static readonly VehicleChoice Bus = new("B.ini", "s.txt", 1);

        static TrafficSimulator Simulator() => new(
            new MapTrafficGraph(new[]
            {
                new TrafficLane("via", Enumerable.Range(0, 13)
                    .Select(i => new LanePoint(new Vector3(0f, 0f, i * 20f), i * 20f, 1f, TrafficFlags.None)).ToList(), loop: true, allowsBuses: false),
            }, Array.Empty<TrafficStopSignal>()),
            RoomTraffic.ConfigOf(RoomTrafficLevel.Normal)!, seed: 1);

        static (PrivateRoomEngine Engine, PrivateRoomTests.FakeHostTransport Transport) Room()
        {
            var transport = new PrivateRoomTests.FakeHostTransport();
            return (new PrivateRoomEngine(transport, ServerIdentity.Create(), new PrivateRoomConfig("Sala", "Mapa"), RoomOpenedMs), transport);
        }

        static byte[] SnapshotAt(Vector3 position) => new VehicleSnapshot(1, 100, LightFlags.None, 0, VehicleExtras.EngineOn, 0, 0,
            new[] { new SectionPose(position, Quaternion.Identity, Vector3.Zero) }).Encode();

        static List<TrafficBatch> BatchesTo(PrivateRoomTests.FakeHostTransport transport, int peerId) => transport
            .OfType(peerId, MessageType.TrafficBatch).Select(packet => TrafficBatch.Decode(packet)).ToList();

        static void Run(PrivateRoomEngine engine, long fromMs, long durationMs)
        {
            for (long t = 0; t <= durationMs; t += 50) engine.Tick(fromMs + t);
        }

        [Fact]
        public void EveryoneInTheRoomReceivesTheSameCarsOnTheRoomClock()
        {
            (PrivateRoomEngine engine, PrivateRoomTests.FakeHostTransport transport) = Room();
            PrivateRoomTests.JoinPeer(engine, transport, 1, "Host", "", Bus, 6_000);
            PrivateRoomTests.JoinPeer(engine, transport, 2, "Amigo", "", Bus, 6_000);
            engine.StartTraffic(Simulator());
            engine.OnPacket(1, SnapshotAt(new Vector3(20f, 0f, 100f)), 6_000);
            engine.OnPacket(2, SnapshotAt(new Vector3(20f, 0f, 110f)), 6_000);
            Run(engine, 6_000, 3_000);

            TrafficBatch host = BatchesTo(transport, 1).Last(), guest = BatchesTo(transport, 2).Last();
            Assert.NotEmpty(host.Vehicles);
            Assert.Equal(host.ServerTimeMs, guest.ServerTimeMs);
            Assert.InRange(host.ServerTimeMs, 3_500u, 4_000u);
            Assert.Equal(host.Vehicles.Select(v => v.Id).OrderBy(id => id), guest.Vehicles.Select(v => v.Id).OrderBy(id => id));
            Assert.InRange(BatchesTo(transport, 1).Count, 10, 13);
        }

        [Fact]
        public void NoBatchBeforeTheMapIsReadNorAfterShutdownNorWithoutABusOnTheRoad()
        {
            (PrivateRoomEngine engine, PrivateRoomTests.FakeHostTransport transport) = Room();
            PrivateRoomTests.JoinPeer(engine, transport, 1, "Host", "", Bus, 6_000);
            engine.OnPacket(1, SnapshotAt(new Vector3(20f, 0f, 100f)), 6_000);
            Run(engine, 6_000, 1_000);
            Assert.Empty(BatchesTo(transport, 1));

            engine.StartTraffic(Simulator());
            PrivateRoomTests.JoinPeer(engine, transport, 2, "Carregando", "", Bus, 7_000);
            Run(engine, 7_100, 1_000);
            Assert.NotEmpty(BatchesTo(transport, 1));
            Assert.Empty(BatchesTo(transport, 2));

            engine.Shutdown();
            transport.ClearSent();
            Run(engine, 8_200, 1_000);
            Assert.Empty(transport.Sent);
        }

        [Fact]
        public void TrafficSentByAGuestIsIgnored()
        {
            (PrivateRoomEngine engine, PrivateRoomTests.FakeHostTransport transport) = Room();
            PrivateRoomTests.JoinPeer(engine, transport, 1, "Host", "", Bus, 6_000);
            PrivateRoomTests.JoinPeer(engine, transport, 2, "Amigo", "", Bus, 6_000);
            var forged = new TrafficBatch(1, new[] { new TrafficVehicleState(9, 1, TrafficFlags.None, Vector3.Zero, 0f, 90f) });
            engine.OnPacket(2, forged.Encode(), 6_100);
            Run(engine, 6_100, 500);
            Assert.Empty(BatchesTo(transport, 1));
        }

        [Theory]
        [InlineData(RoomTrafficLevel.Light, 20)]
        [InlineData(RoomTrafficLevel.Normal, 40)]
        [InlineData(RoomTrafficLevel.Heavy, 80)]
        public void EachLevelHasItsCeilingAndFitsInOnePacket(RoomTrafficLevel level, int vehicles)
        {
            TrafficConfig config = RoomTraffic.ConfigOf(level)!;
            Assert.True(config.Enabled);
            Assert.Equal(vehicles, config.MaxVehicles);
            Assert.InRange(config.MaxPerPlayer, 1, TrafficBatch.MaxVehiclesPerPacket);
        }

        [Fact]
        public void OffHasNoSimulatorAndIsTheDefaultOfTheEngine()
        {
            Assert.Null(RoomTraffic.ConfigOf(RoomTrafficLevel.Off));
            Assert.Equal(RoomTrafficLevel.Off, new PrivateRoomConfig("Sala", "Mapa").Traffic);
        }

        [Fact]
        public void PumpWithoutLanesIsNeverDue()
        {
            var pump = new TrafficPump(new TrafficSimulator(MapTrafficGraph.Empty, TrafficConfig.Default));
            Assert.False(pump.IsDue(10_000));
            pump.Tick(10_000, new[] { new TrafficPlayer(1, null, null) }, (_, _) => Assert.Fail("sem faixas não há lote"));
        }
    }
}
