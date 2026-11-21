using System;
using System.Collections.Generic;
using System.Linq;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Extra.Runtime
{
    /// <summary>
    /// Montagens só de laboratório para medir custo (luzes do ônibus e câmeras de retrovisor). Nada aqui roda fora
    /// do lab: tudo some com "luzes 0", "espelho 0" ou no Lab.Stop.
    /// </summary>
    internal static class CostRigs
    {
        static readonly List<GameObject> _lights = new();
        static readonly List<(Camera Cam, RenderTexture Rt)> _mirrors = new();
        static GameObject _preview;
        static Material _previewMaterial;
        static Mesh _previewMesh;
        static int _every = 1;

        static (int W, int H, FullScreenMode Mode)? _originalResolution;
        static CommandBuffer _gpuLoad;
        static Camera _gpuLoadCamera;
        static int _gpuLoadTemp = Shader.PropertyToID("_ExtraLabGpuLoad");

        internal static void Stop()
        {
            Lights(0, "0", 0); Mirrors(0, 0, 0, 1, 150, "deferred"); GpuLoad(0); Resolution(0, 0);
            _noShadows = _alternate = false;
            var root = Veiculo.Raiz;
            if (root != null && _gameMirrorsSaved.Count > 0) ToggleGameMirrors(root, true);
            _gameMirrorsSaved.Clear();
        }

        internal static string Resolution(int width, int height)
        {
            if (width <= 0)
            {
                if (_originalResolution is { } o) { Screen.SetResolution(o.W, o.H, o.Mode); _originalResolution = null; return $"resolucao: volta a {o.W}x{o.H} {o.Mode}"; }
                return $"resolucao: {Screen.width}x{Screen.height} (original)";
            }
            _originalResolution ??= (Screen.width, Screen.height, Screen.fullScreenMode);
            Screen.SetResolution(width, height, FullScreenMode.Windowed);
            var max = Screen.currentResolution;
            return $"resolucao: pedida {width}x{height} em janela (aplica no próximo quadro; monitor {max.width}x{max.height})";
        }

        // Cópias de tela cheia em ida e volta: carga de banda da GPU proporcional a N, sem shader próprio.
        internal static string GpuLoad(int copies)
        {
            if (_gpuLoad != null && _gpuLoadCamera != null && !_gpuLoadCamera.WasCollected) _gpuLoadCamera.RemoveCommandBuffer(CameraEvent.AfterImageEffects, _gpuLoad);
            _gpuLoad?.Release();
            _gpuLoad = null; _gpuLoadCamera = null;
            if (copies <= 0) return "gpu: 0";
            var cam = Vista.Camera;
            if (cam == null) return "gpu: sem câmera do jogo";
            var cb = new CommandBuffer { name = "extra/lab_gpu" };
            cb.GetTemporaryRT(_gpuLoadTemp, -1, -1, 0, FilterMode.Bilinear, cam.allowHDR ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32);
            for (int i = 0; i < copies; i++)
            {
                cb.Blit(BuiltinRenderTextureType.CameraTarget, _gpuLoadTemp);
                cb.Blit(_gpuLoadTemp, BuiltinRenderTextureType.CameraTarget);
            }
            cb.ReleaseTemporaryRT(_gpuLoadTemp);
            cam.AddCommandBuffer(CameraEvent.AfterImageEffects, cb);
            _gpuLoad = cb; _gpuLoadCamera = cam;
            return $"gpu: {copies} ida e volta de tela cheia ({cam.pixelWidth}x{cam.pixelHeight}) em {cam.name}";
        }

        static bool _noShadows, _alternate;
        static int _turn;

        internal static void Frame()
        {
            SampleGameMirrors();
            if (_mirrors.Count == 0 || Time.frameCount % _every != 0) return;
            // Sem sombra só nesta câmera: a distância de sombra é global, então vale só durante o Render manual.
            float shadowDistance = QualitySettings.shadowDistance;
            if (_noShadows) QualitySettings.shadowDistance = 0;
            try
            {
                if (_alternate) { var cam = _mirrors[_turn++ % _mirrors.Count].Cam; if (cam != null && !cam.WasCollected) cam.Render(); }
                else foreach (var (cam, _) in _mirrors) if (cam != null && !cam.WasCollected) cam.Render();
            }
            finally { if (_noShadows) QualitySettings.shadowDistance = shadowDistance; }
        }

        /// <summary>espelho N W H K [FAR] [deferred|forward] [sombra 0] [cull D] [alterna]</summary>
        internal static string MirrorsCommand(string[] a)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var positional = new List<string>();
            float cull = 0; bool noShadows = false, alternate = false;
            for (int i = 1; i < a.Length; i++)
            {
                if (a[i] == "sombra" && i + 1 < a.Length) noShadows = a[++i] == "0";
                else if (a[i] == "cull" && i + 1 < a.Length) float.TryParse(a[++i], System.Globalization.NumberStyles.Float, inv, out cull);
                else if (a[i] == "alterna") alternate = true;
                else positional.Add(a[i]);
            }
            int P(int i, int def) => positional.Count > i && int.TryParse(positional[i], out var v) ? v : def;
            float far = positional.Count > 4 && float.TryParse(positional[4], System.Globalization.NumberStyles.Float, inv, out var f) ? f : 150;
            string path = positional.Count > 5 ? positional[5] : "deferred";
            var reply = Mirrors(P(0, 0), P(1, 512), P(2, 256), P(3, 1), far, path);
            _noShadows = noShadows && _mirrors.Count > 0;
            _alternate = alternate && _mirrors.Count > 1;
            _turn = 0;
            string cullText = "";
            if (cull > 0 && _mirrors.Count > 0)
            {
                var distances = new float[32];
                var kept = new List<string>();
                for (int l = 0; l < 32; l++)
                {
                    string name = LayerMask.LayerToName(l);
                    if (IsGroundLayer(name)) { kept.Add($"{l}:{name}"); continue; }
                    distances[l] = cull;
                }
                foreach (var (cam, _) in _mirrors) { cam.layerCullDistances = distances; cam.layerCullSpherical = true; }
                cullText = $", cull {cull:F0} m esférico (sem corte: {(kept.Count > 0 ? string.Join(",", kept) : "nenhuma camada com nome de terreno ou estrada")})";
            }
            return reply + (_mirrors.Count > 0 ? $", sombra {(_noShadows ? "0" : "jogo")}, {(_alternate ? "alterna" : "todas por vez")}{cullText}" : "");
        }

        static bool IsGroundLayer(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (var key in new[] { "terr", "estrad", "rua", "road", "ground", "chao", "chão", "asfalt", "pista" })
                if (name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        static readonly Dictionary<IntPtr, (int Frames, int Updates0)> _gameMirrorStats = new();
        static readonly List<(Behaviour Item, bool Enabled)> _gameMirrorsSaved = new();

        static IEnumerable<Camera> GameMirrorCameras(Transform root) =>
            root.GetComponentsInChildren<Camera>(true).Where(c => c != null && (c.name.StartsWith("cam Espelho", StringComparison.OrdinalIgnoreCase)
                || c.GetComponentInParent<Il2Cpp.ativadorCamEspelho>() != null || c.GetComponent<Il2Cpp.ativadorCamEspelho>() != null));

        // Câmera ligada é renderizada pelo motor no quadro: conta os quadros em que estava ligada (o jogo pode alternar
        // enabled); o updateCount da RT é a segunda leitura.
        static void SampleGameMirrors()
        {
            if (_gameMirrorStats.Count == 0) return;
            var root = Veiculo.Raiz;
            if (root == null) return;
            foreach (var c in GameMirrorCameras(root))
                if (_gameMirrorStats.TryGetValue(c.Pointer, out var s) && c.enabled && c.gameObject.activeInHierarchy)
                    _gameMirrorStats[c.Pointer] = (s.Frames + 1, s.Updates0);
        }

        internal static IEnumerator<float> GameMirrors(string arg, Action<string> reply)
        {
            var root = Veiculo.Raiz;
            if (root == null) { reply("espelhosjogo: sem veículo"); yield break; }
            if (arg == "0" || arg == "1") { reply(ToggleGameMirrors(root, arg == "1")); yield break; }
            _gameMirrorStats.Clear();
            var cams = GameMirrorCameras(root).ToList();
            foreach (var c in cams) _gameMirrorStats[c.Pointer] = (0, c.targetTexture != null ? (int)c.targetTexture.updateCount : -1);
            int f0 = Time.frameCount;
            yield return 3f;
            int frames = Time.frameCount - f0;
            var sb = new System.Text.StringBuilder($"espelhosjogo: {cams.Count} câmera(s) em {frames} quadros");
            foreach (var c in cams)
            {
                if (c == null || c.WasCollected) continue;
                _gameMirrorStats.TryGetValue(c.Pointer, out var s);
                var rt = c.targetTexture;
                sb.Append($" || {c.name} enabled {c.enabled} ativo {c.gameObject.activeInHierarchy} rt {(rt != null ? $"{rt.name} {rt.width}x{rt.height} {rt.format}" : "-")}");
                sb.Append($" máscara 0x{c.cullingMask:X8} far {c.farClipPlane:F0} {c.actualRenderingPath} ligada em {s.Frames}/{frames} quadros");
                if (rt != null && s.Updates0 >= 0) sb.Append($", rt.updateCount +{rt.updateCount - s.Updates0}");
            }
            foreach (var at in root.GetComponentsInChildren<Il2Cpp.ativadorCamEspelho>(true))
                sb.Append($" || ativador {at.name} enabled {at.enabled} ativo {at.gameObject.activeInHierarchy} importante {at.ehEspelhoImportante} contadorFrames {at.contadorFrames} câmera {(at.cameraDoEspelhoAtual != null ? at.cameraDoEspelhoAtual.name : "-")}");
            _gameMirrorStats.Clear();
            reply(sb.ToString());
        }

        static string ToggleGameMirrors(Transform root, bool on)
        {
            if (on)
            {
                int n = 0;
                foreach (var (item, enabled) in _gameMirrorsSaved) if (item != null && !item.WasCollected) { item.enabled = enabled; n++; }
                _gameMirrorsSaved.Clear();
                return $"espelhosjogo: {n} devolvido(s)";
            }
            if (_gameMirrorsSaved.Count > 0) return "espelhosjogo: já desligados";
            // Ativadores primeiro: o Update deles religaria as câmeras.
            foreach (var at in root.GetComponentsInChildren<Il2Cpp.ativadorCamEspelho>(true)) { _gameMirrorsSaved.Add((at, at.enabled)); at.enabled = false; }
            foreach (var c in GameMirrorCameras(root)) { _gameMirrorsSaved.Add((c, c.enabled)); c.enabled = false; }
            return $"espelhosjogo: {_gameMirrorsSaved.Count} desligado(s) (ativadores e câmeras)";
        }

        static Bounds VehicleBounds(Transform root)
        {
            bool any = false; var b = new Bounds();
            foreach (var r in root.GetComponentsInChildren<Renderer>(false))
            {
                if (r == null || r.GetIl2CppType().Name == "ParticleSystemRenderer") continue;
                var wb = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var c = root.InverseTransformPoint(new Vector3((i & 1) != 0 ? wb.max.x : wb.min.x, (i & 2) != 0 ? wb.max.y : wb.min.y, (i & 4) != 0 ? wb.max.z : wb.min.z));
                    if (!any) { b = new Bounds(c, Vector3.zero); any = true; } else b.Encapsulate(c);
                }
            }
            return any ? b : new Bounds(Vector3.up * 1.5f, new Vector3(2.6f, 3f, 12f));
        }

        internal static string Lights(int count, string shadows, int resolution, string renderMode = "pixel")
        {
            foreach (var go in _lights) if (go != null && !go.WasCollected) Object.Destroy(go);
            _lights.Clear();
            if (count <= 0) return "luzes: 0";
            var root = Veiculo.Raiz;
            if (root == null) return "luzes: sem veículo";
            var b = VehicleBounds(root);
            float front = b.max.z, back = b.min.z, half = b.extents.x * 0.8f, low = b.min.y + 0.8f;
            var mode = shadows switch { "hard" => LightShadows.Hard, "soft" => LightShadows.Soft, _ => LightShadows.None };
            var down8 = Quaternion.Euler(8, 0, 0);
            var specs = new List<(Vector3 Pos, Quaternion Rot, bool Head)>
            {
                (new Vector3(-half, low, front), down8, true), (new Vector3(half, low, front), down8, true),
                (new Vector3(-half, low, back), Quaternion.Euler(0, 180, 0), false), (new Vector3(half, low, back), Quaternion.Euler(0, 180, 0), false),
                (new Vector3(-half, b.min.y + 0.4f, front), down8, false), (new Vector3(half, b.min.y + 0.4f, front), down8, false),
                (new Vector3(-half * 0.5f, low, back), Quaternion.Euler(0, 180, 0), false), (new Vector3(half * 0.5f, low, back), Quaternion.Euler(0, 180, 0), false),
            };
            for (int i = 0; i < 4; i++)
                specs.Add((new Vector3(0, b.max.y - 0.3f, Mathf.Lerp(back, front, (i + 0.5f) / 4f)), Quaternion.Euler(90, 0, 0), false));
            int made = 0, effective = 0;
            foreach (var (pos, rot, head) in specs.Take(count))
            {
                var go = new GameObject($"extra/lab_luz_{made}");
                go.transform.SetParent(root, false);
                go.transform.localPosition = pos; go.transform.localRotation = rot;
                var l = go.AddComponent<Light>();
                l.type = LightType.Spot;
                l.range = head ? 60 : 15; l.spotAngle = head ? 50 : 90; l.intensity = head ? 2 : 1;
                l.renderMode = renderMode switch { "auto" => LightRenderMode.Auto, "nao" => LightRenderMode.ForceVertex, _ => LightRenderMode.ForcePixel };
                l.shadows = mode;
                if (mode != LightShadows.None && resolution > 0) l.shadowCustomResolution = resolution;
                effective = l.shadowCustomResolution;
                _lights.Add(go);
                made++;
            }
            return $"luzes: {made} criadas, sombra {mode}, shadowCustomResolution {effective}, renderMode {(_lights.Count > 0 ? _lights[0].GetComponent<Light>().renderMode.ToString() : "-")}, pixelLightCount {QualitySettings.pixelLightCount}, " +
                   $"QualitySettings.shadows {QualitySettings.shadows}, shadowDistance {QualitySettings.shadowDistance:F0}, visíveis {VisibleLights()}/{made}";
        }

        // Caixa do alcance da luz contra o frustum da câmera do jogo: aproximação boa para o spot inteiro.
        internal static int VisibleLights()
        {
            var cam = Vista.Camera;
            if (cam == null) return -1;
            var planes = GeometryUtility.CalculateFrustumPlanes(cam);
            int n = 0;
            foreach (var go in _lights)
            {
                if (go == null || go.WasCollected) continue;
                var l = go.GetComponent<Light>();
                var t = go.transform;
                if (GeometryUtility.TestPlanesAABB(planes, new Bounds(t.position + t.forward * (l.range * 0.5f), Vector3.one * l.range))) n++;
            }
            return n;
        }

        internal static string StreetLights(int count)
        {
            var cam = Vista.Camera;
            if (cam == null) return "postes: sem câmera do jogo";
            var origin = cam.transform.position;
            var all = Object.FindObjectsOfType<Il2Cpp.luzDaRua>();
            var near = all.Where(p => p != null).OrderBy(p => Vector3.Distance(p.transform.position, origin)).Take(Math.Max(1, count));
            var sb = new System.Text.StringBuilder($"postes: {all.Length} luzDaRua");
            foreach (var p in near)
            {
                sb.Append($" || {p.name} dist {Vector3.Distance(p.transform.position, origin):F1} m ligarFake {p.ehPraLigarFake} ligarReal {p.ehPraLigarReal} sempre {p.sempreLigada}");
                sb.Append(" | fake1 ").Append(Describe(p.temLuzFake1 ? p.luzFake1 : null));
                sb.Append(" | fake2 ").Append(Describe(p.temLuzFake2 ? p.luzFake2 : null));
                var l = p.temLuzReal ? p.luzReal : null;
                sb.Append(l == null ? " | real -" : $" | real enabled {l.enabled} ativo {l.gameObject.activeInHierarchy} {l.type} {l.renderMode} intensidade {l.intensity:F2} alcance {l.range:F0} sombra {l.shadows}");
            }
            return sb.ToString();
        }

        static string Describe(GameObject go)
        {
            if (go == null) return "-";
            var parts = new List<string> { $"self {go.activeSelf} hier {go.activeInHierarchy}" };
            foreach (var c in go.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                string type = c.GetIl2CppType().Name;
                if (type == "Transform") continue;
                var r = c.TryCast<Renderer>();
                if (r != null)
                {
                    var m = r.sharedMaterial;
                    type += $"({c.gameObject.name}: enabled {r.enabled} isVisible {r.isVisible} shader {(m != null ? m.shader.name : "-")} fila {(m != null ? m.renderQueue : -1)})";
                }
                else
                {
                    var b = c.TryCast<Behaviour>();
                    if (b != null) type += $"({c.gameObject.name}: enabled {b.enabled})";
                }
                parts.Add(type);
            }
            return string.Join(", ", parts);
        }

        internal static string Mirrors(int count, int width, int height, int every, float far, string path)
        {
            foreach (var (cam, rt) in _mirrors)
            {
                if (cam != null && !cam.WasCollected) Object.Destroy(cam.gameObject);
                if (rt != null && !rt.WasCollected) { rt.Release(); Object.Destroy(rt); }
            }
            _mirrors.Clear();
            Preview(false);
            if (count <= 0) return "espelho: 0";
            var root = Veiculo.Raiz;
            var game = Vista.Camera;
            if (root == null || game == null) return "espelho: sem veículo ou câmera";
            _every = Math.Max(1, every);
            var b = VehicleBounds(root);
            int mask = MirrorMask(game.cullingMask);
            var format = game.allowHDR ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
            for (int i = 0; i < Math.Min(count, 2); i++)
            {
                float side = i == 0 ? -1 : 1;
                var go = new GameObject($"extra/lab_espelho_{(i == 0 ? "esq" : "dir")}");
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(side * (b.extents.x + 0.25f), b.min.y + 2.2f, b.max.z - 0.4f);
                go.transform.localRotation = Quaternion.Euler(0, 180 + side * 10, 0);
                var rt = new RenderTexture(width, height, 16, format) { name = go.name };
                rt.Create();
                var cam = go.AddComponent<Camera>();
                cam.enabled = false;
                cam.targetTexture = rt;
                cam.nearClipPlane = 0.3f; cam.farClipPlane = far; cam.fieldOfView = 35;
                cam.cullingMask = mask;
                cam.allowHDR = game.allowHDR; cam.allowMSAA = false;
                cam.renderingPath = path == "forward" ? RenderingPath.Forward : RenderingPath.DeferredShading;
                cam.clearFlags = game.clearFlags;
                cam.depthTextureMode = DepthTextureMode.None;
                _mirrors.Add((cam, rt));
            }
            var layers = string.Join(",", Enumerable.Range(0, 32).Where(l => (mask & (1 << l)) == 0 && LayerMask.LayerToName(l) != "").Select(l => $"{l}:{LayerMask.LayerToName(l)}"));
            return $"espelho: {_mirrors.Count} câmera(s) {width}x{height} {format} a cada {_every} quadro(s), far {far}, {_mirrors[0].Cam.actualRenderingPath}, máscara 0x{mask:X8} (fora: {layers}); jogo 0x{game.cullingMask:X8}";
        }

        // Partículas: o jogo não tem camada própria para elas (só nomes do Unity); fica o filtro por nome para o mapa que tiver.
        static int MirrorMask(int gameMask)
        {
            int mask = gameMask;
            foreach (var name in new[] { "UI", "TransparentFX" })
            {
                int l = LayerMask.NameToLayer(name);
                if (l >= 0) mask &= ~(1 << l);
            }
            for (int l = 0; l < 32; l++)
                if (LayerMask.LayerToName(l).IndexOf("partic", StringComparison.OrdinalIgnoreCase) >= 0) mask &= ~(1 << l);
            return mask;
        }

        internal static string Preview(bool on)
        {
            if (_preview != null && !_preview.WasCollected) Object.Destroy(_preview);
            if (_previewMaterial != null && !_previewMaterial.WasCollected) Object.Destroy(_previewMaterial);
            if (_previewMesh != null && !_previewMesh.WasCollected) Object.Destroy(_previewMesh);
            _preview = null; _previewMaterial = null; _previewMesh = null;
            if (!on) return "espelho ver: 0";
            var game = Vista.Camera;
            if (_mirrors.Count == 0 || game == null) return "espelho ver: sem espelho";
            var shader = Shader.Find("Unlit/Texture") ?? Shader.Find("UI/Default") ?? Shader.Find("Sprites/Default");
            if (shader == null) return "espelho ver: sem shader unlit no jogo";
            // Quad montado à mão: o CreatePrimitive traria um collider, e o módulo de física não está referenciado.
            _preview = new GameObject("extra/lab_espelho_ver");
            var mesh = new Mesh
            {
                vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(-0.5f, 0.5f, 0), new Vector3(0.5f, 0.5f, 0) },
                uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) },
                triangles = new[] { 0, 2, 1, 2, 3, 1 },
            };
            _preview.AddComponent<MeshFilter>().sharedMesh = _previewMesh = mesh;
            _preview.AddComponent<MeshRenderer>();
            _preview.transform.SetParent(game.transform, false);
            _preview.transform.localPosition = new Vector3(0, 0.25f, 1.2f);
            var rt = _mirrors[0].Rt;
            _preview.transform.localScale = new Vector3(0.6f * rt.width / rt.height, 0.6f, 1);
            var r = _preview.GetComponent<MeshRenderer>();
            r.sharedMaterial = _previewMaterial = new Material(shader) { mainTexture = rt };
            r.shadowCastingMode = ShadowCastingMode.Off;
            return $"espelho ver: 1 ({shader.name})";
        }
    }
}
