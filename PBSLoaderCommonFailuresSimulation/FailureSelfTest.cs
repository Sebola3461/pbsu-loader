using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using MelonLoader;
using MelonLoader.Utils;
using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Interface;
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
        const float DriveSeconds = 6f, StopSeconds = 4f, DriveThrottle = 0.5f, ClutchSeconds = 1f;

        readonly FailureSession _session;
        readonly string _folder = Path.Combine(MelonEnvironment.UserDataDirectory, PBSLoaderCommonFailuresSimulationMod.ModName);
        readonly StringBuilder _report = new();
        int _failed;
        float _drivenMeters, _topKmh;
        int _topGear;

        FailureSelfTest(FailureSession session) => _session = session;

        internal static void StartIfRequested(FailureSession session)
        {
            string? argument = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith(Flag, StringComparison.OrdinalIgnoreCase));
            if (argument == null) return;
            Application.runInBackground = true;
            string[] chosen = argument[Flag.Length..].TrimStart('=').Split(',', StringSplitOptions.RemoveEmptyEntries);
            MelonCoroutines.Start(new FailureSelfTest(session).Run(chosen));
        }

        (string Name, Func<IEnumerator> Run)[] Parts => new (string, Func<IEnumerator>)[]
        {
            ("porta", StuckDoor), ("ac", AirConditioning), ("limpador", Wipers), ("ar", AirLeak), ("pneu", FlatTire),
            ("cambio", GearFault), ("calor", Overheat), ("motor", DeadEngine), ("desligar", TurnedOff),
        };

        FailureEngine Engine => _session.Engine!;

        IEnumerator Run(string[] chosen)
        {
            Directory.CreateDirectory(_folder);
            while (Sdk.Fase != Fase.Dirigindo || _session.Engine == null) yield return null;
            yield return new WaitForSeconds(3f);
            Note($"{Veiculo.Nome}: {Veiculo.Rodas.Todas.Count} rodas, portas [{string.Join(", ", Veiculo.Portas.Todas)}], AC {Veiculo.Cabine.TemArCondicionado}, ar {Ar.Simulando}");
            Comandos.Eletrica(true);
            if (!Veiculo.Motor.Ligado) Comandos.Motor(true);
            yield return new WaitForSeconds(2f);
            Check(Veiculo.Motor.Ligado, "motor ligado no começo");

            foreach ((string name, Func<IEnumerator> part) in Parts)
                if (chosen.Length == 0 || chosen.Contains(name, StringComparer.OrdinalIgnoreCase)) yield return part();

            _report.Append(_failed == 0 ? "RESULTADO: tudo certo" : $"RESULTADO: {_failed} falha(s)").Append('\n');
            Save();
            yield return new WaitForSeconds(1f);
            Application.Quit();
        }

        IEnumerator StuckDoor()
        {
            if (!Provoke(FailureKind.StuckDoor)) yield break;
            Porta door = Veiculo.Portas.Todas[Detail(FailureKind.StuckDoor)];
            bool before = door.Aberta;
            Comandos.Porta(door);
            yield return new WaitForSeconds(3f);
            Check(door.Aberta == before, $"porta {door} travada ignora o comando");
            ScreenCapture.CaptureScreenshot(Path.Combine(_folder, "aviso.png"));
            yield return null;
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
            yield return new WaitForSeconds(15f);
            float leaking = Ar.Pressao;
            Check(leaking < full - 0.2f, $"pressão cai com o vazamento ({full:0.00} -> {leaking:0.00} bar em 15 s)");
            _session.Repair(FailureKind.AirLeak);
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
            MelonPreferences_Entry<bool> enabled = MelonPreferences.GetEntry<bool>(FailureSettings.Category, "Enabled");
            Provoke(FailureKind.Wipers);
            Provoke(FailureKind.StuckDoor);
            yield return null;
            enabled.Value = false;
            yield return null;
            bool cleared = Engine.Active.Count == 0 && !EffectGate.WipersBroken && EffectGate.LockedDoor == null;
            enabled.Value = true;
            Check(cleared, "desligar as falhas limpa as que estavam ativas");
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
            Check(Avisos.Ativos.Any(a => a.Id == "kind." + kind), $"{kind} tem aviso na tela");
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
