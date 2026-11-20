using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using MelonLoader;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Mundo;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Simulacao;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Extra.Runtime
{
    /// <summary>
    /// Laboratório neutro do modo desenvolvedor (DESENHO 19.4: não depende do lab do BetterGraphics). Mesmo protocolo
    /// do lab/lab.py: o script grava UserData/PBSLoaderExtra/lab/cmd.txt ("id N" e um comando por linha) e espera "fim N"
    /// em resp.txt. Cliente: L:\pbs_dump\lab\extra_lab.py.
    /// </summary>
    internal static class Lab
    {
        static string Dir => Path.Combine(ExtraMod.UserData, "lab");
        static string CmdFile => Path.Combine(Dir, "cmd.txt");
        static string RespFile => Path.Combine(Dir, "resp.txt");
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static readonly Queue<string> _pending = new();
        static IEnumerator<float> _current;
        static float _resumeAt;
        static string _batch;
        static float _nextCheck;

        static bool _orbitCamera;
        static float _yaw = 30, _pitch = 12, _dist = 14;

        const string Help = "comandos: hora H[.MM] | clima NOME | cam motorista|externa [YAW PITCH DIST] | esperar S | quadros S | fps | " +
                            "bench S | vsync 0|1 | sonda 0|1 | info | texturas | volante | direcao V S | dirigir S | porta [N] | glb CAMINHO | foto ARQ | sair";

        // Dispose roda os finally dos comandos (o bench devolve vsync e limite de fps) mesmo quando eles não terminam.
        static void Finish()
        {
            var c = _current;
            _current = null;
            try { c?.Dispose(); } catch (Exception e) { ExtraMod.Log.Warning("lab: " + e.Message); }
        }

        /// <summary>Modo desenvolvedor desligado: para o comando em curso, solta a câmera e esquece a fila.</summary>
        internal static void Stop()
        {
            Finish();
            _pending.Clear();
            _batch = null;
            _orbitCamera = false;
            if (_probe != null) { Object.Destroy(_probe); _probe = null; }
        }

        internal static void Frame()
        {
            if (_current != null)
            {
                if (Time.realtimeSinceStartup < _resumeAt) return;
                bool more;
                try { more = _current.MoveNext(); }
                catch (Exception e) { Reply("erro " + e.GetBaseException().Message); more = false; }
                if (more) { _resumeAt = Time.realtimeSinceStartup + _current.Current; return; }
                Finish();
            }
            if (_pending.Count > 0) { Start(_pending.Dequeue()); return; }
            if (_batch != null) { Reply("fim " + _batch); _batch = null; }
            if (Time.realtimeSinceStartup < _nextCheck) return;
            _nextCheck = Time.realtimeSinceStartup + 0.25f;
            ReadCommands();
        }

        internal static void LateFrame()
        {
            if (!_orbitCamera) return;
            var root = Veiculo.Raiz;
            var cam = Vista.Camera;
            if (root == null || cam == null) { _orbitCamera = false; return; }
            Vista.Assumir("PBSLoaderExtra.Lab");
            var rot = Quaternion.Euler(_pitch, root.eulerAngles.y + 180f + _yaw, 0);
            var target = root.position + Vector3.up * 1.6f;
            cam.transform.SetPositionAndRotation(target - rot * Vector3.forward * _dist, rot);
        }

        static void ReadCommands()
        {
            if (!File.Exists(CmdFile)) return;
            string[] lines;
            try { lines = File.ReadAllLines(CmdFile); File.Delete(CmdFile); }
            catch (IOException) { return; }
            foreach (var raw in lines)
            {
                var l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#", StringComparison.Ordinal)) continue;
                if (l.StartsWith("id ", StringComparison.Ordinal)) { _batch = l.Substring(3).Trim(); continue; }
                foreach (var part in l.Split(';')) if (part.Trim().Length > 0) _pending.Enqueue(part.Trim());
            }
            _batch ??= "0";
        }

        internal static void Reply(string s)
        {
            try { Directory.CreateDirectory(Dir); File.AppendAllText(RespFile, s + "\n"); } catch (IOException) { }
            ExtraMod.Log.Msg("[lab] " + s);
        }

        static void Start(string line)
        {
            var a = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string Arg(int i, string def = "") => a.Length > i ? a[i] : def;
            float Num(int i, float def) => a.Length > i && float.TryParse(a[i], NumberStyles.Float, Inv, out var v) ? v : def;
            _current = a[0] switch
            {
                "hora" => Once(() => { var h = Num(1, 12); var ok = Tempo.Definir((int)h, (int)Math.Round((h - (int)h) * 100)); return $"ok hora {h.ToString(Inv)} {ok}"; }),
                "clima" => Once(() => $"ok clima {string.Join(" ", a.Skip(1))} {Clima.Definir(string.Join(" ", a.Skip(1)))}"),
                "cam" => Once(() => Camera(Arg(1), Num(2, _yaw), Num(3, _pitch), Num(4, _dist))),
                "esperar" => Wait(Num(1, 1)),
                "quadros" => Frames(Num(1, 3), false),
                "bench" => Frames(Num(1, 6), true),
                "fps" => Fps(),
                "vsync" => Once(() => { QualitySettings.vSyncCount = (int)Num(1, 1); return "ok vsync " + QualitySettings.vSyncCount; }),
                "sonda" => Once(() => Probe(Arg(1) == "1")),
                "info" => Once(Info),
                "texturas" => Once(() => "texturas: " + string.Join(" | ", BusPackage.TextureReport())),
                "volante" => Once(SteeringReport),
                "direcao" => Steer(Num(1, 0.6f), Num(2, 3)),
                "dirigir" => Drive(Num(1, 10)),
                "porta" => Door((int)Num(1, 1)),
                "glb" => LoadGlb(line.Substring(3).Trim()),
                "foto" => Photo(Arg(1, "foto.png")),
                "sair" => Once(() => { Application.Quit(); return "saindo"; }),
                "ajuda" => Once(() => Help),
                _ => Once(() => "erro comando desconhecido: " + line + ". " + Help),
            };
            _resumeAt = 0;
        }

        static IEnumerator<float> Once(Func<string> f) { Reply(f()); yield break; }
        static IEnumerator<float> Wait(float s) { yield return s; Reply("ok esperar " + s.ToString(Inv)); }

        static string Camera(string mode, float yaw, float pitch, float dist)
        {
            if (mode == "externa") { _orbitCamera = true; _yaw = yaw; _pitch = pitch; _dist = dist; return $"ok cam externa yaw {yaw} pitch {pitch} dist {dist}"; }
            _orbitCamera = false;
            Vista.IrParaMotorista();
            return "ok cam motorista";
        }

        // bench: sem vsync (com vsync o tempo de quadro sai em degraus e esconde o custo; E0c).
        static IEnumerator<float> Frames(float seconds, bool noVsync)
        {
            int vs = QualitySettings.vSyncCount, target = Application.targetFrameRate;
            var ms = new List<float>();
            try
            {
                if (noVsync) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; yield return 2f; }
                float end = Time.realtimeSinceStartup + seconds;
                while (Time.realtimeSinceStartup < end) { ms.Add(Time.unscaledDeltaTime * 1000f); yield return 0f; }
            }
            finally
            {
                if (noVsync) { QualitySettings.vSyncCount = vs; Application.targetFrameRate = target; }
            }
            ms.Sort();
            if (ms.Count == 0) { Reply("quadros n 0"); yield break; }
            float P(float q) => ms[Math.Min(ms.Count - 1, (int)(ms.Count * q))];
            Reply($"quadros n {ms.Count} media {ms.Average():F2} ms p50 {P(0.5f):F2} p95 {P(0.95f):F2} p99 {P(0.99f):F2} max {ms[^1]:F1} fps {ms.Count / seconds:F1}{(noVsync ? " (sem vsync)" : "")}");
        }

        static IEnumerator<float> Fps()
        {
            int f0 = Time.frameCount; float t0 = Time.realtimeSinceStartup;
            yield return 3f;
            Reply($"fps {(Time.frameCount - f0) / (Time.realtimeSinceStartup - t0):F1}");
        }

        static GameObject _probe;

        static string Probe(bool on)
        {
            if (_probe != null) { Object.Destroy(_probe); _probe = null; }
            if (!on || Veiculo.Raiz == null) return "ok sonda 0";
            _probe = new GameObject("extra/lab_sonda");
            _probe.transform.SetParent(Veiculo.Raiz, false);
            _probe.transform.localPosition = new Vector3(0, 2f, 0);
            var p = _probe.AddComponent<ReflectionProbe>();
            p.mode = ReflectionProbeMode.Realtime;
            p.refreshMode = ReflectionProbeRefreshMode.EveryFrame;
            p.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            p.resolution = 128; p.hdr = true; p.size = new Vector3(14f, 6f, 16f); p.farClipPlane = 300f;
            return "ok sonda 1 (realtime 128 px, IndividualFaces)";
        }

        static string Info()
        {
            var sb = new StringBuilder();
            sb.Append($"info extra {Pacotes.Versao} sdk {Sdk.Versao} | {BusPackage.Describe()} | onibus {(Veiculo.Existe ? Veiculo.Nome : "-")} vista {Vista.Modo} ");
            sb.Append($"| qualidade {QualitySettings.GetQualityLevel()} ({QualitySettings.names[QualitySettings.GetQualityLevel()]}) vsync {QualitySettings.vSyncCount} alvo {Application.targetFrameRate} ");
            var cam = Vista.Camera;
            if (cam != null)
            {
                sb.Append($"| camera {cam.name} hdr {cam.allowHDR} {cam.actualRenderingPath}");
                var b = cam.GetComponent<Il2CppBeautifyEffect.Beautify>();
                sb.Append(b == null ? " beautify nao" : $" beautify {b.enabled} tonemap {b.tonemap}");
            }
            if (Pacotes.Onibus is PacoteExtra p && p.Problemas.Count > 0) sb.Append(" | problemas: " + string.Join(" / ", p.Problemas));
            return sb.ToString();
        }

        static string SteeringReport()
        {
            var c = Avancado.Controles;
            if (c == null) return "volante: sem MEPControlesBus";
            string Path(Transform t) { if (t == null) return "null"; var s = t.name; for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s; return s; }
            Transform queGira = null;
            if (Veiculo.Raiz != null) queGira = Veiculo.Raiz.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "VolanteQueGira");
            var tv = c.transformVolante;
            var peca = c.pecaVolante;
            return $"volante ehMod {c.ehMod} temTransformVolante {c.temTransformVolante} transformVolante {Path(tv)} " +
                   $"pecaVolante {(peca == null ? "null" : peca.name)} busSteer {c.busSteer:F3} maxGraus {c.maxGrausGiroVolante:F0} maxGrausAplicar {c.maxGrausGiroVolanteAAplicar:F0} " +
                   $"VolanteQueGira {Path(queGira)} rot {(queGira != null ? queGira.localEulerAngles.ToString() : "-")} transformVolanteRot {(tv != null ? tv.localEulerAngles.ToString() : "-")} " +
                   $"mesmo {(tv != null && queGira != null && tv.Pointer == queGira.Pointer)}";
        }

        static IEnumerator<float> Steer(float value, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds, next = 0;
            while (Time.realtimeSinceStartup < end)
            {
                Conducao.Direcao("PBSLoaderExtra.Lab", value);
                if (Time.realtimeSinceStartup >= next) { next = Time.realtimeSinceStartup + 1f; Reply(SteeringReport()); }
                yield return 0f;
            }
            Conducao.Soltar("PBSLoaderExtra.Lab");
            yield return 0.5f;
            Reply("ok direcao " + SteeringReport());
        }

        static IEnumerator<float> Drive(float seconds)
        {
            const string Me = "PBSLoaderExtra.Lab";
            Comandos.Eletrica(true); yield return 1f;
            if (!Veiculo.Motor.Ligado) { Comandos.Motor(true); yield return 4f; }
            // O "P" do jogo (freioDeMaoAtivado) prende as molas do freio a ar; o pedido de alavanca da Conducao não o solta.
            if (Veiculo.Pedais.FreioDeMaoPuxado) { Comandos.FreioDeMao(); yield return 1f; }
            bool auto = Comandos.Marcha(1);
            float t0 = Time.realtimeSinceStartup, next = 0;
            while (Time.realtimeSinceStartup - t0 < seconds)
            {
                float t = Time.realtimeSinceStartup - t0;
                if (!Veiculo.Motor.Ligado) Comandos.Motor(true);
                Conducao.FreioDeMao(Me, 0f); Conducao.Freio(Me, 0f);
                // Câmbio manual: 1 = pedal pisado (E0c); solta em 4 s para não matar o motor.
                if (!auto) { Conducao.Embreagem(Me, t < 2f ? 1f : 1f - Mathf.Clamp01((t - 2f) / 4f)); Conducao.Marcha(Me, 1); }
                Conducao.Acelerador(Me, t < 2f ? 0.2f : 0.6f);
                Conducao.Direcao(Me, t < seconds / 2 ? 0.5f : -0.5f);
                if (t >= next) { next += 1f; Reply($"dirigir t {t:F1} v {Veiculo.VelocidadeKmh:F1} km/h rpm {Veiculo.Motor.Rpm:F0} marcha {Veiculo.Cambio.Marcha} P {Veiculo.Pedais.FreioDeMaoPuxado} ar {Ar.Pressao:F1} | {Wheels()} | {SteeringReport()}"); }
                yield return 0f;
            }
            float b0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - b0 < 4f) { Conducao.Freio(Me, 1f); Conducao.Direcao(Me, 0f); yield return 0f; }
            Conducao.Soltar(Me);
            Reply($"ok dirigir parado v {Veiculo.VelocidadeKmh:F1}");
        }

        // Rotação dos pais que o jogo anima (rodas: meshesWheels/fl..; ponteiro: PntSpeedQueGira).
        static string Wheels()
        {
            if (Veiculo.Raiz == null) return "-";
            var all = Veiculo.Raiz.GetComponentsInChildren<Transform>(true);
            string R(string n) => all.FirstOrDefault(t => t.name == n) is Transform t ? t.localEulerAngles.ToString("F0") : "-";
            return $"fl {R("fl")} rl {R("rl")} ponteiro {R("PntSpeedQueGira")}";
        }

        static IEnumerator<float> Door(int n)
        {
            Transform Pivot() => Veiculo.Raiz?.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == $"pt{n}x1");
            Reply($"porta {n} antes rot {(Pivot() is Transform p0 ? p0.localEulerAngles.ToString() : "sem pt" + n + "x1")} portas no sdk {Veiculo.Portas.Todas.Count()}");
            Comandos.Porta(Lado.Direito, n);
            yield return 2f;
            Reply($"porta {n} aberta rot {(Pivot() is Transform p1 ? p1.localEulerAngles.ToString() : "-")}");
            Comandos.Porta(Lado.Direito, n);
            yield return 2f;
            Reply($"ok porta {n} fechada rot {(Pivot() is Transform p2 ? p2.localEulerAngles.ToString() : "-")}");
        }

        static IEnumerator<float> LoadGlb(string path)
        {
            float t0 = Time.realtimeSinceStartup; int f0 = Time.frameCount;
            GameObject result = null; bool done = false;
            PBSLoaderCommonUtils.Midia.Carregar.Modelo(path, m => { result = m; done = true; });
            while (!done && Time.realtimeSinceStartup - t0 < 120f) yield return 0f;
            Reply($"ok glb {(result != null ? result.name : "null")} em {(Time.realtimeSinceStartup - t0) * 1000:F0} ms e {Time.frameCount - f0} quadros");
            if (result != null) Object.Destroy(result);
        }

        static IEnumerator<float> Photo(string file)
        {
            var full = System.IO.Path.IsPathRooted(file) ? file : System.IO.Path.Combine(Dir, file);
            ScreenCapture.CaptureScreenshot(full);
            yield return 1f;
            Reply("ok foto " + full + (File.Exists(full) ? "" : " (ainda gravando)"));
        }
    }
}
