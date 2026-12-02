using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Screens;
using PBSLoaderCommonExtra.Core.State.Expressions;
using PBSLoaderCommonExtra.State;
using PBSLoaderCommonUtils.Linhas;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace PBSLoaderCommonExtra.Screens;

/// <summary>Telas do painel: roda o script Lua de cada <c>[[tela]]</c> e põe a imagem na malha como emissão.</summary>
internal sealed class ExtraScreens
{
    const float RetrySeconds = 1f;
    const float GiveUpSeconds = 20f;
    static readonly int BaseTextureId = Shader.PropertyToID("_baseColorTexture");
    static readonly int BaseTextureStId = Shader.PropertyToID("_baseColorTexture_ST");
    static readonly int BaseColorId = Shader.PropertyToID("_baseColorFactor");
    static readonly int EmissiveTextureId = Shader.PropertyToID("_emissiveTexture");
    static readonly int EmissiveTextureStId = Shader.PropertyToID("_emissiveTexture_ST");
    static readonly int EmissiveId = Shader.PropertyToID("_emissiveFactor");
    static readonly int EmissiveStrengthId = Shader.PropertyToID("_emissiveStrength");
    static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    static readonly int MainTexStId = Shader.PropertyToID("_MainTex_ST");
    static readonly int MainColorId = Shader.PropertyToID("_Color");
    static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    sealed class Screen
    {
        public ScreenSection Section = null!;
        public ScreenCanvas Canvas = null!;
        public ScreenScript Script = null!;
        public Texture2D Texture = null!;
        public Renderer[] Renderers = Array.Empty<Renderer>();
        public float Next;
        public bool ErrorLogged;
    }

    sealed class CameraMonitor
    {
        public MonitorSection Section = null!;
        public Expression When = null!;
        public Camera Camera = null!;
        public GameObject Holder = null!;
        public RenderTexture Target = null!;
        public Renderer[] Renderers = Array.Empty<Renderer>();
        public float Next;
        public bool? LastActive;
    }

    readonly MelonLogger.Instance _log;
    readonly ExtraBusState _state;
    readonly List<Screen> _screens = new();
    readonly List<CameraMonitor> _monitors = new();
    PackageManifest? _manifest;
    bool _bound;
    float _since, _nextTry;

    public ExtraScreens(MelonLogger.Instance log, ExtraBusState state)
    {
        _log = log;
        _state = state;
    }

    static RouteSnapshot ReadRoute()
    {
        string name = Linha.Nome ?? "";
        string current = Linha.ParadaAtual?.Nome ?? "";
        var next = Linha.ProximaParada;
        string nextName = next?.Nome ?? "";
        double dist = next is not null && Veiculo.Raiz != null ? Vector3.Distance(next.Posicao, Veiculo.Raiz.position) : -1;
        return new RouteSnapshot(name, current, nextName, dist, Passageiros.ABordo, Letreiro.Indice);
    }

    public void OnVehicleChanged() => Clear();

    /// <summary>Evento de um botão: vai para <c>ao_evento</c> de todas as telas, que redesenham na hora.</summary>
    public void OnButtonEvent(string name)
    {
        foreach (Screen screen in _screens)
        {
            screen.Script.Event(name);
            screen.Next = 0;
        }
    }

    public void Tick()
    {
        if (_state.Session is null || _state.Manifest is not { } manifest)
        {
            if (_bound || _manifest is not null) Clear();
            return;
        }

        if (!ReferenceEquals(manifest, _manifest)) { Clear(); _manifest = manifest; _since = Time.unscaledTime; }
        if (!_bound && !TryBind()) return;

        foreach (Screen screen in _screens)
        {
            if (Time.unscaledTime < screen.Next) continue;
            screen.Next = Time.unscaledTime + 1f / (float)screen.Section.RefreshHz;
            screen.Script.Draw();
            if (screen.Script.Error is { } error && !screen.ErrorLogged)
            {
                screen.ErrorLogged = true;
                _log.Error($"tela \"{screen.Section.Node}\": {error}");
            }

            Upload(screen);
            EnsureScreenVisible(screen);
        }

        UpdateMonitors();
    }

