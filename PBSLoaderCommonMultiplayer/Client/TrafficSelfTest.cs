using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PBSLoaderCommonMultiplayer.Protocol.Content;
using PBSLoaderCommonMultiplayer.Protocol.Host;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Sync;
using PBSLoaderCommonMultiplayer.Protocol.Traffic;
using PBSLoaderCommonMultiplayer.Protocol.Visual;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;
using Numerics = System.Numerics;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Autoteste do tráfego na sala P2P (<c>--pbsloadercommonmultiplayer-teste-trafego=nível;mapa;ônibus</c>, com partes dos
    /// nomes): abre a tela de criar sala, cria a sala com conteúdo local, põe um <see cref="GhostClient"/> parado na frente
    /// dos carros, de comprido e atravessado, e depois o ônibus do jogador. Mede se algum carro entra na área do ônibus.
    /// Com o nível <c>Off</c>, os carros são os do próprio jogo, e há uma volta com a parada desligada para comparar.
    /// Grava <c>teste_trafego.txt</c> e capturas <c>mp_trafego_*.png</c> e fecha o jogo.
    /// </summary>
    internal sealed class TrafficSelfTest : SelfTestBase
    {
        const int BeginStep = 9;
        const int RoomPort = 27999;
        const float AheadMetres = 35f;
        const float MovingMs = 3f;
        const float StoppedMs = 0.3f;
        const float MaxStopGapMetres = VehicleAvoidance.StopGapMetres + 2.5f;
        const double OwnBusSettleSeconds = 1;
        const double WatchSeconds = 30;
        const float FarAwayMetres = 3000f;
        const float ClearAfterMetres = 55f;
        const int MaxAttempts = 3;

        readonly record struct CarSample(int Id, Numerics.Vector3 Position, Numerics.Vector3 Forward, float SpeedMs, bool IsBus);

        readonly RoomTrafficLevel _level;
        readonly string _mapFilter;
        readonly string _busFilter;
        readonly Queue<(string Name, Action Begin)> _trials = new();
        readonly HashSet<int> _insideAtStart = new();
        readonly HashSet<int> _entered = new();
        readonly List<float> _frameMs = new();
        Task<MapTrafficGraph>? _lanes;
        Action? _begin;
        int _attempt;
        GhostClient? _ghost;
        GameObject? _observer;
        string _trial = "";
        FootprintBox _obstacle;
        int _targetCar;
        bool _expectStop = true;
        bool _captured;
        bool _ownBusSettled;
        double _stoppedSince;
        float _closestGap;

        internal TrafficSelfTest(MultiplayerFlow flow, string argument) : base(flow, argument, "teste_trafego.txt", "mp_trafego_")
        {
            string[] parts = argument.Split(';');
            _level = Enum.TryParse(parts[0], ignoreCase: true, out RoomTrafficLevel level) && Enum.IsDefined(level)
                ? level
                : throw new ArgumentException($"nível '{parts[0]}' desconhecido; use {string.Join(", ", Enum.GetNames<RoomTrafficLevel>())}");
            _mapFilter = parts.Length > 1 ? parts[1] : "";
            _busFilter = parts.Length > 2 ? parts[2] : "";
        }

        SessionClient? Game => Flow.Join.Game;

        bool Synced => _level != RoomTrafficLevel.Off;

        protected override void RunStep(int step)
        {
            _ghost?.Tick(JoinFlow.NowMs, Game?.LastSent);
            if (_ghost != null && Game?.LastSent == null)
            {
                Check(false, "sessão mantida durante o teste: " + Flow.Join.LastMessage);
                Finish();
                return;
            }
            switch (step)
            {
                case 0: Flow.PrivateRooms.OpenCreateRoom(); Next(); break;
                case 1: WaitFor(() => Flow.PrivateRooms.CreateRoom.Aberta && StepSeconds > 3, 20, "tela de criar sala aberta", OpenLine, "mp_trafego_tela"); break;
                case 2: WaitFor(() => LineScreen() != null && Settled(), 60, "tela de linha aberta", Enter, null); break;
                case 3: WaitFor(() => Flow.Join.Joined, 15, "sala criada", Next, null); break;
                case 4: WaitFor(() => Sdk.Fase == Fase.Dirigindo && StepSeconds > 5, 400, "mapa e ônibus carregados", Next, null); break;
                case 5: WaitFor(() => Game is { AnnouncedSections: > 0, SnapshotsSent: > 10 }, 30, "ônibus anunciado", StartGhost, null); break;
                case 6: WaitFor(() => _ghost!.Joined && Game?.LocalVisualOffer != null && Game.LocalLayout != null, 90, "segundo jogador entrou na sala", ShareGhostBus, null); break;
                case 7: WaitFor(() => GhostBusShown() && _lanes!.IsCompleted, 90, "ônibus do segundo jogador com o modelo na tela", Next, null); break;
                case 8: WaitFor(() => Cars().Any(c => c.SpeedMs > MovingMs) && Game!.Traffic.ReplacesNativeTraffic == Synced && (!Synced || _ghost!.LastTraffic is { Vehicles.Count: > 0 }), 90, "carros andando em volta, com lote para os dois", DescribeTraffic, null); break;
                case BeginStep: BeginTrial(); break;
                case BeginStep + 1: Watch(); break;
                case BeginStep + 2: WaitFor(() => StepSeconds > 6, 10, "via liberada", CheckReleased, null); break;
            }
        }

        static Il2Cpp.cenaEscolhaLinha? LineScreen() => UnityEngine.Object.FindObjectOfType<Il2Cpp.cenaEscolhaLinha>();

        void OpenLine()
        {
            Flow.PrivateRooms.CreateRoom.Fechar();
            LocalMapInfo? map = LocalModCatalog.ScanMaps(Caminhos.ModsDeMapas).FirstOrDefault(m => m.Name.Contains(_mapFilter, StringComparison.OrdinalIgnoreCase));
            LocalBusInfo? bus = LocalModCatalog.ScanBuses(Caminhos.ModsDeOnibus).FirstOrDefault(b => b.Id.Contains(_busFilter, StringComparison.OrdinalIgnoreCase));
            if (!Check(map != null && bus != null, $"mapa '{map?.Name}' e ônibus '{bus?.Id}'")) { Finish(); return; }
            var target = new PrivateRoomTarget(IsHost: true, new PrivateRoomConfig("Teste de tráfego", map!.Name, Traffic: _level), RoomPort,
                GuestEndPoint: null, ExpectedPublicKey: null, Password: null, DisplayName: "Teste de tráfego", MapsFolder: map.MapsFolder);
            _lanes = Task.Run(() => MapTrafficLoader.Load(map.MapsFolder, map.Name));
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

        void StartGhost()
        {
            PrivateRoomHost host = Flow.Join.ActiveHost!;
            VehicleChoice vehicle = GameRedirect.Selection!.Vehicle with { SectionCount = (byte)Game!.AnnouncedSections };
            _ghost = new GhostClient(host.LoopbackEndPoint, CatalogDigest.CreatePrivateRoomDigest(), host.PublicKey, vehicle, JoinFlow.NowMs);
            Next();
        }

        void ShareGhostBus()
        {
            _ghost!.AnnounceLayout(Game!.LocalLayout!);
            _ghost.AnnounceVisual(Game.LocalVisualOffer!);
            Next();
        }

        bool GhostBusShown() =>
            Game!.Roster.Players.FirstOrDefault(p => p.Name == GhostClient.PlayerName) is { } ghost
            && Game.Puppets.TryGet(ghost.Id, out RemotePuppet puppet) && puppet.ActiveDisplay == DisplayLod.Lod0;

        void DescribeTraffic()
        {
            List<CarSample> cars = Cars();
            Note($"nível {_level}; {cars.Count} carro(s) na tela, {cars.Count(c => c.SpeedMs > MovingMs)} andando; seções do ônibus: {Game!.AnnouncedSections}; "
                + $"ônibus: {GameRedirect.Selection?.Vehicle.VehicleId}; caminho nativo: {Il2Cpp.MEPAI_Traffic_System_Controller.tipoSpline}");
            if (Synced) CheckSameCarsForBoth();
            else
            {
                _trials.Enqueue(("sem_parada", () => { Game!.NativeTraffic!.Paused = true; _expectStop = false; PlaceGhost(across: false); }));
                _trials.Enqueue(("comprido", () => { Game!.NativeTraffic!.Paused = false; _expectStop = true; PlaceGhost(across: false); }));
            }
            if (Synced) _trials.Enqueue(("comprido", () => PlaceGhost(across: false)));
            _trials.Enqueue(("atravessado", () => PlaceGhost(across: true)));
            _trials.Enqueue(("onibus_do_jogador", PlaceOwnBus));
            Next();
        }

        void CheckSameCarsForBoth()
        {
            Note($"lote do segundo jogador: {_ghost!.LastTraffic?.Vehicles.Count.ToString() ?? "nenhum"}");
            Dictionary<int, CarSample> host = Cars().ToDictionary(c => c.Id);
            IReadOnlyList<TrafficVehicleState> guest = _ghost!.LastTraffic?.Vehicles ?? Array.Empty<TrafficVehicleState>();
            int shared = guest.Count(v => host.TryGetValue(v.Id, out CarSample c) && FlatDistance(c.Position, v.Position) < 6f);
            Check(guest.Count > 0 && shared >= guest.Count * 0.8, $"os dois jogadores veem os mesmos carros ({shared} de {guest.Count} no mesmo lugar)");
        }

        List<CarSample> Cars() => Synced ? SyncedCars() : NativeCars();

        List<CarSample> SyncedCars() =>
            Game!.Traffic.Shown.Select(c => Sample(c.Id, c.Root.transform, c.SpeedMs, c.IsBus)).ToList();

        List<CarSample> NativeCars()
        {
            var cars = new List<CarSample>();
            foreach (Il2Cpp.NovoAI_SegueWaypoint car in UnityEngine.Object.FindObjectsOfType<Il2Cpp.NovoAI_SegueWaypoint>())
                if (car.gameObject.activeInHierarchy && !car.hasCrashed) cars.Add(Sample(car.GetInstanceID(), car.transform, car.currentSpeed, car.esseEhUmBusao));
            return cars;
        }

        CarSample Sample(int id, Transform car, float speedMs, bool isBus)
        {
            Vector3 forward = car.forward;
            return new CarSample(id, LocalVehicleCapture.ToNumerics(Game!.Anchor.ToMap(car.position)),
                Numerics.Vector3.Normalize(new Numerics.Vector3(forward.x, 0f, forward.z)), speedMs, isBus);
        }

        static float FlatDistance(Numerics.Vector3 a, Numerics.Vector3 b) => new Numerics.Vector2(a.X - b.X, a.Z - b.Z).Length();

        void BeginTrial()
        {
            if (_trials.Count == 0 && _begin == null)
            {
                ReportFrames();
                Finish();
                return;
            }
            if (!Cars().Any(c => SpotAhead(c) != null))
            {
                WaitFor(() => false, 90, "carro num trecho reto da faixa para a próxima volta", Next, null);
                return;
            }
            if (_begin == null)
            {
                (_trial, _begin) = _trials.Dequeue();
                _attempt = 0;
            }
            _attempt++;
            _captured = false;
            _ownBusSettled = false;
            _stoppedSince = 0;
            _closestGap = float.MaxValue;
            _entered.Clear();
            _begin();
            RememberCarsInside();
            Next();
        }

        void RememberCarsInside()
        {
            _insideAtStart.Clear();
            foreach (CarSample car in Cars())
                if (IsInside(car)) _insideAtStart.Add(car.Id);
        }

        // Ponto da faixa do mapa à frente do carro, com a faixa reta do carro até depois do ônibus; null se não houver.
        (Numerics.Vector3 Position, float Yaw)? SpotAhead(CarSample car)
        {
            if (car.SpeedMs <= MovingMs) return null;
            foreach (TrafficLane lane in _lanes!.Result.Lanes)
            {
                if (DistanceOnLane(lane, car) is not { } distance) continue;
                if (!lane.Loop && distance + ClearAfterMetres > lane.TotalLength) continue;
                (Numerics.Vector3 position, float yaw, Numerics.Vector3 forward, _, _) = lane.Sample(distance + AheadMetres);
                (_, _, Numerics.Vector3 after, _, _) = lane.Sample(distance + ClearAfterMetres);
                if (Numerics.Vector3.Dot(forward, car.Forward) < 0.9995f || Numerics.Vector3.Dot(after, car.Forward) < 0.9995f) continue;
                Numerics.Vector3 straight = car.Position + car.Forward * AheadMetres;
                if (FlatDistance(position, straight) < 1.2f) return (position, yaw * MathF.PI / 180f);
            }
            return null;
        }

        static float? DistanceOnLane(TrafficLane lane, CarSample car)
        {
            for (int i = 1; i < lane.Points.Count; i++)
            {
                LanePoint from = lane.Points[i - 1], to = lane.Points[i];
                Numerics.Vector3 segment = to.Position - from.Position;
                float t = Math.Clamp(Numerics.Vector3.Dot(car.Position - from.Position, segment) / Math.Max(0.01f, segment.LengthSquared()), 0f, 1f);
                if (FlatDistance(car.Position, from.Position + segment * t) < 1f && Numerics.Vector3.Dot(segment, car.Forward) > 0f)
                    return from.Distance + (to.Distance - from.Distance) * t;
            }
            return null;
        }

        // O carro mais perto do ônibus do jogador, onde o jogo mantém o tráfego, de preferência com o ponto livre.
        (Numerics.Vector3 Position, float Yaw) ChooseSpot()
        {
            List<CarSample> cars = Cars();
            Numerics.Vector3 own = Game!.LastSent!.Sections[0].Position;
            CarSample chosen = cars.Where(c => SpotAhead(c) != null)
                .OrderBy(c => cars.Any(o => o.Id != c.Id && FlatDistance(o.Position, SpotAhead(c)!.Value.Position) < 14f) ? 1 : 0)
                .ThenBy(c => FlatDistance(c.Position, own))
                .First();
            _targetCar = chosen.Id;
            return SpotAhead(chosen)!.Value;
        }

        void PlaceGhost(bool across)
        {
            (Numerics.Vector3 spot, float laneYaw) = ChooseSpot();
            Numerics.Quaternion rotation = Numerics.Quaternion.CreateFromAxisAngle(Numerics.Vector3.UnitY, laneYaw + (across ? MathF.PI / 2f : 0f));
            Numerics.Vector3 along = Numerics.Vector3.Transform(Numerics.Vector3.UnitZ, rotation);
            Numerics.Vector3 pivot = spot - CenterFromPivot(rotation);
            _ghost!.ParkedAt = Enumerable.Range(0, Game!.AnnouncedSections)
                .Select(s => new SectionPose(pivot + along * (9f * s), rotation, Numerics.Vector3.Zero)).ToArray();
            _obstacle = FirstBox(_ghost.ParkedAt, Game.LocalLayout);
        }

        // O pivô do ônibus nem sempre fica no meio dele.
        Numerics.Vector3 CenterFromPivot(Numerics.Quaternion rotation) =>
            FirstBox(new[] { new SectionPose(Numerics.Vector3.Zero, rotation, Numerics.Vector3.Zero) }, Game!.LocalLayout).Center;

        void PlaceOwnBus()
        {
            _ghost!.ParkedAt = _ghost.ParkedAt!.Select(p => p with { Position = p.Position + Numerics.Vector3.UnitX * FarAwayMetres }).ToArray();
            (Numerics.Vector3 spot, float laneYaw) = ChooseSpot();
            Numerics.Vector3 offset = CenterFromPivot(Numerics.Quaternion.CreateFromAxisAngle(Numerics.Vector3.UnitY, laneYaw));
            Transform root = Game!.LocalSections[0];
            Quaternion turn = Quaternion.Euler(0f, laneYaw * Mathf.Rad2Deg - root.eulerAngles.y, 0f);
            Vector3 pivot = root.position;
            Vector3 destination = Game.Anchor.ToWorld(new Vector3(spot.X - offset.X, spot.Y + 0.6f, spot.Z - offset.Z));
            foreach (Rigidbody body in Veiculo.Raiz.GetComponentsInChildren<Rigidbody>())
            {
                body.position = destination + turn * (body.position - pivot);
                body.rotation = turn * body.rotation;
                if (body.isKinematic) continue;
                body.velocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }

        static FootprintBox FirstBox(IReadOnlyList<SectionPose> sections, VehicleLayout? layout)
        {
            var boxes = new List<FootprintBox>();
            VehicleFootprint.AddTo(sections, layout, boxes);
            return boxes[0];
        }

        bool OwnBusTrial => _trial == "onibus_do_jogador";

        void Watch()
        {
            _frameMs.Add(Time.unscaledDeltaTime * 1000f);
            if (OwnBusTrial && !FollowOwnBus()) return;
            Observe();
            List<CarSample> cars = Cars();
            foreach (CarSample car in cars)
            {
                if (!IsInside(car)) _insideAtStart.Remove(car.Id);
                else if (!_insideAtStart.Contains(car.Id)) _entered.Add(car.Id);
            }
            CarSample? stopped = cars.Where(c => c.SpeedMs < StoppedMs && GapTo(c) is > 0f and < MaxStopGapMetres).OrderBy(GapTo).Cast<CarSample?>().FirstOrDefault();
            if (stopped is not { } waiting) _stoppedSince = 0;
            else
            {
                _closestGap = Math.Min(_closestGap, GapTo(waiting));
                if (_stoppedSince == 0) _stoppedSince = StepSeconds;
                if (!_captured && StepSeconds - _stoppedSince > 1.5) Capture();
            }
            bool heldLongEnough = _stoppedSince > 0 && StepSeconds - _stoppedSince > 4;
            if (!heldLongEnough && StepSeconds < WatchSeconds) return;
            if (!_captured) Capture();
            EndTrial(heldLongEnough);
        }

        bool FollowOwnBus()
        {
            if (StepSeconds <= OwnBusSettleSeconds) return false;
            _obstacle = FirstBox(Game!.LastSent!.Sections, Game.LocalLayout);
            if (!_ownBusSettled) RememberCarsInside();
            _ownBusSettled = true;
            return true;
        }

        void EndTrial(bool held)
        {
            // Ninguém passou pelo ponto: o carro escolhido virou antes de chegar ao ônibus.
            bool missed = !held && _entered.Count == 0 && _attempt < MaxAttempts;
            if (!missed) _begin = null;
            string measured = $"{_trial}: {(held ? $"carro parado a {_closestGap:F1} m" : "nenhum carro parado atrás")}, {_entered.Count} carro(s) dentro da área em {StepSeconds:F0} s";
            NoteCarsAround();
            if (missed) Note($"{_trial}: tentativa {_attempt} sem carro no caminho, repetindo");
            else if (_expectStop) Check(held && _entered.Count == 0, measured);
            else Note("comparação " + measured);
            if (_ghost!.ParkedAt is { } parked)
                _ghost.ParkedAt = parked.Select(p => p with { Position = p.Position + Numerics.Vector3.UnitX * FarAwayMetres }).ToArray();
            Next();
        }

        void NoteCarsAround()
        {
            foreach (CarSample car in Cars().OrderBy(c => FlatDistance(c.Position, _obstacle.Center)).Take(5))
            {
                Numerics.Vector3 toBus = _obstacle.Center - car.Position;
                float ahead = toBus.X * car.Forward.X + toBus.Z * car.Forward.Z, side = toBus.X * car.Forward.Z - toBus.Z * car.Forward.X;
                Note($"    {(car.Id == _targetCar ? "alvo" : "carro")} {car.Id}{(car.IsBus ? " (ônibus)" : "")}: {car.SpeedMs * 3.6f:F0} km/h, ônibus {ahead:F1} m à frente e {side:F1} m ao lado, mapa {car.Position.X:F0},{car.Position.Z:F0}");
            }
            Note($"    ônibus parado em {_obstacle.Center.X:F0},{_obstacle.Center.Z:F0}, meia medida {_obstacle.HalfLength:F1} x {_obstacle.HalfWidth:F2}; ônibus do jogador em {Game!.LastSent!.Sections[0].Position.X:F0},{Game.LastSent.Sections[0].Position.Z:F0}");
        }

        void CheckReleased()
        {
            CarSample? car = Cars().Where(c => c.Id == _targetCar).Cast<CarSample?>().FirstOrDefault();
            Note($"{_trial}: carro escolhido depois de liberar a via: {(car is { } c ? $"{c.SpeedMs * 3.6f:F0} km/h" : "saiu do raio")}");
            GoTo(BeginStep);
        }

        void Capture()
        {
            _captured = true;
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(Folder, $"mp_trafego_{_trial}.png"));
        }

        float HalfLength(CarSample car) => car.IsBus ? VehicleAvoidance.BusHalfLength : VehicleAvoidance.CarHalfLength;

        bool IsInside(CarSample car)
        {
            for (float along = -HalfLength(car); along <= HalfLength(car); along += 0.4f)
                if (_obstacle.Covers(car.Position + car.Forward * along, 0f)) return true;
            return false;
        }

        float GapTo(CarSample car)
        {
            for (float gap = 0f; gap < 20f; gap += 0.1f)
                if (_obstacle.Covers(car.Position + car.Forward * (HalfLength(car) + gap), 0f)) return gap;
            return float.MaxValue;
        }

        void Observe()
        {
            if (_observer == null)
            {
                _observer = new GameObject("PBSLoaderCommonMultiplayer.TesteCamera");
                Camera camera = _observer.AddComponent<Camera>();
                camera.depth = 100;
                camera.nearClipPlane = 0.3f;
                camera.farClipPlane = 1500f;
            }
            Vector3 focus = Game!.Anchor.ToWorld(new Vector3(_obstacle.Center.X, _obstacle.Center.Y + 1f, _obstacle.Center.Z));
            Quaternion heading = Quaternion.LookRotation(new Vector3(_obstacle.Forward.X, 0f, _obstacle.Forward.Z));
            _observer.transform.position = focus + heading * (_trial == "atravessado" ? new Vector3(-20f, 14f, -14f) : new Vector3(-14f, 14f, -22f));
            _observer.transform.LookAt(focus);
        }

        void ReportFrames()
        {
            if (_frameMs.Count == 0) return;
            _frameMs.Sort();
            Note($"quadros durante as voltas: média {_frameMs.Average():F1} ms, p99 {_frameMs[(int)(_frameMs.Count * 0.99f)]:F1} ms, pior {_frameMs[^1]:F1} ms");
        }

        protected override void BeforeQuit()
        {
            if (_observer != null && !_observer.WasCollected) UnityEngine.Object.Destroy(_observer);
            _ghost?.Dispose();
            _ghost = null;
            Flow.Join.Leave(null);
        }
    }
}
