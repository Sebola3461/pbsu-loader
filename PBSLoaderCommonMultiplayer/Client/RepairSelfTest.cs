using System;
using System.Linq;
using System.Reflection;
using MelonLoader;
using PBSLoaderCommonMultiplayer.Protocol.Host;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Autoteste do conserto entre jogadores (<c>--pbsloadercommonmultiplayer-teste-conserto=mapa;ônibus</c>, com partes dos
    /// nomes; precisa do mod de falhas): troca uma roda e o câmbio do ônibus do segundo jogador, por fora e por dentro, e depois
    /// deixa o segundo jogador consertar o ônibus local. Grava <c>teste_conserto.txt</c> e capturas <c>mp_conserto_*.png</c> e
    /// fecha o jogo. O histórico de serviços do ônibus fica com as trocas do teste.
    /// </summary>
    internal sealed class RepairSelfTest : RoomSelfTest
    {
        const byte Wheel = 1, Gearbox = 5;
        const float FlatTyreBar = 2.2f, GoodTyreBar = 8f;
        const float WorkTimeMultiplier = 0.3f;

        MechanicProbe? _probe;
        bool? _acceptedBefore;

        internal RepairSelfTest(MultiplayerFlow flow, string argument)
            : base(flow, argument, "teste_conserto.txt", "mp_conserto_", RoomTrafficLevel.Off, argument)
        {
        }

        protected override FailureRules? Failures => new(1, true, Frequency: 1, Allowed: 0xFF, RepairTimePercent: 100);

        MechanicProbe Mechanic => _probe ??= new MechanicProbe();

        static MelonPreferences_Entry<bool> AcceptsMechanic => MelonPreferences.GetEntry<bool>(MechanicProbe.ModName, "AcceptsMechanic");

        BusSheet? Own => Game!.Workshops.Current;

        GuestWorkshop? Guest => BusWorkshop.Guests.FirstOrDefault();

        protected override void RunRoomStep(int step)
        {
            switch (step - FirstRoomStep)
            {
                case 0: WaitFor(() => Own != null && Game!.InteriorPublisher.Current != null, 25, "ficha do ônibus enviada", ParkOwnBus, null); break;
                case 1: WaitFor(() => Own!.IsSecured && StepSeconds > 1, 12, "ficha diz que o ônibus está pronto para o conserto", BreakGhostBus, null); break;
                case 2: WaitFor(() => Guest != null && StepSeconds > 2, 15, "oficina do outro jogador publicada", GoToTheWheel, null); break;
                case 3: WaitFor(() => Mechanic.IsOpenOn(GhostPuppet!.Root!) && StepSeconds > 1.5, 5, "visão do mecânico aberta no ônibus do outro", StartOnTheWheel, "mp_conserto_visao"); break;
                case 4: WaitFor(() => StepSeconds > 4.4, 6, "troca da roda em andamento", Next, "mp_conserto_roda"); break;
                case 5: WaitFor(() => Ghost!.LastRepair != null, 30, "o dono recebeu o conserto da roda", CheckWheelRepair, null); break;
                case 6: WaitFor(() => Guest!.Sheet is { HasFault: false, LeakLoudness: 0f } && StepSeconds > 1, 5, "ficha nova do dono recebida", GoToTheGearbox, null); break;
                case 7: WaitFor(() => Mechanic.IsOpenOn(GhostPuppet!.Root!) && StepSeconds > 1, 5, "visão do mecânico aberta dentro do ônibus do outro", StartOnTheGearbox, "mp_conserto_dentro"); break;
                case 8: WaitFor(() => StepSeconds > 3.2, 6, "troca do câmbio em andamento", Next, "mp_conserto_cambio"); break;
                case 9: WaitFor(() => Ghost!.LastRepair?.Kind == Gearbox, 30, "o dono recebeu o conserto do câmbio, feito por dentro", GhostStopsAccepting, null); break;
                case 10: WaitFor(() => !Mechanic.IsOpen, 5, "dono que deixa de aceitar fecha a visão do mecânico", BreakOwnBus, null); break;
                case 11: WaitFor(() => Own!.HasFault && StepSeconds > 2, 6, "luz de manutenção na ficha enviada", AskWithoutPermission, null); break;
                case 12: WaitFor(() => Ghost!.LastRepairAnswer != null, 5, "resposta ao pedido sem permissão", AcceptMechanics, null); break;
                case 13: WaitFor(() => Own!.AcceptsMechanic && StepSeconds > 1.5, 5, "\"Aceitar mecânico\" vai na ficha", AskForTheWheel, null); break;
                case 14: WaitFor(() => Ghost!.LastRepairAnswer != null, 5, "resposta ao conserto aceito", CheckOwnRepair, null); break;
                case 15: WaitFor(() => !Own!.HasFault, 5, "luz apagada na ficha depois do conserto", BreakWithEngineRunning, null); break;
                case 16: WaitFor(() => Own is { HasFault: true, IsSecured: false } && StepSeconds > 6, 15, "motor ligado de novo", AskForTheWheel, null); break;
                case 17: WaitFor(() => Ghost!.LastRepairAnswer != null, 5, "resposta com o motor ligado", CheckRefusedWithEngineRunning, null); break;
            }
        }

        void ParkOwnBus()
        {
            _acceptedBefore = AcceptsMechanic.Value;
            AcceptsMechanic.Value = false;
            Note($"ficha: {Own!.Parts.Count} peça(s), {Own.Encode().Length} bytes, carroceria {Own.BodyMin} a {Own.BodyMax}");
            Comandos.Motor(false);
            if (!Veiculo.Pedais.FreioDeMaoPuxado) Comandos.FreioDeMao();
            Next();
        }

        void BreakGhostBus()
        {
            Ghost!.AnnounceInterior(Game!.InteriorPublisher.Current!);
            Ghost.DoorsOpen = true;
            Ghost.AnnounceSheet(SheetOfGhost(BusSheetFlags.AcceptsMechanic | BusSheetFlags.HasFault | BusSheetFlags.IsSecured, leak: 0.8f, FlatTyreBar));
            Check(AndarAPe.Descer(), "jogador a pé");
            Next();
        }

        BusSheet SheetOfGhost(BusSheetFlags flags, float leak, float tyreBar) => Own! with
        {
            Flags = flags,
            LeakLoudness = leak,
            Parts = Own.Parts.Select(p => p.Kind == Wheel && p.Index == 0 ? p with { Reading = tyreBar } : p).ToArray(),
        };

        static Vector3 Center(BusSheet sheet, byte kind) => LocalVehicleCapture.ToUnity(sheet.Find(kind, 0)!.Value.Center);

        void GoToTheWheel()
        {
            Transform bus = GhostPuppet!.Root!;
            Vector3 wheel = Center(Own!, Wheel), feet = wheel + new Vector3(Mathf.Sign(wheel.x) * 1.5f, 0.5f, 0f);
            bool ground = Physics.Raycast(bus.TransformPoint(feet), Vector3.down, out RaycastHit hit, 5f, ~0, QueryTriggerInteraction.Ignore);
            Check(ground, "chão ao lado da roda do outro");
            AndarAPe.Stand(null, hit.point + Vector3.up * 0.05f, bus.TransformPoint(wheel));
            Mechanic.Toggle();
            Next();
        }

        void StartOnTheWheel()
        {
            Check(Mechanic.IsHissing(GhostPuppet!.Root!), "vazamento de ar do outro ônibus se ouve a pé");
            Note($"mirando em {Mechanic.Aimed}");
            Mechanic.Work(WorkTimeMultiplier);
            Next();
        }

        void CheckWheelRepair()
        {
            Mechanic.Rest();
            Check(Ghost!.LastRepair == new RepairPart(Game!.Roster.OwnId!.Value, GhostPlayer!.Id, Wheel, 0), $"o pedido diz quem consertou e qual peça ({Ghost.LastRepair})");
            Ghost.AnnounceSheet(SheetOfGhost(BusSheetFlags.AcceptsMechanic | BusSheetFlags.IsSecured, leak: 0f, GoodTyreBar));
            Next();
        }

        void GoToTheGearbox()
        {
            Check(!Mechanic.IsHissing(GhostPuppet!.Root!), "o chiado para quando o dono avisa que acabou");
            Mechanic.Toggle();
            Vector3 gearbox = Center(Own!, Gearbox);
            float towardsMiddle = gearbox.z > (Own!.BodyMin.Z + Own.BodyMax.Z) / 2f ? -1f : 1f;
            System.Numerics.Vector3 aisle = Game!.InteriorPublisher.Current!.Paths.SelectMany(p => p)
                .OrderBy(p => Mathf.Abs(p.X - gearbox.x) + Mathf.Abs(p.Z - (gearbox.z + towardsMiddle * 1.3f))).First();
            WalkableBus? bus = GuestBus();
            Check(bus != null, "ônibus do outro aberto para quem está a pé");
            AndarAPe.Stand(bus, new Vector3(aisle.X, Mathf.Max(aisle.Y, gearbox.y), aisle.Z), gearbox);
            Mechanic.Toggle();
            Next();
        }

        WalkableBus? GuestBus() => Game!.GuestBuses.BusOf(GhostPlayer!.Id);

        void StartOnTheGearbox()
        {
            Check(AndarAPe.GuestBus != null, "mecânico dentro do ônibus do outro");
            Guest!.Answered += (kind, index, verdict) => Note($"resposta para a peça {kind} {index}: {verdict}");
            Note($"mirando em {Mechanic.Aimed}");
            Mechanic.Work(WorkTimeMultiplier);
            Next();
        }

        void GhostStopsAccepting()
        {
            Mechanic.Rest();
            Ghost!.AnnounceSheet(SheetOfGhost(BusSheetFlags.IsSecured, leak: 0f, GoodTyreBar));
            Next();
        }

        void BreakOwnBus()
        {
            Mechanic.Break(Wheel);
            Vector3 wheel = Center(Own!, Wheel);
            Transform front = Game!.LocalSections[0];
            Vector3 beside = front.position + front.rotation * (wheel + new Vector3(Mathf.Sign(wheel.x) * 1.5f, -0.4f, 0f));
            Ghost!.WalkingAt = LocalVehicleCapture.ToNumerics(Game.Anchor.ToMap(beside));
            Next();
        }

        void AskWithoutPermission()
        {
            Ghost!.RequestRepair(Game!.Roster.OwnId!.Value, Wheel, 0);
            Next();
        }

        void AcceptMechanics()
        {
            Check(Ghost!.LastRepairAnswer!.Outcome == RepairOutcome.NotAccepted && Own!.HasFault, "com \"Aceitar mecânico\" desligado ninguém conserta");
            AcceptsMechanic.Value = true;
            Next();
        }

        void AskForTheWheel()
        {
            Ghost!.RequestRepair(Game!.Roster.OwnId!.Value, Wheel, 0);
            Next();
        }

        void CheckOwnRepair()
        {
            Check(Ghost!.LastRepairAnswer!.Outcome == RepairOutcome.Done, $"outro jogador consertou a roda do ônibus local ({Ghost.LastRepairAnswer.Outcome})");
            Next();
        }

        void BreakWithEngineRunning()
        {
            Check(AndarAPe.Subir(forcar: true), "de volta ao banco");
            Comandos.Motor(true);
            Mechanic.Break(Wheel);
            Next();
        }

        void CheckRefusedWithEngineRunning()
        {
            Check(Ghost!.LastRepairAnswer!.Outcome == RepairOutcome.NotSecured && Own!.HasFault, $"com o motor ligado a roda não é trocada ({Ghost.LastRepairAnswer.Outcome})");
            Finish();
        }

        protected override void BeforeQuit()
        {
            _probe?.Rest();
            if (_acceptedBefore is bool accepted) AcceptsMechanic.Value = accepted;
            base.BeforeQuit();
        }

        /// <summary>O mod de falhas não é dependência do Multiplayer, então o teste chega à visão do mecânico por reflexão.</summary>
        sealed class MechanicProbe
        {
            internal const string ModName = "PBSLoaderCommonFailuresSimulation";
            const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            readonly object _view, _session, _bench;
            double _lastProgress;

            internal MechanicProbe()
            {
                MelonBase mod = MelonBase.RegisteredMelons.FirstOrDefault(m => m.Info.Name == ModName) ?? throw new InvalidOperationException($"o teste precisa do {ModName}");
                (_view, _session) = (Field(mod, "_mechanic"), Field(mod, "_session"));
                _bench = Field(_view, "_bench");
            }

            static object Field(object owner, string name) => owner.GetType().GetField(name, Any)!.GetValue(owner)!;

            static object? Read(object owner, string name) => owner.GetType().GetProperty(name, Any)!.GetValue(owner);

            internal bool IsOpen => (bool)Read(_view, "IsOpen")!;

            internal object? Aimed => Read(_view, "Aimed");

            internal bool IsOpenOn(Transform root) => IsOpen && (Transform)Read(Read(_view, "Bus")!, "Root")! == root;

            internal bool IsHissing(Transform root) => (bool)_view.GetType().GetMethod("LeakPlaying", Any)!.Invoke(_view, new object[] { root })!;

            internal void Toggle() => _view.GetType().GetMethod("Toggle", Any)!.Invoke(_view, null);

            internal void Work(float timeMultiplier) => Hold(timeMultiplier, HoldUntilTheStepEnds);

            internal void Rest() => Hold(1, () => AndarAPe.InteractHeld);

            void Hold(double timeMultiplier, Func<bool> key)
            {
                _view.GetType().GetProperty("TimeMultiplier", Any)!.SetValue(_view, timeMultiplier);
                _view.GetType().GetProperty("HoldingKey", Any)!.SetValue(_view, key);
            }

            // A bancada só começa o passo seguinte depois que a tecla é solta.
            bool HoldUntilTheStepEnds()
            {
                double progress = (double)Read(_bench, "Progress")!;
                bool ended = progress < _lastProgress;
                _lastProgress = ended ? 0 : progress;
                return !ended;
            }

            internal void Break(byte partKind)
            {
                MethodInfo force = _session.GetType().GetMethod("Force", Any)!;
                force.Invoke(_session, new object?[] { Enum.ToObject(force.GetParameters()[0].ParameterType, partKind), 0 });
            }
        }
    }
}
