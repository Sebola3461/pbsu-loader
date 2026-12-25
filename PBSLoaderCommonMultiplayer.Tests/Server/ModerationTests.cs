using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using PBSLoaderCommonMultiplayer.Protocol;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Security;
using PBSLoaderCommonMultiplayer.Protocol.Validation;
using PBSLoaderCommonMultiplayer.Protocol.Wire;
using PBSLoaderCommonMultiplayer.Server.Moderation;
using PBSLoaderCommonMultiplayer.Tests.Protocol;
using Xunit;

namespace PBSLoaderCommonMultiplayer.Tests.Server
{
    public sealed class ModerationTests : IDisposable
    {
        readonly string _folder = Path.Combine(Path.GetTempPath(), "pbmp-moderacao-" + Guid.NewGuid().ToString("N"));
        readonly PlayerIdentity _ana = PlayerIdentity.Create("pc-da-ana");
        readonly PlayerIdentity _bia = PlayerIdentity.Create("pc-da-bia");
        readonly PlayerIdentity _caio = PlayerIdentity.Create("pc-do-caio");
        readonly ServerIdentity _server = ServerIdentity.Create();
        readonly List<string> _console = new();

        string HistoryPath => Path.Combine(_folder, "moderacao.jsonl");

        public void Dispose()
        {
            _server.Dispose();
            _ana.Dispose();
            _bia.Dispose();
            _caio.Dispose();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }

        /// <summary>Uma subida do servidor com o histórico que está no disco.</summary>
        (SessionHarness Session, ServerConsole Console) Start()
        {
            SessionHarness? h = null;
            var book = new ModerationBook(ModerationHistory.Open(HistoryPath), () => new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc) + (h?.Elapsed ?? TimeSpan.Zero));
            h = new SessionHarness(moderation: book, identity: _server);
            _console.Clear();
            return (h, new ServerConsole(h.Session, _console.Add));
        }

        static bool IsModeratorFor(SessionHarness h, int viewer, int player) =>
            h.Transport.To(viewer, MessageType.PlayerRole).Select(p => PlayerRole.Decode(p)).LastOrDefault(r => r.PlayerId == h.IdOf(player))?.IsModerator == true;

        uint _sequence;

        ModerationRequest Request(ModerationAction action, ushort target, uint minutes, string reason) => new(action, target, minutes, reason, ++_sequence);

        byte[] Signed(SessionHarness h, int peer, ModerationRequest request, PlayerIdentity signer) =>
            request.Encode(body => signer.SignRequest(body, h.NonceOf(peer), _server.PublicKey));

        ModerationAnswer Ask(SessionHarness h, int moderator, ModerationRequest request, PlayerIdentity? signer = null)
        {
            h.Session.OnPacket(moderator, Signed(h, moderator, request, signer ?? _ana), h.Now);
            return ModerationAnswer.Decode(h.Transport.To(moderator, MessageType.ModerationAnswer).Last());
        }

        [Fact]
        public void ProofIsTiedToTheKeyTheChallengeAndTheServer()
        {
            using ServerIdentity server = ServerIdentity.Create(), other = ServerIdentity.Create();
            byte[] nonce = PasswordProof.CreateNonce();
            PlayerProof proof = _ana.Prove(nonce, server.PublicKey);

            Assert.True(PlayerIdentity.Verify(proof, nonce, server.PublicKey));
            Assert.False(PlayerIdentity.Verify(proof, PasswordProof.CreateNonce(), server.PublicKey));
            Assert.False(PlayerIdentity.Verify(proof, nonce, other.PublicKey));
            Assert.False(PlayerIdentity.Verify(proof with { DeviceCode = new byte[ProtocolLimits.DeviceCodeBytes] }, nonce, server.PublicKey));
            Assert.False(PlayerIdentity.Verify(proof with { PublicKey = _bia.Prove(nonce, server.PublicKey).PublicKey }, nonce, server.PublicKey));
        }

        [Fact]
        public void DeviceCodeIsStableOnOneServerAndDifferentOnAnother()
        {
            using ServerIdentity server = ServerIdentity.Create(), other = ServerIdentity.Create();
            using PlayerIdentity newKey = PlayerIdentity.Create("pc-da-ana"), unknown = PlayerIdentity.Create(" ");
            byte[] nonce = PasswordProof.CreateNonce();
            byte[] code = _ana.Prove(nonce, server.PublicKey).DeviceCode;

            Assert.Equal(code, newKey.Prove(nonce, server.PublicKey).DeviceCode);
            Assert.NotEqual(code, _ana.Prove(nonce, other.PublicKey).DeviceCode);
            Assert.All(unknown.Prove(nonce, server.PublicKey).DeviceCode, b => Assert.Equal(0, b));
        }

