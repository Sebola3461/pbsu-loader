using System;
using System.Collections.Generic;
using MelonLoader;
using PBSLoaderCommonExtra.Core.Interaction;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.State;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace PBSLoaderCommonExtra.Interaction;

/// <summary>
/// Botões e animações do painel de um ônibus Extra: clique com a mesma regra do jogo (<c>allowMouseClicks</c> e
/// botão esquerdo), destaque, dica com a trava, botão que afunda e nós que seguem o estado.
/// </summary>
internal sealed class ExtraInteraction
{
    /// <summary>O ônibus atual tem botões no painel: o botão esquerdo é do clique, e a câmera interna gira com o direito.</summary>
    internal static bool PanelOwnsLeftButton { get; private set; }

    // Camada "Ignore Raycast": o raycast dos botões do jogo usa máscara própria e não a vê, e os colisores são
    // gatilhos, então a física do ônibus também não.
    const int ButtonLayer = 2;
    const float RayLengthM = 8f;
    const float RetrySeconds = 1f;
    const float GiveUpSeconds = 20f;
    static readonly int EmissiveId = Shader.PropertyToID("_emissiveFactor");
    static readonly Color HoverGlow = new(0.16f, 0.3f, 0.55f, 1f);
    static readonly Color BlockedGlow = new(0.55f, 0.14f, 0.08f, 1f);

    sealed class Button
    {
        public ButtonLogic Logic = null!;
        public Transform Node = null!;
        public Vector3 BasePosition;
        public Vector3 Travel;
        public Renderer[] Renderers = Array.Empty<Renderer>();
    }

    sealed class Animated
    {
        public AnimationLogic Logic = null!;
        public Transform Node = null!;
        public Vector3 BasePosition;
        public Quaternion BaseRotation;
        public Vector3 Axis;
        public Renderer[] Renderers = Array.Empty<Renderer>();
    }

    readonly MelonLogger.Instance _log;
    readonly ExtraBusState _state;
    readonly List<Button> _buttons = new();
    readonly List<Animated> _animations = new();
    readonly List<(ClipLogic Logic, string Name)> _clips = new();
    Animation? _player;
    readonly Dictionary<IntPtr, Button> _byCollider = new();
    readonly List<GameObject> _created = new();
    MaterialPropertyBlock? _block;
    PackageManifest? _manifest;
    bool _bound;
    float _since, _nextTry;
    Button? _hover, _held;
    bool _blockedFlash;
    float _blockedUntil;
    GUIStyle? _titleStyle, _detailStyle;

    public ExtraInteraction(MelonLogger.Instance log, ExtraBusState state)
    {
        _log = log;
        _state = state;
    }

    /// <summary>Motivo pelo qual a partida está travada pelo painel, ou null (sem botão de partida, ou liberada).</summary>
    public string? StartLockReason()
    {
        foreach (Button button in _buttons)
        {
            if (button.Logic.Section.Action != GameAction.Start) continue;
            ButtonCheck check = button.Logic.Check();
            if (!check.Allowed) return check.Reason;
        }

        return null;
    }

    /// <summary>Um botão com <c>evento</c> foi usado (a trava deixou).</summary>
    public event Action<string>? ButtonEvent;

    public void OnVehicleChanged()
    {
        Clear();
        _since = Time.unscaledTime;
        _nextTry = 0;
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

        float dt = Time.deltaTime;
        UpdatePointer();
        foreach (Button button in _buttons)
            if (button.Node != null) button.Node.localPosition = button.BasePosition + button.Travel * (float)button.Logic.Step(dt);
        foreach (Animated animated in _animations) Apply(animated, animated.Logic.Step(dt));
        UpdateClips();
    }

