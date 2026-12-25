using System.Linq;
using System.Numerics;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Server.Config;
using PBSLoaderCommonMultiplayer.Tests.Protocol;
using Xunit;
using static PBSLoaderCommonMultiplayer.Tests.Protocol.WorkshopMessageTests;

namespace PBSLoaderCommonMultiplayer.Tests.Server
{
    public class WorkshopSessionTests
    {
        static readonly Vector3 BusAt = new(50, 0, 80);

        readonly SessionHarness _harness = new();
        readonly int _owner, _mechanic;
        readonly ushort _ownerId, _mechanicId;

        public WorkshopSessionTests()
        {
            (_owner, _mechanic) = (_harness.Join("Dono"), _harness.Join("Mecânico"));
            (_ownerId, _mechanicId) = (_harness.IdOf(_owner), _harness.IdOf(_mechanic));
            Send(_owner, MessageTests.Snapshot(1, BusAt).Encode());
            Send(_mechanic, new PlayerWalkerState(0, WalkerFlags.Active, BusAt + new Vector3(-2, 0, 4), 0f, 0f).Encode());
            Send(_owner, (Sheet() with { PlayerId = 77 }).Encode());
        }

        void Send(int peer, byte[] packet) => _harness.Session.OnPacket(peer, packet, _harness.Now);

        RepairAnswer[] Answers(int peer) => _harness.Transport.To(peer, MessageType.RepairAnswer).Select(p => RepairAnswer.Decode(p)).ToArray();

        string[] Logged(string operation) => _harness.Log.Events.Where(e => e.Operation == operation).Select(e => $"{e.PlayerId}: {e.Reason}").ToArray();

        [Fact]
        public void EveryoneGetsTheSameRulesOnJoining()
        {
            FailureRules[] rules = new[] { _owner, _mechanic }.Select(p => FailureRules.Decode(Assert.Single(_harness.Transport.To(p, MessageType.FailureRules)))).ToArray();

            Assert.Equal(rules[0], rules[1]);
            Assert.Equal((false, (byte)2, (ushort)0xFF, (ushort)100), (rules[0].Enabled, rules[0].Frequency, rules[0].Allowed, rules[0].RepairTimePercent));
            Assert.True(SessionFeatures.Decode(Assert.Single(_harness.Transport.To(_owner, MessageType.SessionFeatures))).HasWorkshops);
        }

        [Fact]
        public void SheetIsStampedRelayedAndKeptForLateJoiners()
        {
            Assert.Equal(_ownerId, BusSheet.Decode(Assert.Single(_harness.Transport.To(_mechanic, MessageType.BusSheet))).PlayerId);
            Assert.Empty(_harness.Transport.To(_owner, MessageType.BusSheet));

            int late = _harness.Join("Atrasado");

            Assert.Equal(_ownerId, BusSheet.Decode(Assert.Single(_harness.Transport.To(late, MessageType.BusSheet))).PlayerId);
        }

        [Fact]
        public void RepairGoesToTheOwnerAndTheLogSaysWhoDidIt()
        {
            Send(_mechanic, new RepairPart(99, _ownerId, Tyre, 0).Encode());

            Assert.Equal(new RepairPart(_mechanicId, _ownerId, Tyre, 0), RepairPart.Decode(Assert.Single(_harness.Transport.To(_owner, MessageType.RepairPart))));
            Assert.Empty(Answers(_mechanic));

            Send(_owner, new RepairAnswer(_mechanicId, 0, Tyre, 0, RepairOutcome.Done).Encode());

            Assert.Equal(new RepairAnswer(_mechanicId, _ownerId, Tyre, 0, RepairOutcome.Done), Assert.Single(Answers(_mechanic)));
            string entry = $"{_mechanicId}: owner {_ownerId} part 1/0";
            Assert.Equal(entry, Assert.Single(Logged("repair_requested")));
            Assert.Equal(entry, Assert.Single(Logged("repair_done")));
        }

        [Fact]
        public void RefusalIsLoggedAndNeverReachesTheOwner()
        {
            Send(_mechanic, new RepairPart(0, _ownerId, Gearbox, 4).Encode());

            Assert.Empty(_harness.Transport.To(_owner, MessageType.RepairPart));
            Assert.Equal(RepairOutcome.NotAccepted, Assert.Single(Answers(_mechanic)).Outcome);
            Assert.Equal($"{_mechanicId}: owner {_ownerId} part 5/4: NotAccepted", Assert.Single(Logged("repair_refused")));
        }

        [Fact]
        public void AnswerNobodyAskedForIsIgnored()
        {
            Send(_owner, new RepairAnswer(_mechanicId, 0, Tyre, 0, RepairOutcome.Done).Encode());

            Assert.Empty(Answers(_mechanic));
            Assert.Empty(Logged("repair_done"));
        }

        [Fact]
        public void MaintenanceLightIsLoggedWhenItChanges()
        {
            foreach (BusSheetFlags flags in new[] { BusSheetFlags.HasFault, BusSheetFlags.HasFault, BusSheetFlags.None }) Send(_owner, Sheet(flags).Encode());

            Assert.Equal(new[] { $"{_ownerId}: on", $"{_ownerId}: off" }, Logged("bus_fault"));
        }

        [Fact]
        public void ChangingBusOrLeavingTakesTheSheetAway()
        {
            Send(_owner, new ChangeVehicle(new VehicleChoice("outro.ini", "s.txt", 1)).Encode());
            Send(_owner, MessageTests.Snapshot(2, BusAt).Encode());

            Send(_mechanic, new RepairPart(0, _ownerId, Tyre, 0).Encode());

            Assert.Equal(RepairOutcome.NotAccepted, Assert.Single(Answers(_mechanic)).Outcome);
        }

        const string Map = "[mapa]\nnome = \"M\"\n[falhas]\n";

        [Fact]
        public void ConfigSetsTheRulesOfTheSession()
        {
            ServerConfig config = ServerConfigLoader.Parse(Map + "habilitado = true\nfrequencia = \"rara\"\ndesligadas = [\"pneu\", \"limpador\"]\ntempo_de_reparo = 250", ".").Config!;

            Assert.Equal(new FailureRules(5, true, 1, 0b0111_1101, 250), config.Failures.ToRules(5));
            Assert.False(ServerConfigLoader.Parse(Map + "frequencia = \"normal\"", ".").Config!.Failures.Enabled);
            Assert.Equal(FailureConfig.Default, ServerConfigLoader.Parse("[mapa]\nnome = \"M\"", ".").Config!.Failures);
        }

        [Theory]
        [InlineData("frequencia = \"sempre\"", "falhas.frequencia")]
        [InlineData("desligadas = [\"pneus\"]", "falhas.desligadas")]
        [InlineData("desligadas = \"pneu\"", "falhas.desligadas")]
        [InlineData("desligadas = [3]", "falhas.desligadas")]
        [InlineData("tempo_de_reparo = 0", "falhas.tempo_de_reparo")]
        public void ConfigMistakesNameTheField(string line, string field) =>
            Assert.StartsWith(field, Assert.Single(ServerConfigLoader.Parse(Map + line, ".").Errors));
    }
}
