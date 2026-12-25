using System;
using System.Linq;
using PBSLoaderCommonInterface;
using PBSLoaderCommonMultiplayer.Protocol.Content;
using PBSLoaderCommonMultiplayer.Protocol.Host;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Sync;
using PBSLoaderCommonMultiplayer.Protocol.Traffic;
using PBSLoaderCommonMultiplayer.Protocol.Visual;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Partida;
using UnityEngine;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Autoteste numa sala P2P: abre a tela de criar sala, cria a sala com conteúdo local e põe um <see cref="GhostClient"/>
    /// com o mesmo ônibus. Os passos a partir de <see cref="FirstRoomStep"/> são de cada teste.
    /// </summary>
    internal abstract class RoomSelfTest : SelfTestBase
    {
        protected const int FirstRoomStep = 8;
        const int RoomPort = 27999;

        readonly string _capturePrefix;
        readonly string _mapFilter;
        readonly string _busFilter;

        /// <param name="room"><c>mapa;ônibus</c>, com partes dos nomes.</param>
        protected RoomSelfTest(MultiplayerFlow flow, string argument, string reportFile, string capturePrefix, RoomTrafficLevel level, string room)
            : base(flow, argument, reportFile, capturePrefix)
        {
            string[] parts = room.Split(';');
            (Level, _capturePrefix, _mapFilter, _busFilter) = (level, capturePrefix, parts[0], parts.Length > 1 ? parts[1] : "");
        }

        protected RoomTrafficLevel Level { get; }

        /// <summary>O que o anfitrião escolheu ao criar a sala; null é desligadas.</summary>
        protected virtual FailureRules? Failures => null;

        protected GhostClient? Ghost { get; private set; }

        protected GameObject? Observer { get; set; }

        protected SessionClient? Game => Flow.Join.Game;

        protected virtual bool RoomIsReady => true;

        protected virtual void MapChosen(LocalMapInfo map)
        {
        }

        protected abstract void RunRoomStep(int step);

        protected override void RunStep(int step)
        {
            Ghost?.Tick(JoinFlow.NowMs, Game?.LastSent);
            if (Ghost != null && Game?.LastSent == null)
            {
                Check(false, "sessão mantida durante o teste: " + Flow.Join.LastMessage);
                Finish();
                return;
            }
            switch (step)
            {
                case 0: Flow.PrivateRooms.OpenCreateRoom(); HideNotice(); break;
                case 1: WaitFor(() => Flow.PrivateRooms.CreateRoom.Aberta && StepSeconds > 3, 20, "tela de criar sala aberta", OpenLine, _capturePrefix + "tela"); break;
                case 2: WaitFor(() => LineScreen() != null && Settled(), 60, "tela de linha aberta", Enter, null); break;
                case 3: WaitFor(() => Flow.Join.Joined, 15, "sala criada", Next, null); break;
                case 4: WaitFor(() => Sdk.Fase == Fase.Dirigindo && StepSeconds > 5, 400, "mapa e ônibus carregados", HideNotice, null); break;
                case 5: WaitFor(() => Game is { AnnouncedSections: > 0, SnapshotsSent: > 10 }, 30, "ônibus anunciado", CheckFailureRules, null); break;
                case 6: WaitFor(() => Ghost!.Joined && Game?.LocalVisualOffer != null && Game.LocalLayout != null, 90, "segundo jogador entrou na sala", ShareGhostBus, null); break;
                case 7: WaitFor(() => GhostPuppet is { ActiveDisplay: DisplayLod.Lod0 } && RoomIsReady, 90, "ônibus do segundo jogador com o modelo na tela", Next, null); break;
                default: RunRoomStep(step); break;
            }
        }

        static Il2Cpp.cenaEscolhaLinha? LineScreen() => UnityEngine.Object.FindObjectOfType<Il2Cpp.cenaEscolhaLinha>();

        void OpenLine()
        {
            Flow.PrivateRooms.CreateRoom.Fechar();
            LocalMapInfo? map = LocalModCatalog.ScanMaps(Caminhos.ModsDeMapas).FirstOrDefault(m => m.Name.Contains(_mapFilter, StringComparison.OrdinalIgnoreCase));
            LocalBusInfo? bus = LocalModCatalog.ScanBuses(Caminhos.ModsDeOnibus).FirstOrDefault(b => b.Id.Contains(_busFilter, StringComparison.OrdinalIgnoreCase));
            if (!Check(map != null && bus != null, $"mapa '{map?.Name}' e ônibus '{bus?.Id}'")) { Finish(); return; }
            var target = new PrivateRoomTarget(IsHost: true, new PrivateRoomConfig("Autoteste", map!.Name, Traffic: Level, Failures: Failures), RoomPort,
                GuestEndPoint: null, ExpectedPublicKey: null, Password: null, DisplayName: "Autoteste", MapsFolder: map.MapsFolder);
            MapChosen(map);
            string? error = Flow.Join.OpenPrivateLineScreen(target, map, bus!);
            if (!Check(error == null, "tela de linha pedida: " + (error ?? "ok"))) { Finish(); return; }
            Next();
        }

        void Enter()
        {
            Flow.Join.Enter(go =>
            {
                if (go) LineScreen()?.SalvaLinhaEVaiproMapa();
                else Note("entrada recusada: " + Flow.Join.LastMessage);
            });
            Next();
        }

        // O aviso da comunidade espera um clique que o autoteste não dá, e cobriria as capturas.
        void HideNotice()
        {
            GameObject? notice = GameObject.Find("PBSLoaderCommonInterface_AvisoComunidade");
            if (notice != null) notice.SetActive(false);
            Next();
        }

        void CheckFailureRules()
        {
            Check(BusWorkshop.SessionRules is { } rules && rules.Enabled == (Failures != null) && rules.Frequency == (Failures?.Frequency ?? 0),
                $"regras de falha da sala: {BusWorkshop.SessionRules}");
            if (Failures == null) Check(DrivingPanel.Engine?.Invoke() == null && BusWorkshop.OwnSheet?.Invoke() == null, "sala sem falhas: nada de manutenção no painel nem na oficina");
            StartGhost();
        }

        void StartGhost()
        {
            PrivateRoomHost host = Flow.Join.ActiveHost!;
            VehicleChoice vehicle = GameRedirect.Selection!.Vehicle with { SectionCount = (byte)Game!.AnnouncedSections };
            Ghost = new GhostClient(host.LoopbackEndPoint, CatalogDigest.CreatePrivateRoomDigest(), host.PublicKey, vehicle, JoinFlow.NowMs);
            Next();
        }

        void ShareGhostBus()
        {
            Ghost!.AnnounceLayout(Game!.LocalLayout!);
            Ghost.AnnounceVisual(Game.LocalVisualOffer!);
            Next();
        }

        protected RemotePlayer? GhostPlayer => Game?.Roster.Players.FirstOrDefault(p => p.Name == GhostClient.PlayerName);

        protected RemotePuppet? GhostPuppet => GhostPlayer is { } ghost && Game!.Puppets.TryGet(ghost.Id, out RemotePuppet puppet) ? puppet : null;

        /// <summary>O segundo jogador sai da sala.</summary>
        protected void LeaveRoom()
        {
            Ghost?.Dispose();
            Ghost = null;
        }

        protected override void BeforeQuit()
        {
            if (Observer != null && !Observer.WasCollected) UnityEngine.Object.Destroy(Observer);
            LeaveRoom();
            Flow.Join.Leave(null);
        }
    }
}