    // O Piglet do jogo importa os clipes do Blender num Animation legado na raiz do modelo. Cada clipe fica numa camada
    // própria (tocar um não para os outros) e em ClampForever (segura a pose da ponta).
    void BindClips()
    {
        if (_manifest?.Clips is not { Count: > 0 } clips || Veiculo.Raiz == null) return;
        _player = FirstAnimation(Veiculo.Raiz);
        if (_player == null) { _log.Warning("clipes: o modelo não tem animações importadas"); return; }
        _player.playAutomatically = false;
        _player.Stop();
        int layer = 1;
        foreach (ClipSection section in clips)
        {
            AnimationState? state = _player[section.Name];
            if (state == null) { _log.Warning($"clipe \"{section.Name}\" não está no modelo"); continue; }
            state.wrapMode = WrapMode.ClampForever;
            state.layer = layer++;
            _clips.Add((new ClipLogic(section, _state.Session!.Registry), section.Name));
        }
    }

    // A forma genérica de GetComponentInChildren<Animation> falha na verificação do Il2CppInterop; a lista funciona.
    static Animation? FirstAnimation(Transform root)
    {
        var all = root.GetComponentsInChildren<Animation>(true);
        return all.Length > 0 ? all[0] : null;
    }

    void UpdateClips()
    {
        if (_player == null) return;
        foreach ((ClipLogic logic, string name) in _clips)
        {
            AnimationState state = _player[name];
            // Em ClampForever a pose para na ponta, mas o tempo segue correndo além dela; preso aqui, a volta começa
            // na hora.
            state.time = Mathf.Clamp(state.time, 0, state.length);
            if (logic.Update(out bool snap) is not { } speed) continue;
            state.speed = (float)speed;
            if (snap) state.time = speed > 0 ? state.length : 0;
            state.enabled = true;
            state.weight = 1;
            _player.Play(name, PlayMode.StopSameLayer);
        }
    }

    // Os nós do modelo só existem depois que o jogo carrega o GLB; tenta a cada segundo até desistir.
    bool TryBind()
    {
        if (_manifest is null || Time.unscaledTime < _nextTry || Time.unscaledTime - _since > GiveUpSeconds || Veiculo.Raiz == null) return false;
        _nextTry = Time.unscaledTime + RetrySeconds;
        int expected = (_manifest.Buttons?.Count ?? 0) + (_manifest.Animations?.Count ?? 0);
        if (expected == 0 && _manifest.Clips is { Count: > 0 } && FirstAnimation(Veiculo.Raiz) == null) return false;
        if (expected == 0) { BindClips(); _bound = true; return true; }

        Dictionary<string, Transform> nodes = IndexNodes(Veiculo.Raiz);
        int found = 0;
        foreach (ButtonSection section in _manifest.Buttons ?? Array.Empty<ButtonSection>())
            if (nodes.ContainsKey(Key(section.Node))) found++;
        foreach (AnimationSection section in _manifest.Animations ?? Array.Empty<AnimationSection>())
            if (nodes.ContainsKey(Key(section.Node))) found++;
        if (found < expected && Time.unscaledTime - _since < GiveUpSeconds - RetrySeconds) return false;

        var registry = _state.Session!.Registry;
        foreach (ButtonSection section in _manifest.Buttons ?? Array.Empty<ButtonSection>())
        {
            if (!nodes.TryGetValue(Key(section.Node), out Transform? node)) { _log.Warning($"botão \"{section.Node}\": nó não está no modelo"); continue; }
            var button = new Button
            {
                Logic = new ButtonLogic(section, registry),
                Node = node!,
                BasePosition = node.localPosition,
                Travel = ToUnity(BlenderAxes.ToUnity(section.TravelAxis)) * (float)(section.TravelMm / 1000),
                Renderers = node.GetComponentsInChildren<Renderer>(true),
            };
            _buttons.Add(button);
            AddCollider(button);
        }

        foreach (AnimationSection section in _manifest.Animations ?? Array.Empty<AnimationSection>())
        {
            if (!nodes.TryGetValue(Key(section.Node), out Transform? node)) { _log.Warning($"animação \"{section.Node}\": nó não está no modelo"); continue; }
            _animations.Add(new Animated
            {
                Logic = new AnimationLogic(section, registry),
                Node = node!,
                BasePosition = node.localPosition,
                BaseRotation = node.localRotation,
                Axis = ToUnity(BlenderAxes.ToUnity(section.Axis)),
                Renderers = node.GetComponentsInChildren<Renderer>(true),
            });
        }

        BindClips();
        _bound = true;
        PanelOwnsLeftButton = _buttons.Count > 0;
        _log.Msg($"painel: {_buttons.Count} botão(ões), {_animations.Count} animação(ões), {_clips.Count} clipe(s)");
        return true;
    }

