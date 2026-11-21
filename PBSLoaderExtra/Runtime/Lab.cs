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
                            "bench S | carga S [INT] | cargash S [INT] | vsync 0|1 | sonda 0|1 | info | texturas | shaders [recarregar] | sondas [refazer|zerar|0|1|cpu 0|1|comparar] | luzes N [0|hard|soft] [RES] [pixel|auto|nao] | postes [N] | luzes ver | resolucao W H|0 | gpu N | espelho N W H K [FAR] [deferred|forward] [sombra 0] [cull D] [alterna] | espelhosjogo [0|1] | espelho ver 0|1 | vista N | carta [DIST|0] | medir | hdri [LADO] [ARQ] | volante | rodas [pos] | material TEXTO | direcao V S | dirigir S | porta [N] | glb CAMINHO | foto ARQ | sair";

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
            CostRigs.Stop();
        }

        internal static void Frame()
        {
            CostRigs.Frame();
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
                "carga" => Frames(Num(1, 20), true, Num(2, 2)),
                "cargash" => Frames(Num(1, 20), true, Num(2, 2), withSh: true),
                "fps" => Fps(),
                "vsync" => Once(() => { QualitySettings.vSyncCount = (int)Num(1, 1); return "ok vsync " + QualitySettings.vSyncCount; }),
                "sonda" => Once(() => Probe(Arg(1) == "1")),
                "info" => Once(Info),
                "texturas" => Once(() => "texturas: " + string.Join(" | ", BusPackage.TextureReport())),
                "shaders" => Once(() => { if (Arg(1) == "recarregar") ShaderBundle.Load(); return "shaders: " + ShaderBundle.Describe(); }),
                "sondas" => Once(() =>
                {
                    if (Arg(1) == "refazer") ExtraProbes.ForceRefresh();
                    if (Arg(1) == "cpu") ExtraProbes.ForceCpuSh = Arg(2) != "0";
                    if (Arg(1) == "comparar") return ExtraProbes.CompareSh();
                    if (Arg(1) == "zerar") ExtraProbes.ResetStats();
                    if (Arg(1) == "0") ExtraProbes.Stop();
                    if (Arg(1) == "1") ExtraProbes.Start(ExtraMaterials.Renderers.ToList());
                    return ExtraProbes.Describe();
                }),
                "resolucao" => Once(() => CostRigs.Resolution((int)Num(1, 0), (int)Num(2, 0))),
                "postes" => Once(() => CostRigs.StreetLights((int)Num(1, 2))),
                "gpu" => Once(() => CostRigs.GpuLoad((int)Num(1, 0))),
                "luzes" => Once(() => Arg(1) == "ver" ? $"luzes: visíveis {CostRigs.VisibleLights()}" : CostRigs.Lights((int)Num(1, 0), Arg(2, "0"), (int)Num(3, 0), Arg(4, "pixel"))),
                "espelho" => Once(() => Arg(1) == "ver" ? CostRigs.Preview(Arg(2) == "1")
                    : CostRigs.MirrorsCommand(a)),
                "espelhosjogo" => CostRigs.GameMirrors(Arg(1), Reply),
                "nos" => Once(() => FindNodes(Arg(1))),
                "marcha" => GearProbe((int)Num(1, -1)),
                "anims" => Once(AnimationsReport),
                "cmd" => Once(() => VehicleCommand(Arg(1), Arg(2))),
                "rig" => Once(() => { if (Arg(1) == "zerar") Rig.ResetStats(); return Arg(1) == "partes" ? "rig partes: " + Rig.PartLines().Replace("\n", " | ") : Rig.Describe(); }),
                "sinais" => Once(() => a.Length > 1 ? "sinais: " + string.Join(" | ", a.Skip(1).Select(n => $"{n}={PBSLoaderCommonUtils.Veiculos.Sinais.Ler(n)}")) : Rig.Signals()),
                "vista" => Once(() => DebugView.Set((int)Num(1, 0))),
                "carta" => Once(() => Chart(Num(1, 8))),
                "medir" => Once(ReferenceChart.Measure),
                "hdri" => Hdri((int)Num(1, 256), Arg(2, "jogo.hdr")),
                "volante" => Once(SteeringReport),
                "rodas" => Once(() => $"rodas v {Veiculo.VelocidadeKmh:F1} km/h | {Wheels()} | {SteeringReport()}" + (Arg(1) == "pos" ? WheelPositions() : "")),
                "material" => Once(() => MaterialReport(line.Length > 9 ? line.Substring(9).Trim() : "")),
                "icall" => Once(() => $"icall {Arg(1)}: {(Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall(Arg(1)) != IntPtr.Zero ? "existe" : "ausente")}"),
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

        static readonly string[] ReportTextures = { "_BaseMap", "_OrmMap", "_NormalMap", "_EmissionMap", "_DetailNormalMap", "_DirtMap", "_LayerMap0" };
        static readonly string[] ReportFloats = { "_Metallic", "_Roughness", "_OcclusionStrength", "_NormalScale", "_AlphaMode", "_Cutoff", "_SpecularAA", "_CoatStrength", "_CoatRoughness", "_FlakeAmount", "_Transmission" };

        static string MaterialReport(string filter)
        {
            if (Veiculo.Raiz == null) return "material: sem ônibus";
            var sb = new StringBuilder("material:");
            var seen = new HashSet<IntPtr>();
            foreach (var r in Veiculo.Raiz.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || !seen.Add(m.Pointer) || (filter.Length > 0 && !m.name.Contains(filter, StringComparison.OrdinalIgnoreCase))) continue;
                    sb.Append($" | {m.name} [{m.shader.name}] fila {m.renderQueue} kw {string.Join(",", m.shaderKeywords)}");
                    foreach (var t in ReportTextures)
                        if (m.HasProperty(t)) { var tex = m.GetTexture(t); sb.Append($" {t}={(tex == null ? "-" : tex.name + "/" + tex.width)}"); }
                    foreach (var f in ReportFloats)
                        if (m.HasProperty(f)) sb.Append($" {f}={m.GetFloat(f).ToString("0.###", Inv)}");
                    if (m.HasProperty("_BaseColor")) sb.Append($" _BaseColor={m.GetColor("_BaseColor")}");
                }
            return sb.ToString();
        }

        static Vector3 _chartAt;

        static string Chart(float distance)
        {
            if (distance <= 0) { ReferenceChart.Remove(); return "ok carta removida"; }
            var root = Veiculo.Raiz;
            if (root == null) return "erro carta: sem ônibus";
            _chartAt = root.position + root.forward * distance + root.right * 2.5f;
            return ReferenceChart.Create(_chartAt, Quaternion.LookRotation(-root.forward));
        }

        static IEnumerator<float> Hdri(int size, string file)
        {
            var full = System.IO.Path.IsPathRooted(file) ? file : System.IO.Path.Combine(Dir, file);
            var at = _chartAt != Vector3.zero ? _chartAt + Vector3.up * 1.2f : (Veiculo.Raiz != null ? Veiculo.Raiz.position + Vector3.up * 4f : Vector3.up * 2f);
            return ReferenceChart.ExportHdri(at, full, Mathf.Clamp(size, 32, 1024), Reply);
        }
        static IEnumerator<float> Wait(float s) { yield return s; Reply("ok esperar " + s.ToString(Inv)); }

        static string Camera(string mode, float yaw, float pitch, float dist)
        {
            if (mode == "externa") { _orbitCamera = true; _yaw = yaw; _pitch = pitch; _dist = dist; return $"ok cam externa yaw {yaw} pitch {pitch} dist {dist}"; }
            _orbitCamera = false;
            Vista.IrParaMotorista();
            return "ok cam motorista";
        }

        // bench: sem vsync (com vsync o tempo de quadro sai em degraus e esconde o custo; E0c).
        // refreshEveryS > 0: refaz a sonda exterior nesse intervalo, como o ônibus andando (19.3: a cada ~25 m, ~2 s a 45 km/h).
        static IEnumerator<float> Frames(float seconds, bool noVsync, float refreshEveryS = 0, bool withSh = false)
        {
            int vs = QualitySettings.vSyncCount, target = Application.targetFrameRate;
            var ms = new List<float>();
            try
            {
                if (noVsync) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1; yield return 2f; }
                float end = Time.realtimeSinceStartup + seconds, nextRefresh = 0;
                while (Time.realtimeSinceStartup < end)
                {
                    if (refreshEveryS > 0 && Time.realtimeSinceStartup >= nextRefresh) { if (withSh) ExtraProbes.ForceRefresh(); else ExtraProbes.RefreshExterior(); nextRefresh = Time.realtimeSinceStartup + refreshEveryS; }
                    ms.Add(Time.unscaledDeltaTime * 1000f);
                    yield return 0f;
                }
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
            return $"fl {R("fl")} fr {R("fr")} rl {R("rl")} rr {R("rr")} ponteiro {R("PntSpeedQueGira")}";
        }

        static string WheelPositions()
        {
            var root = Veiculo.Raiz;
            if (root == null) return "-";
            var sb = new StringBuilder();
            foreach (var pivot in root.GetComponentsInChildren<Transform>(true).Where(t => t.name is "fl" or "fr" or "rl" or "rr" or "VolanteQueGira" or "PntSpeedQueGira"))
            {
                var node = pivot.childCount > 0 ? pivot.GetChild(0) : null;
                var r = node != null ? node.GetComponentInChildren<Renderer>() : null;
                string L(Vector3 w) => root.InverseTransformPoint(w).ToString("F3");
                sb.Append($" | {pivot.name}: pivo {L(pivot.position)} no '{node?.name ?? "-"}' origem {(node != null ? L(node.position) : "-")} centro malha {(r != null ? L(r.bounds.center) : "-")}");
            }
            return sb.ToString();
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
            if (result != null) { Reply(AnimationReport(result)); Object.Destroy(result); }
        }

        static string AnimationReport(GameObject root)
        {
            var sb = new StringBuilder("animacao:");
            sb.Append($" Animator {root.GetComponentsInChildren<Animator>(true).Length}");
            var animations = root.GetComponentsInChildren<Animation>(true);
            sb.Append($", Animation {animations.Length}");
            foreach (var anim in animations)
            {
                var states = new List<AnimationState>();
                var e = anim.GetEnumerator();
                while (e.MoveNext()) { var st = e.Current?.TryCast<AnimationState>(); if (st != null) states.Add(st); }
                sb.Append($" || {anim.name}: {states.Count} clipe(s), clip padrão {(anim.clip != null ? anim.clip.name : "-")}");
                foreach (var st in states)
                {
                    var c = st.clip;
                    sb.Append($" | {st.name} {(c != null ? $"{c.length:F2} s legacy {c.legacy} empty {c.empty}" : "sem clip")}");
                }
                foreach (var st in states)
                {
                    var before = Pose(root);
                    st.enabled = true; st.weight = 1; st.speed = 0;
                    foreach (var t in new[] { 0.25f, 0.5f })
                    {
                        st.normalizedTime = t;
                        anim.Sample();
                        sb.Append($" | {st.name} em {t:F2}: {Pose(root)}");
                    }
                    sb.Append($" (antes {before})");
                    st.enabled = false;
                }
            }
            return sb.ToString();
        }

        static string Pose(GameObject root)
        {
            var parts = new List<string>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name is "ponteiro" or "porta" or "bezier")
                    parts.Add($"{t.name} pos {t.localPosition.x:F2},{t.localPosition.y:F2},{t.localPosition.z:F2} rot {t.localEulerAngles.x:F1},{t.localEulerAngles.y:F1},{t.localEulerAngles.z:F1}");
            return string.Join("; ", parts);
        }

        static string FindNodes(string part)
        {
            if (string.IsNullOrEmpty(part)) return "nos: informe um trecho do nome";
            var found = new List<string>();
            foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
            {
                if (t == null || t.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) < 0 || !t.gameObject.scene.IsValid()) continue;
                var path = t.name;
                for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
                var e = t.localEulerAngles; var lp = t.localPosition;
                found.Add($"{path} ativo {t.gameObject.activeInHierarchy} pos {lp.x:F2},{lp.y:F2},{lp.z:F2} rot {e.x:F1},{e.y:F1},{e.z:F1}");
                if (found.Count >= 12) break;
            }
            return $"nos '{part}': " + (found.Count == 0 ? "nenhum" : string.Join(" | ", found));
        }

        static string AnimationsReport()
        {
            var parts = new List<string>();
            foreach (var anim in Resources.FindObjectsOfTypeAll<Animation>())
            {
                if (anim == null || !anim.gameObject.scene.IsValid()) continue;
                parts.Add($"{anim.name}: ativo {anim.gameObject.activeInHierarchy} enabled {anim.enabled} playAutomatically {anim.playAutomatically} tocando {anim.isPlaying} clipe {(anim.clip != null ? anim.clip.name : "-")}");
            }
            return "anims: " + (parts.Count == 0 ? "nenhum" : string.Join(" | ", parts));
        }

        static IEnumerator<float> GearProbe(int gear)
        {
            string Before() => $"marcha {Veiculo.Cambio.Marcha} ({Veiculo.Cambio.MarchaTexto}) manual {Veiculo.Cambio.Manual} automatizado {Veiculo.Cambio.Automatizado} " +
                               $"v {Veiculo.VelocidadeKmh:F1} motor {Veiculo.Motor.Ligado} freio {Veiculo.Pedais.Freio:F2} re {Veiculo.Luzes.Re}";
            var start = Before();
            // No câmbio manual o Comandos.Marcha não age (retorna false); a marcha vem da Conducao, pedida todo quadro.
            bool ok = Comandos.Marcha(gear);
            float end = Time.realtimeSinceStartup + 1.5f;
            try
            {
                while (Time.realtimeSinceStartup < end)
                {
                    if (!ok) Conducao.Marcha("ExtraLab", gear);
                    yield return 0f;
                }
                Reply($"marcha {gear}: Comandos {(ok ? "agiu" : "não age (manual), pedida pela Conducao")} | antes {start} | depois {Before()} | rig {Rig.PartLines().Replace("\n", " | ")}");
            }
            finally { Conducao.Soltar("ExtraLab"); }
        }

        static string VehicleCommand(string what, string arg)
        {
            switch (what)
            {
                case "seta": if (arg == "esq") Comandos.SetaEsquerda(); else Comandos.SetaDireita(); break;
                case "alerta": Comandos.PiscaAlerta(); break;
                case "farol": if (arg == "alto") Comandos.FarolAlto(); else Comandos.FarolBaixo(); break;
                case "eletrica": Comandos.Eletrica(arg != "0"); break;
                case "motor": Comandos.Motor(arg != "0"); break;
                case "portas": Comandos.TodasAsPortas(); break;
                case "freiomao": Comandos.FreioDeMao(); break;
                default: return "cmd: seta esq|dir, alerta, farol baixo|alto, eletrica 0|1, motor 0|1, portas, freiomao (marcha: comando marcha N)";
            }
            return $"ok cmd {what} {arg}";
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