    void UpdateMonitors()
    {
        if (_monitors.Count == 0 || _state.Session is null) return;
        IReadOnlyList<double> values = _state.Session.Registry.Values;
        foreach (CameraMonitor monitor in _monitors)
        {
            if (monitor.Camera == null || monitor.Target == null) continue;
            bool active = monitor.When.IsTrue(values);
            if (monitor.LastActive != active)
            {
                monitor.LastActive = active;
                ApplyMonitorState(monitor, active);
                monitor.Next = 0;
            }
            if (!active || Time.unscaledTime < monitor.Next) continue;
            monitor.Next = Time.unscaledTime + 1f / (float)monitor.Section.RefreshHz;
            monitor.Camera.Render();
        }
    }

    static void ApplyMonitorState(CameraMonitor monitor, bool active)
    {
        Color color = active ? Color.white : Color.black;
        Vector4 st = monitor.Section.FlipHorizontal ? new Vector4(-1f, 1f, 1f, 0f) : new Vector4(1f, 1f, 0f, 0f);
        ApplyTextureToRenderers(monitor.Renderers, monitor.Target, color, st);
    }

    bool TryBind()
    {
        if (_manifest is null || Time.unscaledTime < _nextTry || Veiculo.Raiz == null) return false;
        _nextTry = Time.unscaledTime + RetrySeconds;
        IReadOnlyList<ScreenSection> sections = _manifest.Screens ?? Array.Empty<ScreenSection>();
        IReadOnlyList<MonitorSection> monitors = _manifest.Monitors ?? Array.Empty<MonitorSection>();
        if (sections.Count == 0 && monitors.Count == 0) { _bound = true; return true; }

        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in Veiculo.Raiz.GetComponentsInChildren<Transform>(true)) nodes.TryAdd(t.name, t);
        bool all = true;
        foreach (ScreenSection section in sections) all &= nodes.ContainsKey(Key(section.Node));
        foreach (MonitorSection mon in monitors) all &= nodes.ContainsKey(Key(mon.ScreenNode)) && nodes.ContainsKey(Key(mon.CameraNode));
        if (!all && Time.unscaledTime - _since < GiveUpSeconds) return false;

        string packageDirectory = Path.GetDirectoryName(Veiculo.Pasta.TrimEnd('/', '\\'))!;
        foreach (ScreenSection section in sections)
        {
            if (!nodes.TryGetValue(Key(section.Node), out Transform? node)) { _log.Warning($"tela \"{section.Node}\": nó não está no modelo"); continue; }
            string code;
            try
            {
                code = File.ReadAllText(Path.Combine(packageDirectory, section.Script));
            }
            catch (IOException e)
            {
                _log.Error($"tela \"{section.Node}\": script ilegível ({e.Message})");
                continue;
            }

            var canvas = new ScreenCanvas(section.WidthPx, section.HeightPx);
            Renderer[] renderers = node!.GetComponentsInChildren<Renderer>(true);
            var screen = new Screen
            {
                Section = section,
                Canvas = canvas,
                Script = new ScreenScript(section.Script, code, canvas, _state.Session!.Registry, ReadRoute),
                Texture = new Texture2D(section.WidthPx, section.HeightPx, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp },
                Renderers = renderers,
            };
            screen.Script.Start();
            Attach(renderers, screen.Texture);
            string shaderName = renderers.Length > 0 && renderers[0] != null && renderers[0].sharedMaterial != null && renderers[0].sharedMaterial.shader != null
                ? renderers[0].sharedMaterial.shader.name : "(nenhum)";
            _log.Msg($"tela \"{section.Node}\": {renderers.Length} renderer(s), shader={shaderName}");
            _screens.Add(screen);
        }