    // O carregador do jogo troca "." por "_" nos nomes dos nós, e o conversor acrescenta "_tN_" aos nós das partes do
    // articulado. A busca compara o nome do criador com essas duas trocas desfeitas.
    static string Key(string name) => name.Replace('.', '_');

    static Dictionary<string, Transform> IndexNodes(Transform root)
    {
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            string name = t.name;
            int part = name.LastIndexOf("_t", StringComparison.Ordinal);
            if (part > 0 && name.EndsWith("_", StringComparison.Ordinal) && name.Length - part <= 5) name = name.Substring(0, part);
            nodes.TryAdd(Key(name), t);
        }

        return nodes;
    }

    void AddCollider(Button button)
    {
        var holder = new GameObject("ExtraBotao") { layer = ButtonLayer };
        holder.transform.SetParent(button.Node, false);
        var box = holder.AddComponent<BoxCollider>();
        box.isTrigger = true;
        Bounds bounds = LocalBounds(button.Node);
        box.center = bounds.center;
        box.size = Vector3.Max(bounds.size, Vector3.one * 0.01f);
        _created.Add(holder);
        _byCollider[box.Pointer] = button;
    }

    static Bounds LocalBounds(Transform node)
    {
        bool any = false;
        var bounds = new Bounds();
        foreach (MeshFilter filter in node.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null) continue;
            Bounds mesh = filter.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = mesh.center + Vector3.Scale(mesh.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 local = node.InverseTransformPoint(filter.transform.TransformPoint(corner));
                if (!any) { bounds = new Bounds(local, Vector3.zero); any = true; }
                else bounds.Encapsulate(local);
            }
        }

        return bounds;
    }

    void UpdatePointer()
    {
        Button? hover = null;
        if (Camera.main is { } camera
            && UnityEngine.Physics.Raycast(camera.ScreenPointToRay(PointerPosition()), out RaycastHit hit, RayLengthM, 1 << ButtonLayer, QueryTriggerInteraction.Collide)
            && hit.collider != null && !Blocked(camera, hit))
            _byCollider.TryGetValue(hit.collider.Pointer, out hover);

        if (_held is not null && !Input.GetMouseButton(0))
        {
            Run(_held.Logic.Release());
            _held = null;
        }

        if (hover is not null && Input.GetMouseButtonDown(0))
        {
            bool allowed = hover.Logic.Check().Allowed;
            ButtonEffect? effect = hover.Logic.Press();
            if (allowed && hover.Logic.Section.Event is { } evt) ButtonEvent?.Invoke(evt);
            if (!hover.Logic.Check().Allowed) { _blockedFlash = true; _blockedUntil = Time.unscaledTime + 1.5f; }
            if (hover.Logic.Held) _held = hover;
            Run(effect);
        }

        if (!ReferenceEquals(hover, _hover)) { Glow(_hover, null); _blockedFlash = false; }
        _hover = hover;
        if (hover is not null) Glow(hover, hover.Logic.Check().Allowed ? HoverGlow : BlockedGlow);
    }

    // O jogo só aceita clique na câmera dos botões do painel; o Extra aceita em qualquer câmera. Com o cursor solto o
    // alvo é o cursor; nas câmeras que olham pelo mouse (cursor preso e escondido) é o centro da tela, com mira.
    static bool CursorFree => Cursor.visible && Cursor.lockState == CursorLockMode.None;

    // Ponto de tela posto pelas sondas de teste no lugar do mouse (que elas não movem); null no jogo normal.
    internal static Vector3? PointerOverride { get; set; }

    static Vector3 PointerPosition() => PointerOverride ?? (CursorFree ? Input.mousePosition : new Vector3(Screen.width / 2f, Screen.height / 2f, 0));

    // Algo sólido entre a câmera e o botão (a caixa de colisão do ônibus, vista de fora) impede o clique: não se aperta
    // o painel através da lataria. De dentro, o raio nasce dentro da caixa e não a atinge.
    static bool Blocked(Camera camera, RaycastHit button)
    {
        Vector3 origin = camera.transform.position;
        Vector3 direction = button.point - origin;
        return UnityEngine.Physics.Raycast(origin, direction.normalized, out RaycastHit solid, direction.magnitude, ~(1 << ButtonLayer), QueryTriggerInteraction.Ignore)
            && solid.distance < button.distance - 0.01f;
    }

    static void Run(ButtonEffect? effect)
    {
        if (effect is not { } e) return;
        switch (e.Action)
        {
            case GameAction.Start:
                Il2Cpp.BotaoLigaMotor.botaoLigaMotorTahApertado = e.Active;
                break;
            case GameAction.Electrics:
                Comandos.Eletrica(!Veiculo.EletricaLigada);
                break;
            case GameAction.ParkingBrake:
                Comandos.FreioDeMao();
                break;
        }
    }

    void Glow(Button? button, Color? color)
    {
        if (button is null) return;
        _block ??= new MaterialPropertyBlock();
        foreach (Renderer renderer in button.Renderers)
        {
            if (renderer == null) continue;
            if (color is { } c)
            {
                renderer.GetPropertyBlock(_block);
                _block.SetColor(EmissiveId, c);
                renderer.SetPropertyBlock(_block);
            }
            else renderer.SetPropertyBlock(null);
        }
    }

    static void Apply(Animated animated, double output)
    {
        if (animated.Node == null) return;
        switch (animated.Logic.Section.Kind)
        {
            case AnimationKind.Rotate:
                animated.Node.localRotation = animated.BaseRotation * Quaternion.AngleAxis((float)(output * BlenderAxes.RotationSign), animated.Axis);
                break;
            case AnimationKind.Move:
                animated.Node.localPosition = animated.BasePosition + animated.Axis * (float)(output / 1000);
                break;
            default:
                foreach (Renderer renderer in animated.Renderers)
                    if (renderer != null) renderer.enabled = output != 0;
                break;
        }
    }

    /// <summary>Dica perto do cursor: nome do botão e, se a trava não deixa, o motivo.</summary>
    public void OnGUI()
    {
        // Mira no centro quando o mouse olha em volta: só dentro do ônibus e se ele tem botões.
        if (!CursorFree && _buttons.Count > 0 && PBSLoaderCommonUtils.Partida.Vista.Interna)
        {
            float size = _hover is null ? 4 : 8;
            GUI.color = _hover is null ? new Color(1f, 1f, 1f, 0.55f) : new Color(1f, 0.8f, 0.3f, 0.95f);
            GUI.DrawTexture(new Rect(Screen.width / 2f - size / 2, Screen.height / 2f - size / 2, size, size), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        if (_hover is null) return;
        Vector3 pointer = PointerPosition();
        _titleStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, wordWrap = false };
        _detailStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
        _titleStyle.normal.textColor = Color.white;

        ButtonCheck check = _hover.Logic.Check();
        bool flash = _blockedFlash && Time.unscaledTime < _blockedUntil;
        string title = _hover.Logic.Section.Title + (_hover.Logic.Section.State is null ? "" : _hover.Logic.On ? "  (ligado)" : "  (desligado)");
        string? detail = check.Allowed ? null : check.Reason;
        _detailStyle.normal.textColor = flash ? new Color(1f, 0.55f, 0.45f) : new Color(1f, 0.8f, 0.55f);

        float width = Mathf.Max(_titleStyle.CalcSize(new GUIContent(title)).x, detail is null ? 0 : Mathf.Min(320, _detailStyle.CalcSize(new GUIContent(detail)).x)) + 20;
        float detailHeight = detail is null ? 0 : _detailStyle.CalcHeight(new GUIContent(detail), width - 20) + 4;
        var rect = new Rect(pointer.x + 18, Screen.height - pointer.y + 18, width, 30 + detailHeight);
        if (rect.xMax > Screen.width) rect.x = Screen.width - rect.width - 4;
        if (rect.yMax > Screen.height) rect.y = Screen.height - rect.height - 4;

        GUI.color = new Color(0.07f, 0.08f, 0.1f, 0.92f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUI.Label(new Rect(rect.x + 10, rect.y + 6, rect.width - 20, 22), title, _titleStyle);
        if (detail is not null) GUI.Label(new Rect(rect.x + 10, rect.y + 28, rect.width - 20, detailHeight), detail, _detailStyle);
    }

    void Clear()
    {
        Glow(_hover, null);
        if (_held is not null) Run(_held.Logic.Release());
        foreach (Button button in _buttons) if (button.Node != null) button.Node.localPosition = button.BasePosition;
        foreach (GameObject created in _created) if (created != null) UnityEngine.Object.Destroy(created);
        _buttons.Clear();
        _animations.Clear();
        _clips.Clear();
        _player = null;
        _byCollider.Clear();
        _created.Clear();
        (_hover, _held, _manifest, _bound) = (null, null, null, false);
        PanelOwnsLeftButton = false;
    }

    static Vector3 ToUnity(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
}

/// <summary>
/// Câmeras do motorista e do salão num ônibus Extra com botões no painel. O jogo gira pelo arrasto do controle mobile
/// (botão esquerdo segurado, no PC), o que brigaria com o clique nos botões. Aqui: botão direito segurado gira e, ao
/// soltar, o jogo volta a vista ao centro; botão do meio segurado gira e a vista fica onde parou; o arrasto do esquerdo
/// é desfeito. Com a opção do jogo de girar só pelo mouse (sem botão), nada muda.
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(Il2Cpp.MouseOrbitCSHARP), "ProcessaGiroCameraIntMobile")]
internal static class InteriorCameraButtonPatch
{
    enum After { Nothing, Record, Restore }

