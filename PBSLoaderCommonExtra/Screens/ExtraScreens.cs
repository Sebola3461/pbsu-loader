using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Screens;
using PBSLoaderCommonExtra.State;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace PBSLoaderCommonExtra.Screens;

/// <summary>Telas do painel: roda o script Lua de cada <c>[[tela]]</c> e põe a imagem na malha como emissão.</summary>
internal sealed class ExtraScreens
{
    const float RetrySeconds = 1f;
    const float GiveUpSeconds = 20f;
    static readonly int BaseTextureId = Shader.PropertyToID("_baseColorTexture");
    static readonly int EmissiveTextureId = Shader.PropertyToID("_emissiveTexture");
    static readonly int EmissiveId = Shader.PropertyToID("_emissiveFactor");

    sealed class Screen
    {
        public ScreenSection Section = null!;
        public ScreenCanvas Canvas = null!;
        public ScreenScript Script = null!;
        public Texture2D Texture = null!;
        public float Next;
        public bool ErrorLogged;
    }

    readonly MelonLogger.Instance _log;
    readonly ExtraBusState _state;
    readonly List<Screen> _screens = new();
    PackageManifest? _manifest;
    bool _bound;
    float _since, _nextTry;

    public ExtraScreens(MelonLogger.Instance log, ExtraBusState state)
    {
        _log = log;
        _state = state;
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
        }
    }

    bool TryBind()
    {
        if (_manifest is null || Time.unscaledTime < _nextTry || Veiculo.Raiz == null) return false;
        _nextTry = Time.unscaledTime + RetrySeconds;
        if (_manifest.Screens is not { Count: > 0 } sections) { _bound = true; return true; }

        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in Veiculo.Raiz.GetComponentsInChildren<Transform>(true)) nodes.TryAdd(t.name, t);
        bool all = true;
        foreach (ScreenSection section in sections) all &= nodes.ContainsKey(Key(section.Node));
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
            var screen = new Screen
            {
                Section = section,
                Canvas = canvas,
                Script = new ScreenScript(section.Script, code, canvas, _state.Session!.Registry),
                Texture = new Texture2D(section.WidthPx, section.HeightPx, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp },
            };
            screen.Script.Start();
            Attach(node!, screen.Texture);
            _screens.Add(screen);
        }

        _bound = true;
        _log.Msg($"painel: {_screens.Count} tela(s)");
        return true;
    }

    // O carregador do jogo troca "." por "_" nos nomes dos nós.
    static string Key(string name) => name.Replace('.', '_');

    static void Attach(Transform node, Texture2D texture)
    {
        var block = new MaterialPropertyBlock();
        foreach (Renderer renderer in node.GetComponentsInChildren<Renderer>(true))
        {
            renderer.GetPropertyBlock(block);
            block.SetTexture(BaseTextureId, texture);
            block.SetTexture(EmissiveTextureId, texture);
            block.SetColor(EmissiveId, Color.white);
            renderer.SetPropertyBlock(block);
        }
    }

    // O Piglet mantém o V do glTF (origem em cima), então a primeira linha da tela vai como primeira linha da textura
    // (conferido no jogo: com a inversão a imagem saía de cabeça para baixo).
    static void Upload(Screen screen)
    {
        screen.Texture.LoadRawTextureData(new Il2CppStructArray<byte>(screen.Canvas.Pixels));
        screen.Texture.Apply(false);
    }

    void Clear()
    {
        foreach (Screen screen in _screens) if (screen.Texture != null) UnityEngine.Object.Destroy(screen.Texture);
        _screens.Clear();
        (_manifest, _bound) = (null, false);
    }
}