        [Fact]
        public void KeySurvivesExportAndGarbageIsRefused()
        {
            using PlayerIdentity again = PlayerIdentity.Import(_ana.ExportPrivateKey(), null);
            Assert.Equal(_ana.ShortFingerprint, again.ShortFingerprint);
            Assert.Throws<InvalidDataException>(() => PlayerIdentity.Import(new byte[] { 1, 2, 3 }, null));
        }

        [Fact]
        public void MessagesRoundTrip()
        {
            using ServerIdentity server = ServerIdentity.Create();
            PlayerProof proof = _ana.Prove(PasswordProof.CreateNonce(), server.PublicKey);
            PlayerProof read = Join.Decode(new Join(Array.Empty<byte>(), MessageTests.Bus, proof).Encode()).Player!;
            Assert.Equal(proof.PublicKey.Concat(proof.DeviceCode).Concat(proof.Signature), read.PublicKey.Concat(read.DeviceCode).Concat(read.Signature));
            Assert.Throws<ArgumentException>(() => new Join(Array.Empty<byte>(), MessageTests.Bus, proof with { Signature = new byte[2] }).Encode());

            var role = new PlayerRole(7, true);
            Assert.Equal(role, PlayerRole.Decode(role.Encode()));
            var request = new ModerationRequest(ModerationAction.Ban, 9, 1440, "batendo nos outros", 3);
            byte[] encoded = request.Encode(_ => new byte[ProtocolLimits.SignatureBytes]);
            Assert.Equal(request, ModerationRequest.Decode(encoded));
            Assert.Throws<ArgumentException>(() => request.Encode(_ => new byte[3]));
            Assert.Throws<MalformedPacketException>(() => ModerationRequest.Decode(encoded.AsSpan(0, ProtocolLimits.SignatureBytes)));
            var answer = new ModerationAnswer(ModerationAction.Kick, ModerationOutcome.TargetIsProtected, "Ana");
            Assert.Equal(answer, ModerationAnswer.Decode(answer.Encode()));
            byte[] unknownAction = (byte[])encoded.Clone();
            unknownAction[1] = 9;
            Assert.Throws<MalformedPacketException>(() => ModerationRequest.Decode(unknownAction));

            var ban = new Rejected(RejectReason.Banned, 1_800_000_000, "ofensa");
            Assert.Equal(ban, Rejected.Decode(ban.Encode()));
            Assert.Equal(2, new Rejected(RejectReason.ProtocolMismatch, 5, "nada").Encode().Length);
            Assert.Equal(new Rejected(RejectReason.Kicked), Rejected.Decode(new byte[] { (byte)MessageType.Rejected, (byte)RejectReason.Kicked }));
        }

        [Fact]
        public void ReasonFitsTheMessageOnOneLine()
        {
            Assert.Equal("a b", TextRules.NormalizeModerationReason(" a \r\n b "));
            Assert.Equal("", TextRules.NormalizeModerationReason(null));
            Assert.Equal("", TextRules.NormalizeModerationReason("a\u202Eb"));
            Assert.Equal(ProtocolLimits.MaxModerationReasonChars, TextRules.NormalizeModerationReason(new string('x', 500)).Length);
            Assert.True(Encoding.UTF8.GetByteCount(TextRules.NormalizeModerationReason(new string('漢', 500))) <= ProtocolLimits.MaxModerationReasonBytes);
        }

        [Fact]
        public void NobodyEntersWithoutProvingTheKey()
        {
            var h = new SessionHarness();
            int silent = h.Connect("Ana");
            h.Session.OnPacket(silent, new Join(Array.Empty<byte>(), MessageTests.Bus).Encode(), h.Now);
            int first = h.Connect("Bia"), second = h.Connect("Caio");
            h.Session.OnPacket(second, new Join(Array.Empty<byte>(), MessageTests.Bus, h.Prove(first, _bia)).Encode(), h.Now);

            Assert.Equal(new[] { (silent, RejectReason.InvalidIdentity), (second, RejectReason.InvalidIdentity) }, h.Transport.Disconnected);
            Assert.Equal(0, h.Session.JoinedCount);
        }