        foreach (MonitorSection section in monitors)
        {
            if (!nodes.TryGetValue(Key(section.ScreenNode), out Transform? screenNode)) { _log.Warning($"monitor \"{section.ScreenNode}\": tela não encontrada"); continue; }
            if (!nodes.TryGetValue(Key(section.CameraNode), out Transform? camNode)) { _log.Warning($"monitor \"{section.CameraNode}\": câmera não encontrada"); continue; }
            if (Expression.Compile(section.When, _state.Session!.Registry, out _) is not { } expr) continue;

            var rt = new RenderTexture(section.WidthPx, section.HeightPx, 16)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "ExtraMonitor_" + section.ScreenNode,
            };
            var holder = new GameObject("ExtraMonitorCam");
            holder.transform.SetParent(camNode, false);
            holder.transform.localPosition = Vector3.zero;
            holder.transform.localRotation = Quaternion.identity;
            Camera cam = holder.AddComponent<Camera>();
            cam.enabled = false;
            cam.targetTexture = rt;
            cam.fieldOfView = (float)section.FovDeg;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 150f;
            if (Camera.main is { } main)
            {
                cam.cullingMask = main.cullingMask;
                cam.clearFlags = main.clearFlags;
                cam.backgroundColor = main.backgroundColor;
            }

            var monitor = new CameraMonitor
            {
                Section = section,
                When = expr,
                Camera = cam,
                Holder = holder,
                Target = rt,
                Renderers = screenNode!.GetComponentsInChildren<Renderer>(true),
            };
            ApplyMonitorState(monitor, false);
            _monitors.Add(monitor);
        }

        _bound = true;
        _log.Msg($"painel: {_screens.Count} tela(s), {_monitors.Count} monitor(es)");
        return true;
    }

    // O carregador do jogo troca "." por "_" nos nomes dos nós.
    static string Key(string name) => name.Replace('.', '_');

    static void Attach(Renderer[] renderers, Texture2D texture) =>
        ApplyTextureToRenderers(renderers, texture, Color.white, new Vector4(1f, 1f, 0f, 0f));

    static void ApplyTextureToRenderers(Renderer[] renderers, Texture texture, Color color, Vector4 st)
    {
        var block = new MaterialPropertyBlock();
        foreach (Renderer renderer in renderers)
        {
            if (renderer == null || renderer.WasCollected) continue;
            renderer.enabled = true;
            renderer.GetPropertyBlock(block);
            block.SetTexture(BaseTextureId, texture);
            block.SetTexture(EmissiveTextureId, texture);
            block.SetVector(BaseTextureStId, st);
            block.SetVector(EmissiveTextureStId, st);
            block.SetColor(BaseColorId, color);
            block.SetColor(EmissiveId, color);
            block.SetFloat(EmissiveStrengthId, 1f);
            block.SetTexture(MainTexId, texture);
            block.SetTexture(EmissionMapId, texture);
            block.SetVector(MainTexStId, st);
            block.SetColor(MainColorId, color);
            block.SetColor(EmissionColorId, color);
            renderer.SetPropertyBlock(block);
        }
    }

    static void EnsureScreenVisible(Screen screen)
    {
        // O jogo pode esconder nós chamados _cockpit_panel_* ou trocar o material quando o farol alterna;
        // reaplicar garante que a tela Lua continue sempre visível.
        foreach (Renderer renderer in screen.Renderers)
        {
            if (renderer == null) continue;
            if (!renderer.enabled) renderer.enabled = true;
        }
    }

    // O Piglet mantém o V do glTF (origem em cima), então a primeira linha da tela vai como primeira linha da textura
    // (conferido no jogo: com a inversão a imagem saía de cabeça para baixo).
    static void Upload(Screen screen)
    {
        screen.Texture.LoadRawTextureData(new Il2CppStructArray<byte>(screen.Canvas.Pixels));
        screen.Texture.Apply(false);
    }

    public void Reload() => Clear();

    void Clear()
    {
        foreach (Screen screen in _screens) if (screen.Texture != null) UnityEngine.Object.Destroy(screen.Texture);
        _screens.Clear();
        foreach (CameraMonitor monitor in _monitors)
        {
            if (monitor.Camera != null) monitor.Camera.targetTexture = null;
            if (monitor.Holder != null) UnityEngine.Object.Destroy(monitor.Holder);
            if (monitor.Target != null)
            {
                monitor.Target.Release();
                UnityEngine.Object.Destroy(monitor.Target);
            }
        }
        _monitors.Clear();
        (_manifest, _bound) = (null, false);
    }
}
