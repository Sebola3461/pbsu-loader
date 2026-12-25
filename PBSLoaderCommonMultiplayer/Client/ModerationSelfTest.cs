using System;
using System.Linq;
using System.Reflection;
using PBSLoaderCommonInterface;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Security;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Autoteste da moderação (<c>--pbsloadercommonmultiplayer-teste-moderacao=host:porta</c>) num servidor em que o console dá
    /// moderador ao jogador 1: expulsa e bane um <see cref="GhostClient"/> pelo painel, confere que o banido não volta e espera
    /// o console tirar o próprio jogador com o motivo <see cref="ConsoleReason"/>. Grava <c>teste_moderacao.txt</c>.
    /// </summary>
    internal sealed class ModerationSelfTest : EntrySelfTest
    {
        const string ConsoleReason = "teste do console";
        const string BanReason = "batendo nos outros";

        readonly PlayerIdentity _guest = PlayerIdentity.Create(Guid.NewGuid().ToString());
        GhostClient? _ghost;

        internal ModerationSelfTest(MultiplayerFlow flow, string address) : base(flow, address, "teste_moderacao.txt", "mp_moderacao_")
        {
        }

        SessionClient? Game => Flow.Join.Game;

        ushort GhostId => Game!.Roster.Players.First(p => p.Name == GhostClient.PlayerName).Id;

        protected override void LeaveDriving()
        {
            JoinGhost();
            Next();
        }

        protected override void RunStep(int step)
        {
            _ghost?.Tick(JoinFlow.NowMs, Game?.LastSent);
            switch (step - DrivingDoneStep)
            {
                case 0: WaitFor(() => GhostIsIn() && Game!.Moderation.IsOwnModerator, 60, "o console deu o cargo de moderador", OpenPanel, null); break;
                case 1: WaitFor(Settled, 5, "painel com a moderação aberta", () => Ask(ModerationAction.Kick), "mp_moderacao_painel"); break;
                case 2: WaitFor(Settled, 5, "confirmação de expulsar", Accept, "mp_moderacao_confirmar"); break;
                case 3: WaitFor(() => IsDone(ModerationAction.Kick) && _ghost!.Refusal?.Reason == RejectReason.Kicked, 10, "jogador expulso", Rejoin, null); break;
                case 4: WaitFor(GhostIsIn, 15, "expulso pode voltar", AskBan, null); break;
                case 5: WaitFor(Settled, 5, "confirmação de banir", Accept, "mp_moderacao_banir"); break;
                case 6: WaitFor(() => IsDone(ModerationAction.Ban) && WasBanned(), 10, "jogador banido, com prazo e motivo", Rejoin, null); break;
                case 7: WaitFor(() => _ghost!.Refusal != null, 15, "servidor respondeu ao banido", CheckStillBanned, null); break;
                case 8: WaitFor(() => Flow.Join.LastMessage?.Contains(ConsoleReason, StringComparison.Ordinal) == true && Settled(), 60, "tirado pelo console, com o motivo", ShowMessage, "mp_moderacao_aviso"); break;
                case 9: WaitForMenu(); break;
                default: base.RunStep(step); break;
            }
        }

        void JoinGhost()
        {
            _ghost?.Dispose();
            ContentSession session = Flow.Session!;
            _ghost = new GhostClient(session.EndPoint, session.CatalogDigest.ToArray(), session.ServerPublicKey.ToArray(), Game!.LocalVehicle, JoinFlow.NowMs, _guest);
        }

        void Rejoin()
        {
            JoinGhost();
            Next();
        }

        bool GhostIsIn() => _ghost!.Joined && Game?.Roster.Players.Any(p => p.Name == GhostClient.PlayerName) == true;

        void OpenPanel()
        {
            Flow.Players.Toggle();
            Flow.Players.OpenModeration(GhostId, "calma");
            Next();
        }

        void Ask(ModerationAction action)
        {
            Flow.Players.Punish(action);
            Next();
        }

        void AskBan()
        {
            Flow.Players.OpenModeration(GhostId, BanReason, duration: 1);
            Ask(ModerationAction.Ban);
        }

        void Accept()
        {
            typeof(Telas).GetMethod("Aceitar", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
            Next();
        }

        bool IsDone(ModerationAction action) => Game?.Moderation.LastAnswer is { Outcome: ModerationOutcome.Done } answer && answer.Action == action;

        bool WasBanned()
        {
            if (_ghost!.Refusal is not { Reason: RejectReason.Banned, Detail: BanReason } ban) return false;
            double hours = (DateTimeOffset.FromUnixTimeSeconds(ban.UntilUnixSeconds) - DateTimeOffset.UtcNow).TotalHours;
            return hours is > 23 and < 25;
        }

        void CheckStillBanned()
        {
            Check(!_ghost!.Joined && WasBanned(), "banido não volta: " + JoinFlow.Describe(_ghost.Refusal!));
            Next();
        }

        void ShowMessage()
        {
            Note("mensagem: " + Flow.Join.LastMessage);
            Next();
        }

        protected override void BeforeQuit()
        {
            _ghost?.Dispose();
            _guest.Dispose();
            base.BeforeQuit();
        }
    }
}
