using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using PBSLoaderCommonUtils.Mundo;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Extra.Runtime
{
    /// <summary>
    /// Reflexo e luz difusa do conteúdo Extra (DESENHO 7.6 e 19.3). A sonda global do jogo sai preta; sem isto metal,
    /// verniz e vidro ficam escuros. Duas sondas presas ao ônibus, refeitas só quando o mundo muda (deslocamento, hora,
    /// clima), e o SH de cada uma entregue só aos renderers do Extra (CustomProvided).
    /// </summary>
    internal static class ExtraProbes
    {
        // 19.3: a interior só precisa de novo com a luz que entra mudando; a exterior acompanha o ônibus.
        const float InteriorHourStep = 0.5f, ExteriorMoveM = 25f, ExteriorMinIntervalS = 2f;
        // O SH custa uma espera da GPU (o jogo não tem leitura assíncrona). A luz difusa depende do céu, quase nada do
        // quarteirão: ele só é refeito com hora ou clima novo, ou bem mais longe que o reflexo.
        const float ShMoveM = 300f;
        // O reflexo no ônibus vem do que está perto; o corte curto tira da sonda a maior parte da cena (o custo dela).
        const float ExteriorFarM = 200f;
        // Outro mod pode regravar o MaterialPropertyBlock do renderer; o SH guardado volta a cada intervalo (barato).
        const float ShReapplyS = 2f;
        const int ProbeSize = 128, ShSize = 16;

        sealed class Probe
        {
            internal string Name;
            internal GameObject Go;
            internal ReflectionProbe Probe_;
            internal Transform Anchor;
            internal float[] Sh;            // 28 floats (ShProjection)
            internal int RenderId = -1;
            internal Vector3 LastPos, LastShPos;
            internal float LastShHour = -100;
            internal string LastShWeather = "";
            internal float LastHour = -100, LastTime = -100;
            internal string LastWeather = "";
            internal bool Interior;
            internal RenderTexture ShTex;   // 7x1 no layout unity_SHAr..SHC, caminho da GPU
            internal bool ShTexReady;
        }

        static Probe _inside, _outside;
        static readonly List<(Renderer R, bool Interior)> _renderers = new();
        static readonly Dictionary<IntPtr, (ReflectionProbeUsage Reflection, LightProbeUsage Light, Transform Anchor)> _originals = new();
        static float _nextReapply;
        static MaterialPropertyBlock _mpb;

        // SH lido do cubemap que a própria sonda já renderizou, num mip de 16 px (já filtrado, bom para difuso): uma
        // face por quadro, sem renderizar a cena de novo.
        // As seis faces vão para um atlas na GPU e o atlas é lido uma vez só, dois quadros depois: o ReadPixels espera
        // a GPU terminar o que está na fila, e uma espera por sonda custa muito menos que uma por face.
        const int ReadDelayFrames = 2;
        static RenderTexture _shAtlas;
        static Texture2D _shRead;
        static Probe _shTarget;
        static int _shReadAtFrame = -1;
        static Task<float[]> _shTask;
        static readonly Queue<Probe> _shQueue = new();

        // Com o Extra/SHProject no bundle, o SH sai do cubemap direto na GPU (contrato-materiais): um Blit por sonda,
        // nenhuma leitura. Sem ele, fica o caminho do atlas acima.
        static Material _shProject;
        internal static bool GpuSh => _shProject != null && !ForceCpuSh;
        /// <summary>Lab: força o caminho da CPU mesmo com o Extra/SHProject no bundle (A/B de custo).</summary>
        internal static bool ForceCpuSh;
        static readonly int ExtraShId = Shader.PropertyToID("_ExtraSH"), UseShTexId = Shader.PropertyToID("_ExtraUseSHTex");

        // Custo no thread principal do que este módulo faz (a renderização das faces da sonda não entra: vai no bench).
        static readonly Stopwatch _sw = new();
        static double _msTotal, _msMax; static int _frames;

        internal static int ExteriorMask { get; private set; } = ~0;
        internal static bool Active => _outside != null;

        internal static void Start(IEnumerable<(Renderer, bool)> renderers)
        {
            Stop();
            var root = Veiculo.Raiz;
            if (root == null) return;
            _renderers.AddRange(renderers);
            if (_renderers.Count == 0) return;

            var all = LocalBounds(root, _renderers.Select(r => r.R));
            var inner = _renderers.Any(r => r.Interior) ? LocalBounds(root, _renderers.Where(r => r.Interior).Select(r => r.R)) : Shrink(all, 0.8f);
            ExteriorMask = MaskWithoutVehicle(root);

            // Exterior acima do teto, para a câmera da sonda não ver o próprio ônibus por dentro; caixa só para escolher
            // quem usa a sonda (sem projeção em caixa: o entorno é longe).
            _outside = MakeProbe("extra/sonda_exterior", root, new Vector3(all.center.x, all.max.y + 0.4f, all.center.z), all.size + Vector3.one * 2f,
                                 boxProjection: false, importance: 1, mask: ExteriorMask, interior: false);
            _inside = MakeProbe("extra/sonda_interior", root, inner.center, inner.size, boxProjection: true, importance: 2, mask: ~0, interior: true);

            _mpb ??= new MaterialPropertyBlock();
            foreach (var (r, interior) in _renderers)
            {
                if (r == null || r.WasCollected) continue;
                if (!_originals.ContainsKey(r.Pointer)) _originals[r.Pointer] = (r.reflectionProbeUsage, r.lightProbeUsage, r.probeAnchor);
                r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                r.probeAnchor = interior ? _inside.Anchor : _outside.Anchor;
            }
            EnsureShCapture();
            Refresh(_outside, force: true);
            Refresh(_inside, force: true);
        }

        internal static void Stop()
        {
            foreach (var p in new[] { _inside, _outside })
            {
                if (p?.Go != null && !p.Go.WasCollected) Object.Destroy(p.Go);
                if (p?.ShTex != null && !p.ShTex.WasCollected) { p.ShTex.Release(); Object.Destroy(p.ShTex); }
            }
            _inside = _outside = null;
            // O bloco fica como está (pode ter dados de outro mod); sem CustomProvided, o SH dele deixa de valer.
            foreach (var (r, _) in _renderers)
                if (r != null && !r.WasCollected && _originals.TryGetValue(r.Pointer, out var o))
                {
                    r.reflectionProbeUsage = o.Reflection; r.lightProbeUsage = o.Light; r.probeAnchor = o.Anchor;
                    r.GetPropertyBlock(_mpb);
                    _mpb.SetFloat(UseShTexId, 0);
                    r.SetPropertyBlock(_mpb);
                }
            _renderers.Clear();
            _originals.Clear();
            _shQueue.Clear();
            _shTarget = null; _shReadAtFrame = -1; _shTask = null;
        }

        static Probe MakeProbe(string name, Transform root, Vector3 localCenter, Vector3 size, bool boxProjection, int importance, int mask, bool interior)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.localPosition = localCenter;
            var p = go.AddComponent<ReflectionProbe>();
            p.mode = ReflectionProbeMode.Realtime;
            p.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            // Uma face por quadro em cada refresh: o pico fica em ~1/6 do custo da sonda inteira.
            p.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            p.resolution = ProbeSize; p.hdr = true; p.size = size; p.boxProjection = boxProjection;
            p.importance = importance; p.cullingMask = mask; p.farClipPlane = interior ? 50f : ExteriorFarM; p.nearClipPlane = 0.1f;
            p.clearFlags = ReflectionProbeClearFlags.Skybox;
            return new Probe { Name = name, Go = go, Probe_ = p, Anchor = go.transform, Interior = interior };
        }

        internal static void Frame()
        {
            if (_outside == null) return;
            _sw.Restart();
            try
            {
                Refresh(_outside, force: false);
                Refresh(_inside, force: false);
                StepSh();
                if (Time.realtimeSinceStartup >= _nextReapply)
                {
                    _nextReapply = Time.realtimeSinceStartup + ShReapplyS;
                    foreach (var p in new[] { _outside, _inside })
                        if (p?.ShTexReady == true) ApplyShTexture(p);
                        else if (p?.Sh != null) ApplySh(p);
                }
            }
            finally
            {
                _sw.Stop();
                double ms = _sw.Elapsed.TotalMilliseconds;
                _msTotal += ms; _frames++; if (ms > _msMax) _msMax = ms;
            }
        }

        static void Refresh(Probe p, bool force)
        {
            if (p?.Probe_ == null || p.Probe_.WasCollected) return;
            float now = Time.realtimeSinceStartup;
            if (!force)
            {
                if (p.RenderId >= 0 && !p.Probe_.IsFinishedRendering(p.RenderId)) return;
                // SH na fila: a sonda espera as faces serem copiadas, senão um novo render começa antes e o SH nunca a vê pronta.
                if (_shQueue.Contains(p)) return;
                bool weather = Clima.Nome != p.LastWeather;
                bool hour = Mathf.Abs(Tempo.HoraDecimal - p.LastHour) >= InteriorHourStep;
                bool moved = !p.Interior && Vector3.Distance(p.Go.transform.position, p.LastPos) >= ExteriorMoveM;
                if (!(weather || hour || moved) || now - p.LastTime < ExteriorMinIntervalS) return;
            }
            p.RenderId = p.Probe_.RenderProbe();
            p.LastPos = p.Go.transform.position; p.LastHour = Tempo.HoraDecimal; p.LastWeather = Clima.Nome; p.LastTime = now;
            bool shDue = force || GpuSh || p.Sh == null || Clima.Nome != p.LastShWeather || Mathf.Abs(Tempo.HoraDecimal - p.LastShHour) >= InteriorHourStep
                         || Vector3.Distance(p.Go.transform.position, p.LastShPos) >= ShMoveM;
            if (!shDue || _shQueue.Contains(p)) return;
            p.LastShPos = p.Go.transform.position; p.LastShHour = Tempo.HoraDecimal; p.LastShWeather = Clima.Nome;
            _shQueue.Enqueue(p);
        }

        static void EnsureShCapture()
        {
            var shader = ShaderBundle.Find("Extra/SHProject");
            _shProject = shader != null && shader.isSupported ? (_shProject != null && !_shProject.WasCollected ? _shProject : new Material(shader) { hideFlags = HideFlags.DontSave }) : null;
            if (_shAtlas != null && !_shAtlas.WasCollected) return;
            _shAtlas = new RenderTexture(ShSize * 6, ShSize, 0, RenderTextureFormat.ARGBHalf) { hideFlags = HideFlags.DontSave };
            _shRead = new Texture2D(ShSize * 6, ShSize, TextureFormat.RGBAHalf, false, true) { hideFlags = HideFlags.DontSave };
        }

        static void StepSh()
        {
            if (_shTask != null)
            {
                if (!_shTask.IsCompleted) return;
                if (_shTask.IsCompletedSuccessfully && _shTarget != null) { _shTarget.Sh = _shTask.Result; ApplySh(_shTarget); }
                else if (_shTask.IsFaulted) ExtraMod.Log.Warning("SH: " + _shTask.Exception?.GetBaseException().Message);
                _shTask = null; _shTarget = null;
            }
            if (_shTarget == null)
            {
                if (_shQueue.Count == 0) return;
                var next = _shQueue.Peek();
                if (next.Go == null || next.Go.WasCollected) { _shQueue.Dequeue(); return; }
                if (next.RenderId >= 0 && !next.Probe_.IsFinishedRendering(next.RenderId)) return;
                var cube = next.Probe_.realtimeTexture;
                if (cube == null) return;
                _shQueue.Dequeue();
                if (GpuSh) { ProjectOnGpu(next, cube); return; }
                _shTarget = next;
                int mip = Mathf.Clamp(Mathf.RoundToInt(Mathf.Log(cube.width / (float)ShSize, 2)), 0, Math.Max(0, cube.mipmapCount - 1));
                for (int f = 0; f < 6; f++) Graphics.CopyTexture(cube, f, mip, 0, 0, ShSize, ShSize, _shAtlas, 0, 0, f * ShSize, 0);
                _shReadAtFrame = Time.frameCount + ReadDelayFrames;
                return;
            }
            if (_shReadAtFrame < 0 || Time.frameCount < _shReadAtFrame) return;
            _shReadAtFrame = -1;
            var prev = RenderTexture.active;
            RenderTexture.active = _shAtlas;
            _shRead.ReadPixels(new Rect(0, 0, ShSize * 6, ShSize), 0, 0, false);
            RenderTexture.active = prev;
            var px = _shRead.GetPixels();
            var faces = SplitFaces(px);
            _shTask = Task.Run(() => ShProjection.Project(faces, ShSize));
        }

        // Atlas (6 faces lado a lado) para faces em float RGB. Vindo de RenderTexture, o GetPixels já está na ordem de
        // linhas do cubemap (linha 0 em cima): sem inverter.
        static float[][] SplitFaces(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color> px)
        {
            int w = ShSize * 6;
            var faces = new float[6][];
            for (int f = 0; f < 6; f++)
            {
                var o = new float[ShSize * ShSize * 3];
                for (int y = 0; y < ShSize; y++)
                    for (int x = 0; x < ShSize; x++)
                    {
                        var c = px[y * w + f * ShSize + x];
                        int i = (y * ShSize + x) * 3;
                        o[i] = c.r; o[i + 1] = c.g; o[i + 2] = c.b;
                    }
                faces[f] = o;
            }
            return faces;
        }

        static void ProjectOnGpu(Probe p, Texture cube)
        {
            if (p.ShTex == null || p.ShTex.WasCollected)
            {
                p.ShTex = new RenderTexture(7, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
                { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
                p.ShTex.Create();
            }
            Graphics.Blit(cube, p.ShTex, _shProject);
            if (!p.ShTexReady) { p.ShTexReady = true; ApplyShTexture(p); }
        }

        // Os renderers ficam no SH das sondas de luz do jogo: PaintCoat e Glass não leem _ExtraSH.
        static void ApplyShTexture(Probe p)
        {
            foreach (var (r, interior) in _renderers)
            {
                if (r == null || r.WasCollected || interior != p.Interior) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetTexture(ExtraShId, p.ShTex);
                _mpb.SetFloat(UseShTexId, 1);
                r.SetPropertyBlock(_mpb);
            }
        }

        static readonly string[] ShNames = { "unity_SHAr", "unity_SHAg", "unity_SHAb", "unity_SHBr", "unity_SHBg", "unity_SHBb" };

        static void ApplySh(Probe p)
        {
            var sh = p.Sh;
            foreach (var (r, interior) in _renderers)
            {
                if (r == null || r.WasCollected || interior != p.Interior) continue;
                r.GetPropertyBlock(_mpb);
                for (int i = 0; i < 6; i++) _mpb.SetVector(ShNames[i], new Vector4(sh[i * 4], sh[i * 4 + 1], sh[i * 4 + 2], sh[i * 4 + 3]));
                _mpb.SetVector("unity_SHC", new Vector4(sh[24], sh[25], sh[26], 1));
                r.SetPropertyBlock(_mpb);
                r.lightProbeUsage = LightProbeUsage.CustomProvided;
            }
        }

        static Bounds LocalBounds(Transform root, IEnumerable<Renderer> renderers)
        {
            bool any = false; var b = new Bounds();
            foreach (var r in renderers)
            {
                if (r == null || r.WasCollected) continue;
                var wb = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) != 0 ? wb.max.x : wb.min.x, (i & 2) != 0 ? wb.max.y : wb.min.y, (i & 4) != 0 ? wb.max.z : wb.min.z);
                    var local = root.InverseTransformPoint(corner);
                    if (!any) { b = new Bounds(local, Vector3.zero); any = true; } else b.Encapsulate(local);
                }
            }
            return any ? b : new Bounds(Vector3.up * 1.5f, new Vector3(2.6f, 3f, 12f));
        }

        static Bounds Shrink(Bounds b, float f) => new(b.center, b.size * f);

        // Tira da sonda exterior as camadas do próprio veículo, a não ser a 0 (Default), em que o mundo também está.
        static int MaskWithoutVehicle(Transform root)
        {
            int mask = ~0;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                if (r != null && r.gameObject.layer != 0) mask &= ~(1 << r.gameObject.layer);
            return mask;
        }

        internal static string Describe()
        {
            if (_outside == null) return "sondas: desligadas";
            string P(Probe p) => p == null ? "-" : $"{p.Name.Substring(6)} hora {p.LastHour:F2} clima '{p.LastWeather}' sh {(p.ShTexReady ? "gpu" : p.Sh != null ? $"y {p.Sh[1]:F3}/{p.Sh[5]:F3}/{p.Sh[9]:F3} const {p.Sh[3]:F3}/{p.Sh[7]:F3}/{p.Sh[11]:F3}" : "pendente")}";
            var layers = string.Join(",", Enumerable.Range(0, 32).Where(i => (ExteriorMask & (1 << i)) == 0).Select(i => $"{i}:{LayerMask.LayerToName(i)}"));
            return $"sondas: {P(_outside)} | {P(_inside)} | renderers {_renderers.Count} | fora da exterior: {layers} | thread principal media {(_frames > 0 ? _msTotal / _frames : 0):F3} ms max {_msMax:F2} ms em {_frames} quadros";
        }

        /// <summary>Lab: no mesmo quadro, projeta a sonda exterior pela GPU e pela CPU e compara os 28 valores.</summary>
        internal static string CompareSh()
        {
            var p = _outside;
            if (p?.Probe_ == null || _shProject == null) return "comparar: precisa das sondas ligadas e do Extra/SHProject";
            if (p.RenderId >= 0 && !p.Probe_.IsFinishedRendering(p.RenderId)) return "comparar: sonda renderizando, tente de novo";
            var cube = p.Probe_.realtimeTexture;
            if (cube == null) return "comparar: sonda sem textura";
            EnsureShCapture();
            ProjectOnGpu(p, cube);
            var gpuRead = new Texture2D(7, 1, TextureFormat.RGBAFloat, false, true);
            var prev = RenderTexture.active;
            try
            {
                RenderTexture.active = p.ShTex;
                gpuRead.ReadPixels(new Rect(0, 0, 7, 1), 0, 0, false);
                int mip = Mathf.Clamp(Mathf.RoundToInt(Mathf.Log(cube.width / (float)ShSize, 2)), 0, Math.Max(0, cube.mipmapCount - 1));
                for (int f = 0; f < 6; f++) Graphics.CopyTexture(cube, f, mip, 0, 0, ShSize, ShSize, _shAtlas, 0, 0, f * ShSize, 0);
                RenderTexture.active = _shAtlas;
                _shRead.ReadPixels(new Rect(0, 0, ShSize * 6, ShSize), 0, 0, false);
            }
            finally { RenderTexture.active = prev; }
            var cpu = ShProjection.Project(SplitFaces(_shRead.GetPixels()), ShSize);
            var gpx = gpuRead.GetPixels();
            Object.Destroy(gpuRead);
            var sb = new System.Text.StringBuilder("comparar (exterior, cpu | gpu):");
            double maxAbs = 0, maxRel = 0, scale = 0;
            for (int i = 0; i < 28; i++) scale = Math.Max(scale, Math.Abs(cpu[i]));
            string[] names = { "SHAr", "SHAg", "SHAb", "SHBr", "SHBg", "SHBb", "SHC" };
            for (int v = 0; v < 7; v++)
            {
                var g = gpx[v];
                float[] gv = { g.r, g.g, g.b, g.a };
                int n = v == 6 ? 3 : 4;
                sb.Append($" {names[v]}");
                for (int c = 0; c < n; c++)
                {
                    float a = cpu[v * 4 + c], b = gv[c];
                    sb.Append($" {a:F4}|{b:F4}");
                    maxAbs = Math.Max(maxAbs, Math.Abs(a - b));
                    if (Math.Abs(a) > 0.05 * scale) maxRel = Math.Max(maxRel, Math.Abs(a - b) / Math.Abs(a));
                }
                sb.Append(';');
            }
            sb.Append($" dif max {maxAbs:F5} ({100 * maxAbs / Math.Max(scale, 1e-6):F2}% do maior), rel max {100 * maxRel:F2}% nos termos > 5% do maior");
            return sb.ToString();
        }

        internal static void ResetStats() { _msTotal = 0; _msMax = 0; _frames = 0; }

        internal static void ForceRefresh()
        {
            // Forçar com a sonda ainda renderizando ou com o SH na fila misturaria faces de dois instantes no SH.
            foreach (var p in new[] { _outside, _inside })
                if (p?.Probe_ != null && !_shQueue.Contains(p) && (p.RenderId < 0 || p.Probe_.IsFinishedRendering(p.RenderId))) Refresh(p, true);
        }

        /// <summary>Refaz só o reflexo da exterior, como no deslocamento (o SH segue a própria regra de hora, clima e ShMoveM).</summary>
        internal static void RefreshExterior()
        {
            var p = _outside;
            if (p?.Probe_ == null || p.Probe_.WasCollected) return;
            if (p.RenderId >= 0 && !p.Probe_.IsFinishedRendering(p.RenderId)) return;
            if (_shQueue.Contains(p)) return;
            p.RenderId = p.Probe_.RenderProbe();
            p.LastPos = p.Go.transform.position; p.LastTime = Time.realtimeSinceStartup;
        }
    }
}