    // Vista deixada pelo botão do meio; o botão direito volta a deixar o jogo centralizar.
    static (float X, float Y)? _held;

    static void Prefix(Il2Cpp.MouseOrbitCSHARP __instance, ref bool pegarDoMouse, out (After What, float X, float Y) __state)
    {
        __state = (After.Nothing, 0, 0);
        if (!ExtraInteraction.PanelOwnsLeftButton || pegarDoMouse)
        {
            _held = null;
            return;
        }

        if (Input.GetMouseButton(1))
        {
            pegarDoMouse = true;
            _held = null;
        }
        else if (Input.GetMouseButton(2))
        {
            pegarDoMouse = true;
            __state = (After.Record, 0, 0);
        }
        else if (_held is { } held)
            __state = (After.Restore, held.X, held.Y);
        else if (Input.GetMouseButton(0))
            __state = (After.Restore, __instance.xAxisInt, __instance.yAxisInt);
    }

    static void Postfix(Il2Cpp.MouseOrbitCSHARP __instance, (After What, float X, float Y) __state)
    {
        if (__state.What == After.Record)
        {
            _held = (__instance.xAxisInt, __instance.yAxisInt);
            return;
        }

        if (__state.What != After.Restore) return;
        __instance.xAxisInt = __state.X;
        __instance.yAxisInt = __state.Y;
        __instance.transform.localEulerAngles = new Vector3(__state.Y, __state.X, 0);
    }
}