        [Fact]
        public void RoleFollowsTheKeyAndNotTheName()
        {
            (SessionHarness h, ServerConsole console) = Start();
            int ana = h.Join("player123", player: _ana), bia = h.Join("Bia", player: _bia);
            console.Execute("op PLAYER123");
            Assert.True(IsModeratorFor(h, ana, ana) && IsModeratorFor(h, bia, ana));

            (h, console) = Start();
            int impostor = h.Join("player123", player: _bia), renamed = h.Join("Outro nome", player: _ana);
            Assert.False(IsModeratorFor(h, renamed, impostor));
            Assert.True(IsModeratorFor(h, renamed, renamed) && IsModeratorFor(h, impostor, renamed));
            int late = h.Join("Caio", player: _caio);
            Assert.True(IsModeratorFor(h, late, renamed));

            console.Execute("deop player123");
            Assert.False(IsModeratorFor(h, late, renamed));
            Assert.Equal(ModerationOutcome.NotModerator, Ask(h, renamed, Request(ModerationAction.Kick, h.IdOf(late), 0, "")).Outcome);
        }

        [Fact]
        public void ModeratorKicksAndBansFromTheGame()
        {
            (SessionHarness h, ServerConsole console) = Start();
            var notices = new List<string>();
            h.Session.ModerationNotice = notices.Add;
            int ana = h.Join("Ana", player: _ana), bia = h.Join("Bia", player: _bia), caio = h.Join("Caio", player: _caio);
            console.Execute("op Ana");

            Assert.Equal(new ModerationAnswer(ModerationAction.Kick, ModerationOutcome.Done, "Bia"), Ask(h, ana, Request(ModerationAction.Kick, h.IdOf(bia), 0, "calma")));
            Assert.Equal(new Rejected(RejectReason.Kicked, 0, "calma"), h.Transport.Notices.Last());
            Assert.Equal(2, h.Join("Bia", player: _bia) - ana - 1);

            Ask(h, ana, Request(ModerationAction.Ban, h.IdOf(caio), 60, "batendo"));
            Rejected ban = h.Transport.Notices.Last();
            Assert.Equal((RejectReason.Banned, "batendo"), (ban.Reason, ban.Detail));
            Assert.Equal(new DateTimeOffset(2026, 12, 10, 13, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(), ban.UntilUnixSeconds);
            Assert.Equal(new[] { "[Moderação] Ana expulsou Bia.", "[Moderação] Ana baniu Caio." }, notices);

            ModerationEntry saved = ModerationHistory.Open(HistoryPath).Entries.Last();
            Assert.Equal((ModerationOperation.Ban, "Ana", "Caio", "batendo"), (saved.Operation, saved.ActorName, saved.TargetName, saved.Reason));
            Assert.Equal(h.Session.KnownPlayers.First(p => p.Name == "Ana").Key, saved.Actor);
        }

        [Fact]
        public void ForgedRepeatedOrAlteredRequestsAreIgnored()
        {
            (SessionHarness h, ServerConsole console) = Start();
            int ana = h.Join("Ana", player: _ana), bia = h.Join("Bia", player: _bia), caio = h.Join("Caio", player: _caio);
            console.Execute("op Ana");
            byte[] kickBia = Signed(h, ana, Request(ModerationAction.Kick, h.IdOf(bia), 0, ""), _ana);
            byte[] altered = (byte[])kickBia.Clone();
            altered[1] = (byte)ModerationAction.Ban;

            h.Session.OnPacket(ana, Signed(h, ana, Request(ModerationAction.Kick, h.IdOf(bia), 0, ""), _caio), h.Now);
            h.Session.OnPacket(ana, Signed(h, caio, Request(ModerationAction.Kick, h.IdOf(bia), 0, ""), _ana), h.Now);
            h.Session.OnPacket(ana, altered, h.Now);
            Assert.Equal(3, h.Session.JoinedCount);

            h.Session.OnPacket(ana, kickBia, h.Now);
            Assert.Equal(2, h.Session.JoinedCount);
            h.Session.OnPacket(ana, kickBia, h.Now);
            Assert.Equal(4, h.Log.Operations.Count(o => o == "moderation_forged"));
            Assert.Single(h.Transport.To(ana, MessageType.ModerationAnswer));
        }

        [Fact]
        public void ModeratorCannotTouchModeratorsHimselfOrWhoLeft()
        {
            (SessionHarness h, ServerConsole console) = Start();
            int ana = h.Join("Ana", player: _ana), bia = h.Join("Bia", player: _bia);
            console.Execute("op Ana");
            console.Execute("op Bia");

            Assert.Equal(ModerationOutcome.TargetIsProtected, Ask(h, ana, Request(ModerationAction.Ban, h.IdOf(bia), 0, "")).Outcome);
            Assert.Equal(ModerationOutcome.TargetIsProtected, Ask(h, ana, Request(ModerationAction.Kick, h.IdOf(ana), 0, "")).Outcome);
            Assert.Equal(ModerationOutcome.PlayerNotFound, Ask(h, ana, Request(ModerationAction.Kick, 999, 0, "")).Outcome);
            Assert.Equal(3, h.Log.Operations.Count(o => o == "moderation_refused"));
            Assert.Equal(2, h.Session.JoinedCount);
        }

        [Fact]
        public void BanHoldsTheKeyAndTheComputerUntilItExpires()
        {
            (SessionHarness h, ServerConsole console) = Start();
            h.Join("Ana", player: _ana);
            console.Execute("banir Ana 7d xingando no chat");

            (h, _) = Start();
            h.Join("Nome novo", player: _ana);
            using PlayerIdentity newKey = PlayerIdentity.Create("pc-da-ana");
            h.Join("Chave nova", player: newKey);
            Assert.All(h.Transport.Notices, n => Assert.Equal((RejectReason.Banned, "xingando no chat"), (n.Reason, n.Detail)));
            Assert.Equal((2, 0), (h.Transport.Notices.Count, h.Session.JoinedCount));

            h.Elapsed = TimeSpan.FromDays(7);
            h.Join("Ana", player: _ana);
            Assert.Equal(1, h.Session.JoinedCount);
        }

        [Fact]
        public void ModeratorOnTheSameComputerIsNotCaughtByTheBan()
        {
            (SessionHarness h, ServerConsole console) = Start();
            using PlayerIdentity brother = PlayerIdentity.Create("pc-da-ana");
            int ana = h.Join("Ana", player: _ana), other = h.Join("Irmão", player: brother);
            console.Execute("op Ana");

            Assert.Equal(ModerationOutcome.Done, Ask(h, ana, Request(ModerationAction.Ban, h.IdOf(other), 0, "")).Outcome);
            Assert.Equal("Ana", Assert.Single(h.Session.KnownPlayers).Name);
            Assert.Equal(0u, h.Transport.Notices.Last().UntilUnixSeconds);
        }

        [Fact]
        public void ConsoleBansAModeratorWhoAlsoLosesTheRole()
        {
            (SessionHarness h, ServerConsole console) = Start();
            h.Join("Ana", player: _ana);
            console.Execute("op Ana");
            console.Execute("ban Ana");
            Assert.Empty(h.Session.Moderation.Moderators);
            console.Execute("banidos");
            Assert.Contains("sem prazo", _console.Last());
            console.Execute("desbanir ana");
            Assert.Empty(h.Session.Moderation.ActiveBans);
            Assert.Equal(new[] { ModerationOperation.Op, ModerationOperation.Deop, ModerationOperation.Ban, ModerationOperation.Unban },
                ModerationHistory.Open(HistoryPath).Entries.Select(e => e.Operation));
        }

        [Fact]
        public void WhoLeftInAHurryCanBeBannedByNumber()
        {
            (SessionHarness h, ServerConsole console) = Start();
            int ana = h.Join("Ana", player: _ana);
            ushort id = h.IdOf(ana);
            h.Session.OnDisconnected(ana);

            console.Execute("banir Ana");
            Assert.Contains("já saiu; use o número", _console.Last());
            console.Execute($"expulsar #{id}");
            Assert.Contains("já saiu", _console.Last());
            console.Execute($"banir #{id} 30m");
            Assert.Contains("banido, até", _console.Last());
            h.Join("Ana", player: _ana);
            Assert.Equal(0, h.Session.JoinedCount);
        }

        [Fact]
        public void ConsoleAsksForTheNumberWhenNamesOverlap()
        {
            (SessionHarness h, ServerConsole console) = Start();
            h.Join("Ana", player: _ana);
            int second = h.Join("Ana 7d", player: _bia);
            console.Execute("banir Ana 7d");
            Assert.Contains("use o número", _console.Last());
            Assert.Equal(2, h.Session.JoinedCount);
            console.Execute("op Ana");
            Assert.Equal("Ana", Assert.Single(h.Session.Moderation.Moderators).TargetName);
            console.Execute($"expulsar #{h.IdOf(second)} chega");
            Assert.Equal("chega", h.Transport.Notices.Last().Detail);
        }

        [Fact]
        public void ConsoleAnswersEveryCommand()
        {
            (SessionHarness h, ServerConsole console) = Start();
            foreach (string line in new[] { "", "jogadores", "ops", "banidos", "ajuda", "xyz", "op #99", "op #x", "deop Ana", "desbanir Ana" }) console.Execute(line);
            Assert.Equal(9, _console.Count);
            Assert.Contains("Comando desconhecido: xyz", _console[4]);

            int ana = h.Join("Ana", player: _ana);
            h.Join("Bia", player: _bia);
            h.Session.OnDisconnected(ana);
            console.Execute("/op Bia");
            console.Execute("op Bia");
            Assert.Contains("já é moderador", _console.Last());
            _console.Clear();
            console.Execute("jogadores");
            Assert.Equal(4, _console.Count);
            Assert.EndsWith("moderador", _console[1]);
            Assert.Contains("Ana", _console[3]);
        }

        [Fact]
        public void LongerNameThatJustLeftIsNotTakenForAShorterOne()
        {
            (SessionHarness h, ServerConsole console) = Start();
            h.Join("Ana", player: _ana);
            int paula = h.Join("Ana Paula", player: _bia);
            h.Session.OnDisconnected(paula);
            console.Execute("banir Ana Paula");
            Assert.Contains("use o número", _console.Last());
            Assert.Empty(h.Session.Moderation.ActiveBans);
        }

        [Fact]
        public void DeopAndUnbanTakeTheNumberFromTheList()
        {
            (SessionHarness h, ServerConsole console) = Start();
            h.Join("Ana", player: _ana);
            console.Execute("op Ana");
            (h, console) = Start();
            ushort id = h.IdOf(h.Join("Nome novo", player: _ana));
            console.Execute($"desbanir #{id}");
            Assert.Contains("nenhum banido", _console.Last());
            console.Execute($"deop #{id}");
            Assert.Empty(h.Session.Moderation.Moderators);
            console.Execute($"banir #{id}");
            console.Execute($"desbanir #{id}");
            Assert.Empty(h.Session.Moderation.ActiveBans);
        }

        [Fact]
        public void SameNameInTheListAsksForTheCode()
        {
            (SessionHarness h, ServerConsole console) = Start();
            int first = h.Join("Ana", player: _ana);
            console.Execute("op Ana");
            h.Session.OnDisconnected(first);
            int second = h.Join("Ana", player: _bia);
            console.Execute("op Ana");
            Assert.Contains("use o número", _console.Last());
            console.Execute($"op #{h.IdOf(second)}");
            console.Execute("deop Ana");
            Assert.Contains("use o código", _console.Last());
            console.Execute("deop " + _ana.ShortFingerprint);
            Assert.Equal(_bia.ShortFingerprint, ServerIdentity.ShortFingerprintOf(Assert.Single(h.Session.Moderation.Moderators).Target));
        }

        [Theory]
        [InlineData("30m", 30u)]
        [InlineData("12H", 720u)]
        [InlineData("7d", 10080u)]
        [InlineData("0d", null)]
        [InlineData("d", null)]
        [InlineData("7x", null)]
        [InlineData("-1d", null)]
        [InlineData("", null)]
        public void DurationIsReadOrLeftInTheReason(string word, uint? minutes) => Assert.Equal(minutes, ServerConsole.ParseMinutes(word));

        [Fact]
        public void NothingChangesWhenTheHistoryCannotBeSaved()
        {
            (SessionHarness h, ServerConsole console) = Start();
            int ana = h.Join("Ana", player: _ana), bia = h.Join("Bia", player: _bia);
            console.Execute("op Ana");
            File.Delete(HistoryPath);
            Directory.CreateDirectory(HistoryPath);

            console.Execute("op Bia");
            Assert.Contains("Nada mudou", _console.Last());
            console.Execute("banir Ana");
            Assert.Contains("Nada mudou", _console.Last());
            Assert.Equal(ModerationOutcome.NotSaved, Ask(h, ana, Request(ModerationAction.Ban, h.IdOf(bia), 0, "")).Outcome);
            Assert.Equal(2, h.Session.JoinedCount);
            Assert.Equal(ModerationOutcome.Done, Ask(h, ana, Request(ModerationAction.Kick, h.IdOf(bia), 0, "")).Outcome);
            Assert.Equal(1, h.Session.JoinedCount);
        }

        [Fact]
        public void HistoryDropsAnInterruptedWriteAndRefusesATamperedLine()
        {
            (SessionHarness h, ServerConsole console) = Start();
            h.Join("Ana", player: _ana);
            console.Execute("op Ana");
            string good = File.ReadAllText(HistoryPath);

            File.WriteAllText(HistoryPath, good + "{\"utc\":\"2026");
            ModerationHistory history = ModerationHistory.Open(HistoryPath);
            Assert.Single(history.Entries);
            Assert.Equal("{\"utc\":\"2026", history.DroppedLine);
            Assert.Equal(good, File.ReadAllText(HistoryPath));

            File.WriteAllText(HistoryPath, good.TrimEnd());
            history = ModerationHistory.Open(HistoryPath);
            Assert.Single(history.Entries);
            Assert.Null(history.DroppedLine);

            File.AppendAllText(HistoryPath, "{\"utc\":\"2026");
            history.Append(history.Entries[0]);
            Assert.Equal(good + good, File.ReadAllText(HistoryPath));

            File.WriteAllText(HistoryPath, "\n" + good);
            Assert.Single(ModerationHistory.Open(HistoryPath).Entries);
            foreach (string bad in new[] { "{}", "lixo", "null", good.Trim().Replace("\"console\"", "\"\""), good.Trim().Replace("\"op\"", "\"dono\"") })
            {
                File.WriteAllText(HistoryPath, good + bad + "\n");
                Assert.Contains("linha 2", Assert.Throws<InvalidDataException>(() => ModerationHistory.Open(HistoryPath)).Message);
            }
        }

        [Fact]
        public void PipedLinesReachTheServerAndThenTheChildProcess()
        {
            using var gate = new ManualResetEventSlim();
            var input = new ConsoleInput(new GatedReader("jogadores", gate, "banidos"), lineWaiting: null);
            string line = "";
            Assert.True(SpinWait.SpinUntil(() => input.TryRead(out line), 5000));
            Assert.Equal("jogadores", line);

            ProcessStartInfo echo = OperatingSystem.IsWindows() ? new ProcessStartInfo("findstr", "/n ^") : new ProcessStartInfo("cat");
            echo.UseShellExecute = false;
            echo.RedirectStandardOutput = true;
            using Process child = Process.Start(input.HandOver(echo))!;
            input.ForwardTo(child);
            gate.Set();
            Assert.Contains("banidos", ReadFirstLine(child));
            child.StandardInput.Close();
            Assert.True(child.WaitForExit(5000));
        }

        // O findstr só escreve quando a entrada fecha, então a leitura vem depois de fechar.
        static string ReadFirstLine(Process child)
        {
            Thread.Sleep(300);
            child.StandardInput.Close();
            return child.StandardOutput.ReadToEnd();
        }

        [Fact]
        public void InteractiveConsoleStopsReadingForTheChildProcess()
        {
            bool waiting = false;
            var input = new ConsoleInput(new StringReader("ops\nbanidos"), () => waiting);
            Thread.Sleep(150);
            Assert.False(input.TryRead(out _));
            ProcessStartInfo child = input.HandOver(new ProcessStartInfo("nada"));
            waiting = true;
            Thread.Sleep(250);
            Assert.False(child.RedirectStandardInput);
            Assert.True(!input.TryRead(out _) || !input.TryRead(out _));
        }

        sealed class GatedReader : TextReader
        {
            readonly Queue<string> _lines;
            readonly ManualResetEventSlim _gate;
            bool _first = true;

            public GatedReader(string first, ManualResetEventSlim gate, string then) => (_lines, _gate) = (new Queue<string>(new[] { first, then }), gate);

            public override string? ReadLine()
            {
                if (!_first) _gate.Wait();
                _first = false;
                return _lines.TryDequeue(out string? line) ? line : null;
            }
        }
    }
}
