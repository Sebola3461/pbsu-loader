using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MelonLoader;
using MelonLoader.Utils;
using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonFailuresSimulation.Mechanic;
using PBSLoaderCommonInterface;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Simulacao;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation
{
    /// <summary>
    /// Teste no jogo (--pbsloadercommonfailuressimulation-autoteste, junto com --pbsloadercommoninterface-partida): provoca
    /// cada falha, confere o efeito, conserta, confere a volta ao normal e fecha o jogo. Com =parte,parte roda só essas
    /// (os nomes estão em <see cref="Parts"/>). O resultado fica em UserData/PBSLoaderCommonFailuresSimulation/autoteste.txt.
    /// </summary>
    internal sealed class FailureSelfTest
    {
        const string Flag = "--pbsloadercommonfailuressimulation-autoteste";
        const string Owner = PBSLoaderCommonFailuresSimulationMod.ModName + ".Teste";
        const float DriveSeconds = 6f, StopSeconds = 4f, DriveThrottle = 0.5f, ClutchSeconds = 1f, WorkTimeMultiplier = 0.2f, WorkingMetres = 1.3f;

        readonly FailureSession _session;
        readonly FailureSettings _settings;
        readonly MechanicView _mechanic;
        readonly string _folder = Path.Combine(MelonEnvironment.UserDataDirectory, PBSLoaderCommonFailuresSimulationMod.ModName);
        readonly StringBuilder _report = new();
        int _failed;
        float _drivenMeters, _topKmh;
        int _topGear;
        bool _holding, _hasAisle;

        FailureSelfTest(FailureSession session, FailureSettings settings, MechanicView mechanic) => (_session, _settings, _mechanic) = (session, settings, mechanic);

        internal static void StartIfRequested(FailureSession session, FailureSettings settings, MechanicView mechanic)
        {
            string? argument = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith(Flag, StringComparison.OrdinalIgnoreCase));
            if (argument == null) return;
            string[] chosen = argument[Flag.Length..].TrimStart('=').Split(',', StringSplitOptions.RemoveEmptyEntries);
            MelonCoroutines.Start(new FailureSelfTest(session, settings, mechanic).Run(chosen));
        }

        (string Name, Func<IEnumerator> Run)[] Parts => new (string, Func<IEnumerator>)[]
        {
            ("porta", StuckDoor), ("ac", AirConditioning), ("limpador", Wipers), ("ar", AirLeak), ("pneu", FlatTire),
            ("cambio", GearFault), ("calor", Overheat), ("motor", DeadEngine), ("desligar", TurnedOff), ("mecanico", MechanicWork), ("animacao", SwapAnimations),
        };

        /// <summary>Peças citadas no argumento (<c>animacao,Engine</c>); vazio filma todas.</summary>
        HashSet<PartKind> _filmed = new();

        // Quem escreve em outra janela quando o jogo abre acaba mandando teclas para ele, e elas mexem no ônibus.
        int _keysReceived;

        void WatchFrame()
        {
            // O jogo desfaz isto ao carregar o mapa, e sem foco o teste congelaria.
            Application.runInBackground = true;
            if (Input.anyKeyDown) _keysReceived++;
        }

        FailureEngine Engine => _session.Engine!;

        /// <summary>Regras de sessão valem no lugar das opções de quem roda o teste, que ficam como estavam.</summary>
        static readonly WorkshopRules TestRules = new(0, 0, true, (byte)FailureFrequency.Normal, (ushort)FailureKindMask.All, 1f);

        bool NothingIsShown => _session.Engine == null && DrivingPanel.Engine?.Invoke() == null && BusWorkshop.OwnSheet?.Invoke() == null;

        static bool LightIsOn => DrivingPanel.Engine?.Invoke() is { CheckVehicle: true };

        IEnumerator Run(string[] chosen)
        {
            _filmed = chosen.Where(c => Enum.TryParse(c, true, out PartKind _)).Select(c => Enum.Parse<PartKind>(c, true)).ToHashSet();
            Directory.CreateDirectory(_folder);
            Sdk.Quadro += WatchFrame;
            yield return Guarded("escolha", PlayerChoice());
            yield return new WaitForSeconds(3f);
            Note($"{Veiculo.Nome}: {Veiculo.Rodas.Todas.Count} rodas, portas [{string.Join(", ", Veiculo.Portas.Todas)}], AC {Veiculo.Cabine.TemArCondicionado}, ar {Ar.Simulando}");
            Comandos.Eletrica(true);
            if (!Veiculo.Motor.Ligado) Comandos.Motor(true);
            yield return new WaitForSeconds(2f);
            Check(Veiculo.Motor.Ligado, "motor ligado no começo");

            foreach ((string name, Func<IEnumerator> part) in Parts)
                if (chosen.Length == 0 || chosen.Contains(name, StringComparer.OrdinalIgnoreCase)) yield return Guarded(name, part());

            _report.Append(_failed == 0 ? "RESULTADO: tudo certo" : $"RESULTADO: {_failed} falha(s)").Append('\n');
            Save();
            yield return new WaitForSeconds(1f);
            Application.Quit();
        }

        /// <summary>Uma exceção numa rotina interna encerraria só ela, e o relatório sairia sem falha nenhuma.</summary>
        IEnumerator Guarded(string name, IEnumerator part)
        {
            var running = new Stack<IEnumerator>();
            running.Push(part);
            while (running.Count > 0)
            {
                bool moved;
                try { moved = running.Peek().MoveNext(); }
                catch (Exception e)
                {
                    MelonLogger.Error($"[TesteFalhas] {name}: {e}");
                    Check(false, $"{name}: {e.GetType().Name}: {e.Message}");
                    yield break;
                }
                if (!moved) running.Pop();
                else if (running.Peek().Current is IEnumerator inner) running.Push(inner);
                else yield return running.Peek().Current;
            }
        }

        IEnumerator PlayerChoice()
        {
            FailureFrequency before = _settings.Frequency;
            _settings.Frequency = FailureFrequency.Off;
            while (UnityEngine.Object.FindObjectOfType<Il2Cpp.cenaEscolhaLinha>() == null) yield return new WaitForSeconds(0.1f);
            yield return new WaitForSeconds(0.7f);
            yield return Screenshot("linha");
            while (Sdk.Fase != Fase.Dirigindo) yield return null;
            yield return new WaitForSeconds(8f);
            Check(NothingIsShown, "falhas desligadas: sem simulação, sem temperatura e luz no painel e sem ficha");
            yield return Screenshot("painel-desligadas");
            _settings.Frequency = FailureFrequency.Normal;
            for (float limit = Time.time + 10f; Time.time < limit && _session.Engine == null;) yield return null;
            Check(_session.Engine != null && DrivingPanel.Engine?.Invoke() != null, "falhas escolhidas pelo jogador começam a ser simuladas");
            yield return Screenshot("painel-ligadas");
            BusWorkshop.SessionRules = TestRules;
            _settings.Frequency = before;
        }

        IEnumerator StuckDoor()
        {
            if (!Provoke(FailureKind.StuckDoor)) yield break;
            Porta door = Veiculo.Portas.Todas[Detail(FailureKind.StuckDoor)];
            bool before = door.Aberta;
            Comandos.Porta(door);
            yield return new WaitForSeconds(3f);
            Check(door.Aberta == before, $"porta {door} travada ignora o comando");
            yield return Screenshot("aviso");
            _session.Repair(FailureKind.StuckDoor);
            Comandos.Porta(door);
            yield return new WaitForSeconds(3f);
            Check(door.Aberta != before, "porta consertada obedece");
            Comandos.Porta(door);
            yield return new WaitForSeconds(3f);
        }

        IEnumerator AirConditioning()
        {
            if (!Veiculo.Cabine.ArCondicionadoLigado) Comandos.ArCondicionado();
            yield return new WaitForSeconds(1f);
            if (!Provoke(FailureKind.AirConditioning)) yield break;
            yield return new WaitForSeconds(1f);
            Check(!Veiculo.Cabine.ArCondicionadoLigado, "ar-condicionado desligou ao quebrar");
            Comandos.ArCondicionado();
            yield return new WaitForSeconds(1f);
            Check(!Veiculo.Cabine.ArCondicionadoLigado, "ar-condicionado quebrado não liga");
            _session.Repair(FailureKind.AirConditioning);
            Comandos.ArCondicionado();
            yield return new WaitForSeconds(1f);
            Check(Veiculo.Cabine.ArCondicionadoLigado, "ar-condicionado consertado liga");
            Comandos.ArCondicionado();
        }

        IEnumerator Wipers()
        {
            if (Veiculo.Cabine.Limpadores == 0) Comandos.Limpadores();
            yield return new WaitForSeconds(1f);
            if (!Provoke(FailureKind.Wipers)) yield break;
            yield return new WaitForSeconds(1f);
            Check(Veiculo.Cabine.Limpadores == 0, "limpador parou ao quebrar");
            Comandos.Limpadores();
            Comandos.LimpadoresRapidos();
            yield return new WaitForSeconds(1f);
            Check(Veiculo.Cabine.Limpadores == 0, "limpador quebrado não liga");
            _session.Repair(FailureKind.Wipers);
            Comandos.Limpadores();
            yield return new WaitForSeconds(1f);
            Check(Veiculo.Cabine.Limpadores != 0, "limpador consertado liga");
            Comandos.Limpadores();
        }

        IEnumerator AirLeak()
        {
            float full = Ar.Pressao;
            if (!Provoke(FailureKind.AirLeak)) yield break;
            yield return new WaitForSeconds(13f);
            Check(!_mechanic.LeakPlaying(Veiculo.Raiz), "do banco não se ouve o vazamento");
            AndarAPe.Descer();
            yield return new WaitForSeconds(2f);
            float leaking = Ar.Pressao;
            Check(_mechanic.LeakPlaying(Veiculo.Raiz), "a pé se ouve o vazamento");
            Check(leaking < full - 0.2f, $"pressão cai com o vazamento ({full:0.00} -> {leaking:0.00} bar em 15 s)");
            _session.Repair(FailureKind.AirLeak);
            yield return new WaitForSeconds(0.5f);
            Check(!_mechanic.LeakPlaying(Veiculo.Raiz), "o chiado para no conserto");
            AndarAPe.Subir(true);
            yield return new WaitForSeconds(8f);
            Check(Ar.Pressao > leaking, $"pressão sobe depois do conserto ({Ar.Pressao:0.00} bar)");
        }

        IEnumerator FlatTire()
        {
            yield return Drive();
            float healthyKmh = _topKmh;
            Check(_drivenMeters > 5f, $"anda sem falha: {_drivenMeters:0.0} m, {healthyKmh:0} km/h, marcha {_topGear}");
            Vector3 upBefore = Veiculo.Raiz.up;
            if (!Provoke(FailureKind.FlatTire)) yield break;
            Roda wheel = Veiculo.Rodas.Todas[Detail(FailureKind.FlatTire)];
            yield return new WaitForSeconds(2f);
            float tilt = Vector3.Angle(upBefore, Veiculo.Raiz.up);
            Check(tilt > 0.5f, $"carroceria inclina {tilt:0.0}° com o pneu furado ({wheel})");
            yield return Drive();
            Check(_topKmh < healthyKmh * 0.95f, $"com o pneu furado anda menos: {_drivenMeters:0.0} m, {_topKmh:0} km/h");
            upBefore = Veiculo.Raiz.up;
            _session.Repair(FailureKind.FlatTire);
            yield return new WaitForSeconds(2f);
            tilt = Vector3.Angle(upBefore, Veiculo.Raiz.up);
            Check(tilt > 0.5f, $"carroceria volta {tilt:0.0}° no conserto");
        }

        IEnumerator GearFault()
        {
            if (!Provoke(FailureKind.GearFault)) yield break;
            int blocked = Detail(FailureKind.GearFault);
            int asked = blocked == ActiveFailure.GearStuckInCurrent ? 1 : blocked;
            int held = EffectGate.StuckGear ?? 0;
            yield return Drive(asked);
            if (blocked == ActiveFailure.GearStuckInCurrent) Check(_topGear == held, $"câmbio preso na {held}ª (chegou à {_topGear}ª)");
            else Check(_topGear != blocked, $"a {blocked}ª não engata (chegou à {_topGear}ª)");
            _session.Repair(FailureKind.GearFault);
            yield return new WaitForSeconds(1f);
            yield return Drive(asked);
            Check(_topGear >= asked, $"depois do conserto a {asked}ª engata (chegou à {_topGear}ª, {_drivenMeters:0.0} m)");
        }

        IEnumerator Overheat()
        {
            var controls = Avancado.Controles;
            float smokeBefore = controls.multiplicadorFumacaEscapamento;
            if (!Provoke(FailureKind.Overheat)) yield break;
            SimulateEngine(load: 1, until: () => Engine.Thermal.Celsius >= FailureTuning.Default.SeizeCelsius - 1);
            yield return new WaitForSeconds(2f);
            Check(EffectGate.ThrottleCap < 1f, $"motor a {Engine.Thermal.Celsius:0} °C limita o acelerador a {EffectGate.ThrottleCap:P0}");
            ParticleSystem smoke = controls.fumacaEscapamento;
            Check(smoke == null || smoke.particleCount > 0, $"fumaça no escapamento: {(smoke == null ? "ônibus sem fumaça" : smoke.particleCount + " partículas")}");
            _session.Repair(FailureKind.Overheat);
            SimulateEngine(load: 0, until: () => Engine.Thermal.Celsius <= FailureTuning.Default.ThermostatCelsius + 1);
            yield return new WaitForSeconds(2f);
            Check(EffectGate.ThrottleCap >= 1f, $"frio de novo ({Engine.Thermal.Celsius:0} °C), acelerador livre");
            Check(Mathf.Approximately(controls.multiplicadorFumacaEscapamento, smokeBefore), "fumaça volta ao valor original");
        }

        IEnumerator DeadEngine()
        {
            if (!Provoke(FailureKind.EngineFailure)) yield break;
            yield return new WaitForSeconds(3f);
            Check(!Veiculo.Motor.Ligado, "motor quebrado desliga");
            Comandos.Motor(true);
            yield return new WaitForSeconds(3f);
            Check(!Veiculo.Motor.Ligado, "motor quebrado não pega");
            _session.Repair(FailureKind.EngineFailure);
            yield return new WaitForSeconds(4f);
            Check(Veiculo.Motor.Ligado, "motor consertado pega");
        }

        IEnumerator TurnedOff()
        {
            Provoke(FailureKind.Wipers);
            Provoke(FailureKind.StuckDoor);
            yield return Screenshot("painel-luz");
            BusWorkshop.SessionRules = TestRules with { Enabled = false };
            yield return null;
            Check(NothingIsShown && !EffectGate.WipersBroken && EffectGate.LockedDoor == null, "desligar as falhas limpa as que estavam ativas");
            BusWorkshop.SessionRules = TestRules;
            for (float limit = Time.time + 5f; Time.time < limit && _session.Engine == null;) yield return null;
            Check(_session.Engine is { Active.Count: 0 }, "ligadas de novo, começam sem defeito");
        }

        IEnumerator MechanicWork()
        {
            Comandos.Motor(false);
            if (!Veiculo.Pedais.FreioDeMaoPuxado) Comandos.FreioDeMao();
            for (float limit = Time.time + 8f; Time.time < limit && Veiculo.Motor.Rpm > 10f;) yield return null;
            yield return new WaitForSeconds(1.5f);
            Check(AndarAPe.Descer(), "desceu do banco");
            _mechanic.Toggle();
            yield return new WaitForSeconds(1f);
            var parts = VehiclePart.Of(_session.Profile!);
            Check(_mechanic.IsOpen && _mechanic.Bus!.Spots.Count == parts.Count, $"visão do mecânico mostra as {parts.Count} peças");
            if (!_mechanic.IsOpen) yield break;
            _hasAisle = AndarAPe.DentroDoOnibus;
            Check(!Veiculo.Motor.Ligado, "motor desliga pelo comando");
            Bounds body = AndarAPe.BodyBounds;
            Note($"    carroceria {body.min} a {body.max}, motor em {SpotOf(new VehiclePart(PartKind.Engine, 0)).Box.Center}");
            yield return Screenshot("mecanico-dentro");
            Look(SpotOf(new VehiclePart(PartKind.Engine, 0)), metres: 5f, sideways: 3f);
            yield return Screenshot("mecanico-geral");

            _mechanic.TimeMultiplier = WorkTimeMultiplier;
            _mechanic.HoldingKey = () => _holding;
            yield return ReplaceHealthyWheel();
            // O motor fica por último: consertado, ele pega, e o ônibus deixa de estar pronto para as outras peças.
            foreach (FailureKind kind in FailureKinds.All.Where(Engine.Supports).OrderBy(k => k == FailureKind.EngineFailure)) yield return FixAsMechanic(kind);
            yield return new WaitForSeconds(3f);
            yield return RefusedWithEngineRunning();
            _mechanic.HoldingKey = () => AndarAPe.InteractHeld;
            _mechanic.TimeMultiplier = 1;
            bool seated = AndarAPe.Subir(true);
            yield return null;
            yield return null;
            Check(seated && !_mechanic.IsOpen, "voltar ao banco fecha a visão do mecânico");
        }

        IEnumerator SwapAnimations()
        {
            Comandos.Motor(false);
            if (!Veiculo.Pedais.FreioDeMaoPuxado) Comandos.FreioDeMao();
            for (float limit = Time.time + 8f; Time.time < limit && Veiculo.Motor.Rpm > 10f;) yield return null;
            yield return new WaitForSeconds(1.5f);
            AndarAPe.Descer();
            _mechanic.Toggle();
            yield return null;
            _hasAisle = AndarAPe.DentroDoOnibus;
            _mechanic.HoldingKey = () => _holding;
            foreach (VehiclePart part in new VehiclePart[] { new(PartKind.Wheel, 0), new(PartKind.Wheel, Veiculo.Rodas.Todas.Count - 1), new(PartKind.Wipers, 0), new(PartKind.Door, 0), new(PartKind.Radiator, 0),
                new(PartKind.Engine, 0), new(PartKind.Gearbox, 0), new(PartKind.AirSystem, 0), new(PartKind.AirConditioner, 0) })
                if (_mechanic.Bus!.Spots.Any(s => s.Part == part) && (_filmed.Count == 0 || _filmed.Contains(part.Kind))) yield return FilmSwap(part);
            _mechanic.HoldingKey = () => AndarAPe.InteractHeld;
            AndarAPe.Subir(true);
        }

        IEnumerator FilmSwap(VehiclePart part)
        {
            PartPieces? pieces = _mechanic.Bus!.PiecesOf(part);
            Note($"    {part.Kind} {part.Index}: {(pieces == null ? "sem malha própria" : $"{pieces.Drawn.Count} de {pieces.All.Count} malha(s) [{string.Join(", ", pieces.Drawn.Select(r => r.name).Take(4))}], pivô {pieces.Pivot}, lado {pieces.Side}, raio {pieces.Radius:0.00}, modelo {pieces.Unit?.Model.Template.name ?? "do ônibus"}")}");
            Check(pieces != null, $"{part.Kind} {part.Index}: tem o que animar");
            PartSpot spot = SpotOf(part);
            yield return LookFor(spot, 0.3f);
            _mechanic.TimeMultiplier = WorkTimeMultiplier;
            _holding = true;
            float measuring = (float)MechanicBench.MeasureSeconds * WorkTimeMultiplier;
            RepairTool meter = ToolMotion.MeterOf(part.Kind, _session.Read(part)).Tool;
            yield return LookFor(spot, measuring * 0.7f);
            Check(_mechanic.ToolShowing == meter, $"{part.Kind} {part.Index}: mede com {meter}");
            Check((Camera.main.cullingMask & ~LayerMask.GetMask("UI")) != 0, $"{part.Kind} {part.Index}: a câmera continua desenhando o mundo");
            yield return LookFor(spot, measuring * 0.3f + 0.2f);
            _holding = false;
            yield return LookFor(spot, 0.1f);
            Check(_mechanic.ToolShowing == meter, $"{part.Kind} {part.Index}: o ponteiro fica para ler");
            ScreenCapture.CaptureScreenshot(Path.Combine(_folder, $"troca-{part.Kind}{part.Index}-medida.png"));
            yield return LookFor(spot, 0.1f);
            _mechanic.TimeMultiplier = 0.4;
            IReadOnlyList<RepairStep> steps = RepairRecipe.Of(part.Kind);
            float CornerHeight() => pieces == null ? 0f : _mechanic.Bus!.Root.TransformPoint(pieces.Pivot).y;
            float onTheGround = CornerHeight(), raised = 0f;
            for (int step = 0; step < steps.Count; step++)
            {
                yield return FilmStep(spot, pieces, step, steps[step]);
                if (steps[step].TextKey == "jack") raised = CornerHeight() - onTheGround;
            }
            yield return LookFor(spot, 1.5f);
            if (pieces?.Jack is JackPlace jack)
            {
                float left = CornerHeight() - onTheGround;
                Check(raised > 0.01f && Mathf.Abs(left) < 0.01f, $"{part.Kind} {part.Index}: macaco sobe o canto {raised * 100f:0.0} cm e devolve (sobra {left * 100f:0.0} cm; alcance {jack.Reach:0.00} m)");
                Check(Vector3.Dot(_mechanic.Bus!.Root.up, Vector3.up) > 0.98f, $"{part.Kind} {part.Index}: ônibus continua de pé");
            }
            Check(_mechanic.AnimationsRunning == 0 && (pieces == null || pieces.All.All(r => !r.forceRenderingOff)), $"{part.Kind} {part.Index}: a peça original volta no fim");
        }

        IEnumerator FilmStep(PartSpot spot, PartPieces? pieces, int index, RepairStep step)
        {
            string name = $"{spot.Part.Kind}{spot.Part.Index}-{index}";
            float seconds = (float)(step.Seconds * _mechanic.TimeMultiplier), past = 0f;
            _holding = true;
            foreach (float moment in step.TextKey == "replace" ? new[] { 0.3f, 0.55f, 0.85f } : new[] { 0.7f })
            {
                yield return LookFor(spot, seconds * (moment - past));
                past = moment;
                ScreenCapture.CaptureScreenshot(Path.Combine(_folder, $"troca-{name}-{moment * 100:0}.png"));
                yield return null;
            }
            // Antes disso a tampa do radiador ainda pode estar tocando.
            yield return LookFor(spot, seconds * (0.9f - past));
            past = 0.9f;
            Check(_mechanic.ToolShowing == step.Tool.Tool, $"{name}: ferramenta {step.Tool.Tool}");
            Check(_mechanic.SoundPlaying == (step.Sound != RepairSound.None), $"{name}: som {step.Sound}");
            if (pieces != null) Check(_mechanic.AnimationsRunning == 1 && pieces.All.All(r => r.forceRenderingOff), $"{name}: a cópia anima e a original fica escondida");
            yield return LookFor(spot, seconds * (1f - past) + 0.15f);
            _holding = false;
            yield return LookFor(spot, 0.3f);
            Check(!_mechanic.SoundPlaying && _mechanic.ToolShowing == RepairTool.None, $"{name}: o som para e a ferramenta sai ao soltar");
        }

        // Mira de novo a cada quadro: um toque no mouse durante o teste desviaria a câmera da peça.
        IEnumerator LookFor(PartSpot spot, float seconds, float metres = 2f)
        {
            for (float end = Time.time + seconds; Time.time < end;)
            {
                Look(spot, metres);
                yield return null;
            }
        }

        IEnumerator ReplaceHealthyWheel()
        {
            var healthy = new VehiclePart(PartKind.Wheel, 1);
            _session.Force(FailureKind.FlatTire, 0);
            int historyBefore = _session.History.Count;
            yield return WorkOn(healthy, screenshots: false);
            Check(_session.History.Count == historyBefore + 1 && Engine.IsActive(FailureKind.FlatTire) && LightIsOn, "trocar uma roda boa não conserta a furada");
            _session.Repair(FailureKind.FlatTire);
        }

        IEnumerator FixAsMechanic(FailureKind kind)
        {
            _session.Force(kind, 0);
            VehiclePart part = VehiclePart.Of(_session.Profile!).First(p => Engine.Active.Any(p.IsBrokenBy));
            int historyBefore = _session.History.Count;
            yield return WorkOn(part, screenshots: true);
            Check(!Engine.IsActive(kind) && !LightIsOn, $"{part.Kind}: trocar a peça conserta e apaga a luz");
            Check(_session.History.Count == historyBefore + 1 && _session.History[^1].Fixed == kind, $"{part.Kind}: troca registrada no histórico");
            _session.Repair(kind);
            Check(Vector3.Angle(_mechanic.Bus!.Root.up, Vector3.up) < 10f, $"{part.Kind}: ônibus continua de pé");
        }

        IEnumerator RefusedWithEngineRunning()
        {
            var wheel = new VehiclePart(PartKind.Wheel, 0);
            Check(Veiculo.Motor.Ligado, "motor pega depois da troca");
            Look(SpotOf(wheel));
            yield return new WaitForSeconds(0.3f);
            yield return Hold(SpotOf(wheel), MechanicBench.MeasureSeconds);
            int historyBefore = _session.History.Count;
            foreach (RepairStep step in RepairRecipe.Of(PartKind.Wheel)) yield return Hold(SpotOf(wheel), step.Seconds);
            yield return Screenshot("mecanico-recusado");
            Check(_session.History.Count == historyBefore, "com o motor ligado a roda não é trocada");
        }

        IEnumerator WorkOn(VehiclePart part, bool screenshots)
        {
            PartSpot spot = SpotOf(part);
            yield return LookFor(spot, 0.4f, WorkingMetres);
            Check(_mechanic.Aimed == part, $"{part.Kind} {part.Index}: olhando de perto, a peça é a escolhida ({_mechanic.Aimed?.Kind} {_mechanic.Aimed?.Index})");
            yield return Hold(spot, MechanicBench.MeasureSeconds);
            PartReading reading = _session.Read(part);
            Note($"    {part.Kind} {part.Index}: {FailureTexts.Measure(part.Kind, reading)}");
            if (screenshots) yield return Screenshot("mecanico-" + part.Kind);
            foreach (RepairStep step in RepairRecipe.Of(part.Kind)) yield return Hold(spot, step.Seconds);
        }

        IEnumerator Hold(PartSpot spot, double seconds)
        {
            _holding = true;
            yield return LookFor(spot, (float)seconds * WorkTimeMultiplier + 0.2f, WorkingMetres);
            _holding = false;
            yield return LookFor(spot, 0.1f, WorkingMetres);
        }

        PartSpot SpotOf(VehiclePart part) => _mechanic.Bus!.Spots.First(s => s.Part == part);

        /// <summary>Põe o jogador de frente para a peça, dentro ou fora do ônibus conforme o lado dela.</summary>
        void Look(PartSpot spot, float metres = WorkingMetres, float sideways = 0f)
        {
            Transform root = _mechanic.Bus!.Root;
            Bounds body = AndarAPe.BodyBounds;
            Vector3 center = spot.Box.Center.ToUnity();
            Vector3 outward = PartLayout.OutwardOf(spot.Box, body.center.ToNumerics()).ToUnity();
            if (_hasAisle && outward.y != 0f)
            {
                float floor = root.InverseTransformPoint(AndarAPe.PosicaoPe).y;
                float ahead = center.z > body.center.z ? 1f : -1f, away = center.y > body.center.y ? 0.9f : 1.3f;
                AndarAPe.Stand(AndarAPe.OwnBus, new Vector3(center.x, floor, center.z - ahead * away), center);
                return;
            }
            bool atTheEnds = Mathf.Abs(center.z - body.min.z) < 0.3f || Mathf.Abs(center.z - body.max.z) < 0.3f;
            outward = atTheEnds ? new Vector3(0f, 0f, Mathf.Sign(center.z - body.center.z)) : new Vector3(Mathf.Sign(center.x - body.center.x), 0f, 0f);
            Vector3 feet = center + outward * metres + Vector3.Cross(Vector3.up, outward) * sideways;
            feet.y = 0.05f;
            AndarAPe.Stand(null, root.TransformPoint(feet), root.TransformPoint(center));
        }

        IEnumerator Screenshot(string name)
        {
            yield return new WaitForSeconds(0.3f);
            ScreenCapture.CaptureScreenshot(Path.Combine(_folder, name + ".png"));
            yield return null;
            yield return null;
        }

        bool Provoke(FailureKind kind)
        {
            if (!Engine.Supports(kind))
            {
                Note($"{kind}: este ônibus não tem");
                return false;
            }
            _session.Force(kind);
            Check(Engine.IsActive(kind), $"{kind} provocada");
            Check(LightIsOn, $"{kind} acende a luz de manutenção");
            return Engine.IsActive(kind);
        }

        int Detail(FailureKind kind) => Engine.Active.First(f => f.Kind == kind).Detail;

        /// <summary>Adianta o relógio do modelo: no jogo, o motor leva minutos para ferver ou esfriar.</summary>
        void SimulateEngine(double load, Func<bool> until)
        {
            const double Step = 5;
            for (int i = 0; i < 400 && !until(); i++)
                Engine.Thermal.Step(new UsageSample(Step, 0, true, load, load, 30, 0, 0, 0, 0, 0, 0, 0), Engine.IsActive(FailureKind.Overheat));
        }

        IEnumerator Drive(int gear = 1)
        {
            if (Veiculo.Pedais.FreioDeMaoPuxado) Comandos.FreioDeMao();
            if (EffectGate.StuckGear == null && !Veiculo.Cambio.Manual) Comandos.Marcha(1);
            Vector3 start = Veiculo.Raiz.position, forward = Veiculo.Raiz.forward;
            _topKmh = 0f;
            _topGear = 0;
            float clutchUntil = Time.time + ClutchSeconds;
            for (float end = Time.time + DriveSeconds; Time.time < end;)
            {
                bool clutchPressed = Time.time < clutchUntil;
                Conducao.Acelerador(Owner, clutchPressed ? 0f : DriveThrottle);
                Conducao.Freio(Owner, 0f);
                Conducao.Direcao(Owner, 0f);
                if (Veiculo.Cambio.Manual)
                {
                    Conducao.Marcha(Owner, gear);
                    // Com a embreagem do jogador ligada nas opções, o jogo a mantém pisada enquanto ninguém a comanda.
                    Conducao.Embreagem(Owner, clutchPressed ? 1f : 0f);
                }
                _topKmh = Mathf.Max(_topKmh, Mathf.Abs(Veiculo.VelocidadeKmh));
                if (!clutchPressed) _topGear = Math.Max(_topGear, Veiculo.Cambio.Marcha);
                yield return null;
            }
            _drivenMeters = Vector3.Dot(Veiculo.Raiz.position - start, forward);
            Note($"    dirigiu {_drivenMeters:0.0} m: marcha {Veiculo.Cambio.Marcha}, {Veiculo.Motor.Rpm:0} rpm, motor {Veiculo.Motor.Ligado}, acelerador {Veiculo.Pedais.Acelerador:0.00}, " +
                $"freio {Veiculo.Pedais.Freio:0.00}, freio de mão {Veiculo.Pedais.FreioDeMaoPuxado} ({Veiculo.Pedais.FreioDeMao:0.00}), molas {Ar.FreioMolas:0.00}, ar {Ar.Pressao:0.0}, " +
                $"embreagem {Veiculo.Pedais.Embreagem:0.00}, portas abertas {Veiculo.Portas.AlgumaAberta}, donos da condução: {Conducao.Donos}");
            for (float end = Time.time + StopSeconds; Time.time < end;)
            {
                Conducao.Acelerador(Owner, 0f);
                Conducao.Freio(Owner, 1f);
                yield return null;
            }
            Conducao.Soltar(Owner);
        }

        void Check(bool passed, string what)
        {
            if (!passed) _failed++;
            Note((passed ? "ok     " : "FALHOU ") + what);
            if (!passed) Note($"    elétrica {Veiculo.EletricaLigada}, motor {Veiculo.Motor.Ligado} ({Veiculo.Motor.Rpm:0} rpm), limpador {Veiculo.Cabine.Limpadores}, fase {Sdk.Fase}, jogo em foco {Application.isFocused}, teclas recebidas {_keysReceived}");
        }

        void Note(string line)
        {
            _report.Append(line).Append('\n');
            MelonLogger.Msg("[TesteFalhas] " + line);
            Save();
        }

        void Save() => File.WriteAllText(Path.Combine(_folder, "autoteste.txt"), _report.ToString());
    }
}
