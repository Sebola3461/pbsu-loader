using System.Linq;
using PBSLoaderCommonMultiplayer.Protocol.Host;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Autoteste de andar dentro do ônibus de outro jogador (<c>--pbsloadercommonmultiplayer-teste-dentro=mapa;ônibus</c>, com
    /// partes dos nomes): entra pela porta do ônibus do segundo jogador, anda no corredor, vai junto com o ônibus andando,
    /// desce com as portas fechadas, vê o segundo jogador dentro do próprio ônibus e fica no chão quando ele sai da sala.
    /// Grava <c>teste_dentro.txt</c> e capturas <c>mp_dentro_*.png</c> e fecha o jogo.
    /// </summary>
    internal sealed class WalkInsideSelfTest : RoomSelfTest
    {
        const float BusSpeedMs = 6f;
        const float SamePlaceMetres = 0.6f;

        Vector3 _markLocal, _markWorld;
        WalkerAboard? _ghostInside;

        internal WalkInsideSelfTest(MultiplayerFlow flow, string argument)
            : base(flow, argument, "teste_dentro.txt", "mp_dentro_", RoomTrafficLevel.Off, argument)
        {
        }

        protected override void RunRoomStep(int step)
        {
            switch (step - FirstRoomStep)
            {
                case 0: WaitFor(() => Game!.InteriorPublisher.Current != null, 20, "interior do ônibus lido e enviado", OpenGhostBus, null); break;
                case 1: WaitFor(() => Game!.GuestBuses.Count == 1 && Game.IsLocalWalking && GhostPuppet is { } p && p.IsDoorOpen(0) && StepSeconds > 2, 15, "ônibus do outro aberto para quem está a pé", WalkToTheDoor, null); break;
                case 2: WaitFor(() => AndarAPe.GuestBus != null, 8, "entrou pela porta aberta", ClimbTheSteps, null); break;
                case 3: WaitFor(() => StepSeconds > 2, 5, "subiu os degraus", WalkDownTheAisle, null); break;
                case 4: WaitFor(() => StepSeconds > 2.5, 5, "andou no corredor", CheckAisle, "mp_dentro_salao"); break;
                case 5: DriveGhostBus(); WaitFor(() => StepSeconds > 4, 6, "ônibus do outro andou", CheckCarriedAlong, "mp_dentro_andando"); break;
                case 6: WaitFor(() => GhostPuppet is { DoorsOpen: false } && StepSeconds > 1.5, 10, "portas do outro fechadas", LeaveThroughClosedDoors, null); break;
                case 7: WaitFor(() => Ghost!.LastAboard != null && Veiculo.Portas.AlgumaAberta && StepSeconds > 1.5, 10, "porta do próprio ônibus aberta", BringGhostInside, null); break;
                case 8: Observe(); WaitFor(() => GhostIsInsideOwnBus() && StepSeconds > 2, 10, "outro jogador aparece dentro do meu ônibus", ReturnToGhostBus, "mp_dentro_visita"); break;
                case 9: WaitFor(() => GhostPuppet is { } p && p.IsDoorOpen(0) && StepSeconds > 1.5, 10, "porta do outro aberta de novo", WalkToTheDoor, null); break;
                case 10: WaitFor(() => AndarAPe.GuestBus != null, 8, "entrou de novo", GhostQuits, null); break;
                case 11: WaitFor(() => AndarAPe.GuestBus == null && StepSeconds > 1, 20, "ônibus some com o jogador dentro", CheckLeftOnTheGround, null); break;
            }
        }

        void OpenGhostBus()
        {
            VehicleInterior interior = Game!.InteriorPublisher.Current!;
            Note($"interior: carroceria {interior.BodyMin} a {interior.BodyMax}, {interior.Paths.Count} caminho(s), {interior.Paths.Sum(p => p.Count)} ponto(s), "
                + $"{interior.Doors.Count} porta(s), {interior.Encode().Length} bytes");
            Ghost!.AnnounceInterior(interior);
            Ghost.DoorsOpen = true;
            Check(AndarAPe.Descer(), "jogador a pé");
            Next();
        }

        Transform GhostBus => GhostPuppet!.Root!;

        void WalkToTheDoor()
        {
            InteriorDoor door = Game!.InteriorPublisher.Current!.Doors.First(d => d.MaskBit == 0);
            VehicleInterior interior = Game.InteriorPublisher.Current;
            float side = door.IsLeft ? -1f : 1f;
            var outside = new Vector3((door.IsLeft ? interior.BodyMin.X : interior.BodyMax.X) + side * 1f, interior.BodyMin.Y + 1f, (door.MinZ + door.MaxZ) / 2f);
            Vector3 from = GhostBus.position + GhostBus.rotation * outside;
            bool ground = Physics.Raycast(from, Vector3.down, out RaycastHit hit, 5f, ~0, QueryTriggerInteraction.Ignore);
            Check(ground, "chão ao lado da porta do outro");
            StandAt((ground ? hit.point : from) + Vector3.up * 0.1f);
            AndarAPe.ScriptedHeading = GhostBus.rotation * new Vector3(-side, 0f, 0f);
            Next();
        }

        static void StandAt(Vector3 feet)
        {
            System.Type walker = typeof(AndarAPe).Assembly.GetType("PBSLoaderCommonUtils.Partida.Pedestre")!;
            walker.GetMethod("PorNoChao", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, new object[] { feet });
        }

        void ClimbTheSteps()
        {
            _markLocal = AndarAPe.LocalFeet;
            Next();
        }

        void WalkDownTheAisle()
        {
            Check(AndarAPe.LocalFeet.y > _markLocal.y + 0.1f, $"piso sobe da porta ao salão ({_markLocal.y:0.00} -> {AndarAPe.LocalFeet.y:0.00} m)");
            _markLocal = AndarAPe.LocalFeet;
            AndarAPe.ScriptedHeading = -GhostBus.forward;
            Next();
        }

        void CheckAisle()
        {
            AndarAPe.ScriptedHeading = null;
            Vector3 feet = AndarAPe.LocalFeet;
            Check(_markLocal.z - feet.z > 1.5f, $"andou {_markLocal.z - feet.z:0.0} m para o fundo");
            Check(!AndarAPe.DentroDoOnibus, "não confunde com o próprio ônibus");
            WalkerAboard? seen = Ghost!.LastAboard;
            Check(seen != null && seen.OwnerId == GhostPlayer!.Id && Vector3.Distance(LocalVehicleCapture.ToUnity(seen.Local), feet) < SamePlaceMetres,
                $"o dono recebe a posição dentro do ônibus ({seen?.Local.ToString() ?? "nada"}; pés em {feet})");
            (_markLocal, _markWorld) = (feet, AndarAPe.PosicaoPe);
            Ghost.ParkedAt = Game!.LastSent!.Sections.Select(p => p with { Position = p.Position + new System.Numerics.Vector3(GhostClient.DefaultOffsetMetres, 0, 0) }).ToArray();
            Next();
        }

        void DriveGhostBus()
        {
            Vector3 forward = Veiculo.Raiz.forward * BusSpeedMs;
            System.Numerics.Vector3 velocity = LocalVehicleCapture.ToNumerics(forward);
            Ghost!.ParkedAt = Ghost.ParkedAt!.Select(p => p with { Position = p.Position + velocity * Time.deltaTime, Velocity = velocity }).ToArray();
        }

        void CheckCarriedAlong()
        {
            float carried = Vector3.Distance(AndarAPe.PosicaoPe, _markWorld), slipped = Vector3.Distance(AndarAPe.LocalFeet, _markLocal);
            Check(AndarAPe.GuestBus != null && carried > BusSpeedMs * 2f && slipped < 0.3f, $"vai junto com o ônibus ({carried:0.0} m no mapa, {slipped:0.00} m dentro)");
            Transform camera = Camera.main.transform;
            Vector3 eyes = AndarAPe.GuestBus?.ToLocal(camera.position) ?? Vector3.zero;
            Check(Vector3.Distance(eyes, AndarAPe.LocalFeet) < 2f, $"câmera nos olhos de quem está dentro ({eyes})");
            Ghost!.ParkedAt = Ghost.ParkedAt!.Select(p => p with { Velocity = System.Numerics.Vector3.Zero }).ToArray();
            Ghost.DoorsOpen = false;
            Next();
        }

        void LeaveThroughClosedDoors()
        {
            AndarAPe.Alternar();
            Check(AndarAPe.GuestBus == null && AndarAPe.Andando, "a tecla de descer tira do ônibus com as portas fechadas");
            Comandos.Porta(Veiculo.Portas.Todas[0]);
            Ghost!.WalkingAt = LocalVehicleCapture.ToNumerics(Game!.Anchor.ToMap(Veiculo.Raiz.position + Veiculo.Raiz.right * 3f));
            Next();
        }

        void BringGhostInside()
        {
            System.Numerics.Vector3 aisle = Game!.InteriorPublisher.Current!.Paths.SelectMany(p => p).OrderBy(p => p.X * p.X + p.Z * p.Z).First();
            _ghostInside = new WalkerAboard(0, Game.Roster.OwnId!.Value, WalkerFlags.Active, aisle, 180f, 0f);
            Ghost!.AboardAt = _ghostInside;
            Next();
        }

        bool GhostIsInsideOwnBus()
        {
            if (GhostPlayer is not { } ghost || !Game!.Walkers.TryGetAvatarRoot(ghost.Id, out GameObject? figure)) return false;
            Transform front = Game.LocalSections[0];
            Vector3 expected = front.position + front.rotation * LocalVehicleCapture.ToUnity(_ghostInside!.Local);
            return Vector3.Distance(figure!.transform.position, expected) < 0.1f;
        }

        void Observe()
        {
            if (GhostPlayer is not { } ghost || !Game!.Walkers.TryGetAvatarRoot(ghost.Id, out GameObject? figure)) return;
            if (Observer == null)
            {
                Observer = new GameObject("PBSLoaderCommonMultiplayer.TesteCamera");
                Camera camera = Observer.AddComponent<Camera>();
                camera.depth = 100;
                camera.nearClipPlane = 0.05f;
            }
            Vector3 focus = figure!.transform.position + Vector3.up * 1.1f;
            Observer.transform.position = focus + Veiculo.Raiz.forward * 2.5f + Vector3.up * 0.5f;
            Observer.transform.LookAt(focus);
        }

        void ReturnToGhostBus()
        {
            UnityEngine.Object.Destroy(Observer);
            Observer = null;
            Ghost!.AboardAt = null;
            Ghost.WalkingAt = null;
            Ghost.DoorsOpen = true;
            Next();
        }

        void GhostQuits()
        {
            AndarAPe.ScriptedHeading = null;
            _markWorld = AndarAPe.PosicaoPe;
            LeaveRoom();
            Next();
        }

        void CheckLeftOnTheGround()
        {
            Check(AndarAPe.Andando && Vector3.Distance(AndarAPe.PosicaoPe, _markWorld) < 3f, $"ficou no chão, a {Vector3.Distance(AndarAPe.PosicaoPe, _markWorld):0.0} m de onde estava");
            Finish();
        }

        protected override void BeforeQuit()
        {
            AndarAPe.ScriptedHeading = null;
            base.BeforeQuit();
        }
    }
}
