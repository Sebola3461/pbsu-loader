using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using MelonLoader;
using PBSLoaderCommonExtra.Core.Conversion;
using PBSLoaderCommonExtra.Core.Interaction;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Screens;
using PBSLoaderCommonExtra.Core.Shell;
using PBSLoaderCommonExtra.Core.State.Expressions;
using PBSLoaderCommonExtra.Rendering;
using PBSLoaderCommonExtra.State;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;
using UnityEngine.Rendering;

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
    static readonly int VolColorId = Shader.PropertyToID("_Color");
    static readonly int VolIntensityId = Shader.PropertyToID("_Intensity");
    static readonly int VolModeId = Shader.PropertyToID("_Mode");
    static readonly int VolFresnelId = Shader.PropertyToID("_Fresnel");
    static readonly Color HoverGlow = new(0.16f, 0.3f, 0.55f, 1f);
    static readonly Color BlockedGlow = new(0.55f, 0.14f, 0.08f, 1f);

    sealed class Button
    {
        public ButtonLogic Logic = null!;
        public Transform Node = null!;
        public Vector3 BasePosition;
        public Quaternion BaseRotation;
        public Vector3 Travel;
        public Vector3 RotateAxis;
        public float RotateDeg;
        public Renderer[] Renderers = Array.Empty<Renderer>();
        public int LastPressedFrame = -1;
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

    sealed class BusLight
    {
        public Expression When = null!;
        public Light Component = null!;
        public float BaseIntensity;
        public float Atmosphere;
        public Renderer? VolumeRenderer;
        public Material? VolumeMaterial;
        public float BaseVolumeIntensity;
        public Renderer? HaloRenderer;
        public Material? HaloMaterial;
        public float BaseHaloIntensity;
    }

    sealed class SlidingDoorLeaf
    {
        public Lado Side;
        public int Number;
        public Transform Node = null!;
        public Vector3 BasePosition;
        public Vector3 OpenOffset;
        public float Duration;
        public float Progress;
    }

    readonly MelonLogger.Instance _log;
    readonly ExtraBusState _state;
    readonly ShaderLibrary _shaders;
    readonly List<Button> _buttons = new();
    readonly List<Animated> _animations = new();
    readonly List<BusLight> _lights = new();
    readonly List<SlidingDoorLeaf> _slidingDoors = new();
    readonly List<(ClipLogic Logic, string Name)> _clips = new();
    Animation? _player;
    readonly Dictionary<IntPtr, Button> _byCollider = new();
    readonly List<GameObject> _created = new();
    readonly List<Material> _createdMaterials = new();
    MaterialPropertyBlock? _block;
    PackageManifest? _manifest;
    bool _bound;
    float _since, _nextTry;
    Button? _hover, _held;
    bool _blockedFlash;
    float _blockedUntil;
    GUIStyle? _titleStyle, _detailStyle;

    public ExtraInteraction(MelonLogger.Instance log, ExtraBusState state, ShaderLibrary shaders)
    {
        _log = log;
        _state = state;
        _shaders = shaders;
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
        int frame = Time.frameCount;
        foreach (Button button in _buttons)
            if (button.Node != null)
            {
                bool syncExternal = button.LastPressedFrame != frame;
                bool? externalOn = syncExternal ? ExternalToggleState(button.Logic.Section) : null;
                int? externalPos = syncExternal ? ExternalRotaryPosition(button.Logic.Section, button.Logic.Position) : null;
                double progress = button.Logic.Step(dt, externalOn, externalPos);
                if (button.Logic.Section.Kind == ButtonKind.Rotary)
                {
                    button.Node.localRotation = button.BaseRotation * Quaternion.AngleAxis((float)(progress * button.RotateDeg * BlenderAxes.RotationSign), button.RotateAxis);
                    if (button.Travel != Vector3.zero)
                    {
                        float norm = (float)(progress / Math.Max(1, button.Logic.Section.Positions - 1));
                        button.Node.localPosition = button.BasePosition + button.Travel * norm;
                    }
                }
                else
                {
                    button.Node.localPosition = button.BasePosition + button.Travel * (float)progress;
                    if (button.RotateDeg != 0f)
                        button.Node.localRotation = button.BaseRotation * Quaternion.AngleAxis((float)(progress * button.RotateDeg * BlenderAxes.RotationSign), button.RotateAxis);
                }
            }
        foreach (Animated animated in _animations) Apply(animated, animated.Logic.Step(dt));
        UpdateLights();
        UpdateSlidingDoors(dt);
        UpdateClips();
    }

    void UpdateSlidingDoors(float dt)
    {
        if (_slidingDoors.Count == 0 || !(dt > 0f)) return;
        foreach (SlidingDoorLeaf leaf in _slidingDoors)
        {
            if (leaf.Node == null) continue;
            float target = DoorOpen(leaf.Side, leaf.Number) ? 1f : 0f;
            float step = dt / Math.Max(leaf.Duration, 0.1f);
            leaf.Progress = Mathf.MoveTowards(leaf.Progress, target, step);
            float eased = leaf.Progress * leaf.Progress * (3f - 2f * leaf.Progress);
            leaf.Node.localPosition = leaf.BasePosition + leaf.OpenOffset * eased;
        }
    }

    void UpdateLights()
    {
        if (_lights.Count == 0 || _state.Session is null) return;
        IReadOnlyList<double> values = _state.Session.Registry.Values;
        float atmoEnv = ComputeAtmosphereFactor();
        foreach (BusLight light in _lights)
        {
            if (light.Component == null) continue;
            double raw = light.When.Evaluate(values);
            float factor = double.IsFinite(raw) ? Mathf.Clamp01((float)raw) : 0f;
            bool on = factor > 0.001f;
            light.Component.enabled = on;
            light.Component.intensity = light.BaseIntensity * factor;

            float atmoGain = factor * light.Atmosphere * atmoEnv;
            bool volOn = on && atmoGain > 0.001f;
            if (light.VolumeRenderer != null && light.VolumeMaterial != null)
            {
                light.VolumeRenderer.enabled = volOn;
                if (volOn) light.VolumeMaterial.SetFloat(VolIntensityId, light.BaseVolumeIntensity * atmoGain);
            }
            if (light.HaloRenderer != null && light.HaloMaterial != null)
            {
                light.HaloRenderer.enabled = volOn;
                if (volOn) light.HaloMaterial.SetFloat(VolIntensityId, light.BaseHaloIntensity * atmoGain);
            }
        }
    }

    static float ComputeAtmosphereFactor()
    {
        float nightBoost = 0.75f;
        if (PBSLoaderCommonUtils.Mundo.Tempo.Existe)
        {
            if (PBSLoaderCommonUtils.Mundo.Tempo.Noite)
            {
                nightBoost = 1.0f;
            }
            else
            {
                float h = PBSLoaderCommonUtils.Mundo.Tempo.HoraDecimal;
                float dawn = 1f - Mathf.Clamp01((h - 5.5f) / 2.2f);
                float dusk = Mathf.Clamp01((h - 16.5f) / 2.2f);
                nightBoost = Mathf.Lerp(0.22f, 1.0f, Mathf.Max(dawn, dusk));
            }
        }

        float rainBoost = PBSLoaderCommonUtils.Mundo.Clima.Chuva switch
        {
            PBSLoaderCommonUtils.Mundo.Chuva.Pesada => 0.75f,
            PBSLoaderCommonUtils.Mundo.Chuva.Media => 0.50f,
            PBSLoaderCommonUtils.Mundo.Chuva.Leve => 0.28f,
            _ => PBSLoaderCommonUtils.Mundo.Clima.Chovendo ? 0.35f : 0f,
        };
        float fogBoost = RenderSettings.fog ? Mathf.Clamp01(RenderSettings.fogDensity * 25f) * 0.55f : 0f;
        return nightBoost + rainBoost + fogBoost;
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
        int standingCount = _manifest.StandingAreas?.Count ?? 0;
        int expected = (_manifest.Buttons?.Count ?? 0) + (_manifest.Animations?.Count ?? 0) + (_manifest.Lights?.Count ?? 0) + standingCount;
        bool hasSliding = HasSlidingDoors(_manifest);
        if (expected == 0 && !hasSliding && _manifest.Clips is { Count: > 0 } && FirstAnimation(Veiculo.Raiz) == null) return false;
        if (expected == 0 && !hasSliding) { BindClips(); _bound = true; return true; }

        bool timedOut = Time.unscaledTime - _since >= GiveUpSeconds - RetrySeconds;
        if (standingCount > 0 && FindPortasController() == null && !timedOut) return false;

        Dictionary<string, Transform> nodes = IndexNodes(Veiculo.Raiz);
        int found = 0;
        foreach (ButtonSection section in _manifest.Buttons ?? Array.Empty<ButtonSection>())
            if (nodes.ContainsKey(Key(section.Node))) found++;
        foreach (AnimationSection section in _manifest.Animations ?? Array.Empty<AnimationSection>())
            if (nodes.ContainsKey(Key(section.Node))) found++;
        foreach (LightSection section in _manifest.Lights ?? Array.Empty<LightSection>())
            if (nodes.ContainsKey(Key(section.Node))) found++;
        foreach (StandingAreaSection area in _manifest.StandingAreas ?? Array.Empty<StandingAreaSection>())
            if (nodes.ContainsKey(Key(area.Node))) found++;
        if (found < expected && !timedOut) return false;

        var registry = _state.Session!.Registry;
        foreach (ButtonSection section in _manifest.Buttons ?? Array.Empty<ButtonSection>())
        {
            if (!nodes.TryGetValue(Key(section.Node), out Transform? node)) { _log.Warning($"botão \"{section.Node}\": nó não está no modelo"); continue; }
            BlenderAxis rotAxis = section.RotateAxis.Sign != 0 ? section.RotateAxis : new BlenderAxis(0, 1);
            var button = new Button
            {
                Logic = new ButtonLogic(section, registry),
                Node = node!,
                BasePosition = node.localPosition,
                BaseRotation = node.localRotation,
                Travel = ToUnity(BlenderAxes.ToUnity(section.TravelAxis)) * (float)(section.TravelMm / 1000),
                RotateAxis = ToUnity(BlenderAxes.ToUnity(rotAxis)),
                RotateDeg = (float)section.RotateDeg,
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

        Shader? volumetricShader = _manifest.Lights is { Count: > 0 } ? _shaders.Find("Extra/VolumetricLight") : null;
        foreach (LightSection section in _manifest.Lights ?? Array.Empty<LightSection>())
        {
            if (!nodes.TryGetValue(Key(section.Node), out Transform? node)) { _log.Warning($"luz \"{section.Node}\": nó não está no modelo"); continue; }
            if (Expression.Compile(section.When, registry, out _) is not { } expr) continue;
            var holder = new GameObject("ExtraLuz");
            holder.transform.SetParent(node, false);
            holder.transform.localPosition = Vector3.zero;
            if (section.Direction is { } dir)
            {
                Vector3 forward = ToUnity(BlenderAxes.ToUnity(dir));
                Vector3 up = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.99f ? Vector3.forward : Vector3.up;
                holder.transform.localRotation = Quaternion.LookRotation(forward, up);
            }
            else
            {
                holder.transform.localRotation = Quaternion.identity;
            }

            Light comp = holder.AddComponent<Light>();
            comp.type = section.Kind == LightKind.Spot ? LightType.Spot : LightType.Point;
            comp.renderMode = LightRenderMode.ForcePixel;
            Rgba rgba = Rgba.Parse(section.ColorHex) ?? new Rgba(255, 255, 255);
            var lightColor = new Color(rgba.R / 255f, rgba.G / 255f, rgba.B / 255f, 1f);
            comp.color = lightColor;
            comp.intensity = (float)section.Intensity;
            comp.range = (float)section.RangeM;
            if (section.Kind == LightKind.Spot) comp.spotAngle = (float)section.SpotAngleDeg;
            comp.shadows = LightShadows.None;
            comp.enabled = false;
            _created.Add(holder);

            var busLight = new BusLight
            {
                When = expr,
                Component = comp,
                BaseIntensity = (float)section.Intensity,
                Atmosphere = (float)section.Atmosphere,
            };

            if (volumetricShader != null && section.Atmosphere > 0.001)
                AttachVolumetric(holder.transform, section, lightColor, volumetricShader, busLight);

            _lights.Add(busLight);
        }

        BindSlidingDoors();
        BindClips();
        int standingSpots = BindStandingAreas(nodes);
        _bound = true;
        PanelOwnsLeftButton = _buttons.Count > 0;
        _log.Msg($"painel: {_buttons.Count} botão(ões), {_animations.Count} animação(ões), {_lights.Count} luz(es), {_slidingDoors.Count} folha(s) deslizante(s), {_clips.Count} clipe(s), {standingSpots} lugar(es) em pé");
        return true;
    }

    static Il2Cpp.MEPCtrlPortasPeds? FindPortasController() =>
        Avancado.Controles?.scritptPortas ?? UnityEngine.Object.FindObjectOfType<Il2Cpp.MEPCtrlPortasPeds>();

    int BindStandingAreas(Dictionary<string, Transform> nodes)
    {
        if (_manifest?.StandingAreas is not { Count: > 0 } || string.IsNullOrEmpty(Veiculo.Pasta)) return 0;
        string planPath = Path.Combine(Veiculo.Pasta, ShellGenerator.StandingAreasFile);
        if (!File.Exists(planPath))
        {
            _log.Warning($"área em pé: {ShellGenerator.StandingAreasFile} não encontrado em {Veiculo.Pasta}");
            return 0;
        }

        List<StandingAreaPlan>? areas;
        try
        {
            areas = JsonSerializer.Deserialize<List<StandingAreaPlan>>(File.ReadAllText(planPath));
        }
        catch (Exception ex)
        {
            _log.Warning($"área em pé: erro ao ler {ShellGenerator.StandingAreasFile}: {ex.Message}");
            return 0;
        }

        if (areas is not { Count: > 0 }) return 0;
        Il2Cpp.MEPCtrlPortasPeds? ctrl = FindPortasController();
        if (ctrl == null)
        {
            _log.Warning("área em pé: MEPCtrlPortasPeds não encontrado no ônibus.");
            return 0;
        }

        var transforms = new List<Transform>();
        if (ctrl.pedsEmPe != null)
            foreach (Transform t in ctrl.pedsEmPe)
                if (t != null) transforms.Add(t);

        var createdSeats = new List<(Il2Cpp.lugarNoBusao Seat, bool BeforeTurnstile, int Part)>();
        foreach (StandingAreaPlan area in areas)
        {
            if (!nodes.TryGetValue(Key(area.Node), out Transform? areaNode))
            {
                _log.Warning($"área em pé \"{area.Node}\": nó não está no modelo.");
                continue;
            }

            foreach (Renderer r in areaNode.GetComponentsInChildren<Renderer>(true))
                if (r != null) r.enabled = false;

            Transform body = areaNode.GetComponentInParent<Rigidbody>() is { } rb ? rb.transform : Veiculo.Raiz!;
            foreach (StandingSpotPlan spot in area.Spots)
            {
                var go = new GameObject($"ExtraPaxPe.{createdSeats.Count + 1:000}");
                Vector3 worldPos = areaNode.TransformPoint(new Vector3(spot.X, spot.Y, spot.Z));
                Quaternion worldRot = areaNode.rotation * Quaternion.Euler(0f, spot.YawDeg, 0f);
                go.transform.SetPositionAndRotation(worldPos, worldRot);
                go.transform.SetParent(body, worldPositionStays: true);
                go.transform.localScale = Vector3.one;

                Il2Cpp.lugarNoBusao seat = go.AddComponent<Il2Cpp.lugarNoBusao>();
                ApplyStandingFlags(seat, area.BeforeTurnstile, area.Part);
                transforms.Add(go.transform);
                createdSeats.Add((seat, area.BeforeTurnstile, area.Part));
                _created.Add(go);
            }
        }

        if (createdSeats.Count == 0) return 0;

        ctrl.pedsEmPe = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Transform>(transforms.ToArray());
        ctrl.AtualizaListaDeLugares();
        ctrl.listaLugaresEmPe ??= new Il2CppSystem.Collections.Generic.List<Il2Cpp.lugarNoBusao>();

        var known = new HashSet<IntPtr>();
        for (int i = 0; i < ctrl.listaLugaresEmPe.Count; i++)
            if (ctrl.listaLugaresEmPe[i] is { } existing && existing != null)
                known.Add(existing.Pointer);

        foreach ((Il2Cpp.lugarNoBusao seat, bool beforeTurnstile, int part) in createdSeats)
        {
            ApplyStandingFlags(seat, beforeTurnstile, part);
            if (!known.Contains(seat.Pointer))
                ctrl.listaLugaresEmPe.Add(seat);
        }

        return createdSeats.Count;
    }

    static void ApplyStandingFlags(Il2Cpp.lugarNoBusao seat, bool beforeTurnstile, int part)
    {
        seat.ehSentado = false;
        seat.tahOcupado = false;
        seat.temGenteMesmo = false;
        seat.ehAntesDaCatraca = beforeTurnstile;
        seat.ehT1 = part == 1;
        seat.ehT2 = part >= 2;
    }

    static bool HasSlidingDoors(PackageManifest manifest)
    {
        foreach (DoorSection door in manifest.Doors)
            if (door.Animation == DoorAnimation.Slide) return true;
        return false;
    }

    // Portas configuradas com animacao = "deslizante" usam anim_rotate=0 no .txt (o jogo mantém triggers, som e estado)
    // e o Extra desliza cada folha ao longo do eixo Z local do ônibus (frente/trás).
    void BindSlidingDoors()
    {
        if (_manifest is null || Veiculo.Raiz == null) return;
        int right = 0, left = 0;
        foreach (DoorSection door in _manifest.Doors)
        {
            int number = door.Side == VehicleSide.Right ? ++right : ++left;
            if (door.Animation != DoorAnimation.Slide) continue;
            Lado side = door.Side == VehicleSide.Right ? Lado.Direito : Lado.Esquerdo;
            Porta? gameDoor = null;
            foreach (Porta p in Veiculo.Portas.Todas)
                if (p.Lado == side && p.Numero == number) { gameDoor = p; break; }
            if (gameDoor?.Jogo == null) continue;

            AddSlidingLeaves(side, number, gameDoor.Jogo.objPortaFolha1, (float)door.Slide1M, (float)door.Time1);
            AddSlidingLeaves(side, number, gameDoor.Jogo.objPortaFolha2, (float)door.Slide2M, (float)door.Time2);
        }
    }

    void AddSlidingLeaves(Lado side, int number, Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Transform>? leaves, float slideM, float duration)
    {
        if (leaves == null || MathF.Abs(slideM) < 1e-4f) return;
        foreach (Transform leaf in leaves)
        {
            if (leaf == null) continue;
            Transform body = leaf.GetComponentInParent<Rigidbody>() is { } rb ? rb.transform : Veiculo.Raiz!;
            Vector3 worldDelta = body.forward * slideM;
            Vector3 localOffset = leaf.parent != null ? leaf.parent.InverseTransformVector(worldDelta) : worldDelta;
            _slidingDoors.Add(new SlidingDoorLeaf
            {
                Side = side,
                Number = number,
                Node = leaf,
                BasePosition = leaf.localPosition,
                OpenOffset = localOffset,
                Duration = duration,
                Progress = DoorOpen(side, number) ? 1f : 0f,
            });
        }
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
            Run(_held.Logic.Release(), _held.Logic.Section.Kind);
            _held = null;
        }

        if (hover is not null && (Input.GetMouseButtonDown(0) || (CursorFree && hover.Logic.Section.Kind == ButtonKind.Rotary && Input.GetMouseButtonDown(1))))
        {
            int delta = Input.GetMouseButtonDown(1) && !Input.GetMouseButtonDown(0) ? -1 : 1;
            bool allowed = hover.Logic.Check().Allowed;
            ButtonEffect? effect = hover.Logic.Press(
                delta,
                ExternalRotaryPosition(hover.Logic.Section, hover.Logic.Position),
                ExternalToggleState(hover.Logic.Section));
            if (allowed && hover.Logic.Section.Event is { } evt) ButtonEvent?.Invoke(evt);
            if (!hover.Logic.Check().Allowed) { _blockedFlash = true; _blockedUntil = Time.unscaledTime + 1.5f; }
            if (hover.Logic.Held) _held = hover;
            if (effect is not null) hover.LastPressedFrame = Time.frameCount;
            Run(effect, hover.Logic.Section.Kind);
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

    static void Run(ButtonEffect? effect, ButtonKind kind = ButtonKind.Pulse)
    {
        if (effect is not { } e) return;
        if (e.Action == GameAction.Start)
        {
            Il2Cpp.BotaoLigaMotor.botaoLigaMotorTahApertado = e.Active;
            return;
        }

        if (e.Action == GameAction.Horn)
        {
            Il2Cpp.Buzina.buzinaTocando = e.Active;
            Avancado.Controles?.TocaBuzina(e.Active);
            return;
        }

        // Os demais comandos do jogo são pulsos/alternâncias: dispara uma vez ao apertar, não de novo ao soltar.
        if (!e.Active) return;
        if (kind == ButtonKind.Rotary && ExternalActionFlag(e.Action) is { } current && (e.Position > 0) == current) return;
        switch (e.Action)
        {
            case GameAction.Electrics: Comandos.Eletrica(kind == ButtonKind.Rotary ? e.Position > 0 : !Veiculo.EletricaLigada); break;
            case GameAction.ParkingBrake: Comandos.FreioDeMao(); break;
            case GameAction.DoorRight1: Comandos.Porta(Lado.Direito, 1); break;
            case GameAction.DoorRight2: Comandos.Porta(Lado.Direito, 2); break;
            case GameAction.DoorRight3: Comandos.Porta(Lado.Direito, 3); break;
            case GameAction.DoorRight4: Comandos.Porta(Lado.Direito, 4); break;
            case GameAction.DoorRight5: Comandos.Porta(Lado.Direito, 5); break;
            case GameAction.DoorRight6: Comandos.Porta(Lado.Direito, 6); break;
            case GameAction.DoorLeft1: Comandos.Porta(Lado.Esquerdo, 1); break;
            case GameAction.DoorLeft2: Comandos.Porta(Lado.Esquerdo, 2); break;
            case GameAction.DoorLeft3: Comandos.Porta(Lado.Esquerdo, 3); break;
            case GameAction.DoorLeft4: Comandos.Porta(Lado.Esquerdo, 4); break;
            case GameAction.DoorLeft5: Comandos.Porta(Lado.Esquerdo, 5); break;
            case GameAction.DoorLeft6: Comandos.Porta(Lado.Esquerdo, 6); break;
            case GameAction.AllDoors: Comandos.TodasAsPortas(); break;
            case GameAction.LowBeam: Comandos.FarolBaixo(); break;
            case GameAction.HighBeam: Comandos.FarolAlto(); break;
            case GameAction.LeftBlinker: Comandos.SetaEsquerda(); break;
            case GameAction.RightBlinker: Comandos.SetaDireita(); break;
            case GameAction.Hazard: Comandos.PiscaAlerta(); break;
            case GameAction.InteriorLight1: Comandos.LuzInterna(1); break;
            case GameAction.InteriorLight2: Comandos.LuzInterna(2); break;
            case GameAction.InteriorLight3: Comandos.LuzInterna(3); break;
            case GameAction.Wipers: Comandos.Limpadores(); break;
            case GameAction.WipersFast: Comandos.LimpadoresRapidos(); break;
            case GameAction.AirConditioning: Comandos.ArCondicionado(); break;
            case GameAction.AirConditioningFan: Comandos.ArCondicionadoVentilador(); break;
            case GameAction.GearReverse: Comandos.Marcha(-1); break;
            case GameAction.GearNeutral: Comandos.Marcha(0); break;
            case GameAction.GearDrive: Comandos.Marcha(1); break;
            case GameAction.RetarderUp: Comandos.RetarderMais(); break;
            case GameAction.RetarderDown: Comandos.RetarderMenos(); break;
            case GameAction.RetarderAuto: Comandos.RetarderAuto(); break;
            case GameAction.CruiseControl: Comandos.PilotoAutomatico(); break;
            case GameAction.SpeedLimiter: Comandos.Limitador(); break;
            case GameAction.StopRequest: Comandos.ParadaSolicitada(!Veiculo.Cabine.ParadaSolicitada); break;
            case GameAction.HeadlightSelector: SetHeadlights(e.Position); break;
            case GameAction.WiperSelector: SetWipers(e.Position); break;
            case GameAction.GearSelector: Comandos.Marcha(e.Position == 0 ? -1 : e.Position == 1 ? 0 : 1); break;
        }
    }

    static void SetHeadlights(int step)
    {
        var c = Avancado.Controles;
        if (c == null) return;
        if (step <= 0)
        {
            if (c.farolAltoAceso) Comandos.FarolAlto();
            if (c.farolBaixoAceso) Comandos.FarolBaixo();
        }
        else if (step == 1)
        {
            if (c.farolAltoAceso) Comandos.FarolAlto();
            if (!c.farolBaixoAceso) Comandos.FarolBaixo();
        }
        else
        {
            if (!c.farolBaixoAceso) Comandos.FarolBaixo();
            if (!c.farolAltoAceso) Comandos.FarolAlto();
        }
    }

    static void SetWipers(int step)
    {
        var c = Avancado.Controles;
        if (c == null) return;
        if (step <= 0)
        {
            if (c.limpadoresRapidosLigados) Comandos.LimpadoresRapidos();
            if (c.limpadoresAtivados) Comandos.Limpadores();
        }
        else if (step == 1)
        {
            if (c.limpadoresRapidosLigados) Comandos.LimpadoresRapidos();
            if (!c.limpadoresAtivados) Comandos.Limpadores();
        }
        else
        {
            if (!c.limpadoresRapidosLigados) Comandos.LimpadoresRapidos();
        }
    }

    static Farol CurrentHeadlight() =>
        Avancado.Controles is { } c
            ? (c.farolAltoAceso ? Farol.Alto : c.farolBaixoAceso ? Farol.Baixo : Farol.Desligado)
            : Veiculo.Luzes.Farol;

    static int? ExternalRotaryPosition(ButtonSection section, int currentPosition = 0)
    {
        if (section.Kind != ButtonKind.Rotary || section.Action == GameAction.None) return null;
        int maxPos = Math.Max(2, section.Positions) - 1;
        switch (section.Action)
        {
            case GameAction.HeadlightSelector:
            {
                int pos = CurrentHeadlight() == Farol.Alto ? 2 : CurrentHeadlight() == Farol.Baixo ? 1 : 0;
                return Math.Clamp(pos, 0, maxPos);
            }
            case GameAction.WiperSelector:
                return Math.Clamp(Veiculo.Cabine.Limpadores, 0, maxPos);
            case GameAction.GearSelector:
            {
                int pos = Veiculo.Cambio.Marcha < 0 ? 0 : Veiculo.Cambio.Marcha == 0 ? 1 : 2;
                return Math.Clamp(pos, 0, maxPos);
            }
            default:
                if (ExternalActionFlag(section.Action) is not { } on) return null;
                if (!on) return 0;
                return currentPosition > 0 ? Math.Clamp(currentPosition, 1, maxPos) : maxPos;
        }
    }

    // Quando um botão tipo "alternar" controla uma ação do jogo cujo estado conhecemos,
    // a posição afundada (e o estado associado, se houver) acompanha o estado real do ônibus (UI ou teclado).
    static bool? ExternalToggleState(ButtonSection section) =>
        section.Kind == ButtonKind.Toggle ? ExternalActionFlag(section.Action) : null;

    static bool? ExternalActionFlag(GameAction action) => action switch
    {
        GameAction.Electrics => Veiculo.EletricaLigada,
        GameAction.ParkingBrake => Veiculo.Pedais.FreioDeMaoPuxado,
        GameAction.DoorRight1 => DoorOpen(Lado.Direito, 1),
        GameAction.DoorRight2 => DoorOpen(Lado.Direito, 2),
        GameAction.DoorRight3 => DoorOpen(Lado.Direito, 3),
        GameAction.DoorRight4 => DoorOpen(Lado.Direito, 4),
        GameAction.DoorRight5 => DoorOpen(Lado.Direito, 5),
        GameAction.DoorRight6 => DoorOpen(Lado.Direito, 6),
        GameAction.DoorLeft1 => DoorOpen(Lado.Esquerdo, 1),
        GameAction.DoorLeft2 => DoorOpen(Lado.Esquerdo, 2),
        GameAction.DoorLeft3 => DoorOpen(Lado.Esquerdo, 3),
        GameAction.DoorLeft4 => DoorOpen(Lado.Esquerdo, 4),
        GameAction.DoorLeft5 => DoorOpen(Lado.Esquerdo, 5),
        GameAction.DoorLeft6 => DoorOpen(Lado.Esquerdo, 6),
        GameAction.AllDoors => Veiculo.Portas.AlgumaAberta,
        GameAction.LowBeam => CurrentHeadlight() != Farol.Desligado,
        GameAction.HighBeam => CurrentHeadlight() == Farol.Alto,
        GameAction.LeftBlinker => Veiculo.Luzes.Seta == Seta.Esquerda,
        GameAction.RightBlinker => Veiculo.Luzes.Seta == Seta.Direita,
        GameAction.Hazard => Veiculo.Luzes.Seta == Seta.Alerta,
        GameAction.InteriorLight1 => Comandos.LuzInternaAcesa(1),
        GameAction.InteriorLight2 => Comandos.LuzInternaAcesa(2),
        GameAction.InteriorLight3 => Comandos.LuzInternaAcesa(3),
        GameAction.Wipers => Veiculo.Cabine.Limpadores == 1,
        GameAction.WipersFast => Veiculo.Cabine.Limpadores == 2,
        GameAction.AirConditioning => Veiculo.Cabine.ArCondicionadoLigado,
        GameAction.RetarderAuto => Comandos.RetarderAutomatico,
        GameAction.StopRequest => Veiculo.Cabine.ParadaSolicitada,
        _ => null,
    };

    static string FormatButtonState(ButtonLogic logic)
    {
        if (logic.Section.Kind == ButtonKind.Rotary)
        {
            int pos = ExternalRotaryPosition(logic.Section, logic.Position) ?? logic.Position;
            string label = logic.Section.Action switch
            {
                GameAction.HeadlightSelector => pos switch { 0 => "Desligado", 1 => "Farol baixo", _ => "Farol alto" },
                GameAction.WiperSelector => pos switch { 0 => "Desligado", 1 => "Normal", _ => "Rápido" },
                GameAction.GearSelector => pos switch { 0 => "R", 1 => "N", _ => "D" },
                _ => $"{pos + 1}/{Math.Max(2, logic.Section.Positions)}",
            };
            return $"  ({label})";
        }
        return logic.Section.State is null ? "" : logic.On ? "  (ligado)" : "  (desligado)";
    }

    static bool DoorOpen(Lado side, int number)
    {
        foreach (Porta door in Veiculo.Portas.Todas)
            if (door.Lado == side && door.Numero == number && door.Aberta) return true;
        return false;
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
        string title = _hover.Logic.Section.Title + FormatButtonState(_hover.Logic);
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
        foreach (SlidingDoorLeaf leaf in _slidingDoors) if (leaf.Node != null) leaf.Node.localPosition = leaf.BasePosition;
        foreach (GameObject created in _created) if (created != null) UnityEngine.Object.Destroy(created);
        foreach (Material mat in _createdMaterials) if (mat != null) UnityEngine.Object.Destroy(mat);
        _buttons.Clear();
        _animations.Clear();
        _lights.Clear();
        _slidingDoors.Clear();
        _clips.Clear();
        _player = null;
        _byCollider.Clear();
        _created.Clear();
        _createdMaterials.Clear();
        (_hover, _held, _manifest, _bound) = (null, null, null, false);
        PanelOwnsLeftButton = false;
    }

    void AttachVolumetric(Transform parent, LightSection section, Color color, Shader shader, BusLight busLight)
    {
        float intensityLog = Mathf.Log(1f + (float)section.Intensity);
        if (section.Kind == LightKind.Spot)
        {
            float beamLen = Mathf.Clamp((float)section.RangeM, 0.3f, 45f);
            float halfRad = Mathf.Deg2Rad * Mathf.Clamp((float)section.SpotAngleDeg * 0.5f, 2.5f, 82f);
            float endRadius = Mathf.Min(beamLen * Mathf.Tan(halfRad), 18f);
            (Renderer beamRenderer, Material beamMat) = CreateVolumeChild(
                parent, "ExtraLuzFeixe", VolumetricLightMesh.Cone(), shader, color, 1f, 2.2f,
                Vector3.zero, new Vector3(endRadius, endRadius, beamLen));
            busLight.VolumeRenderer = beamRenderer;
            busLight.VolumeMaterial = beamMat;
            busLight.BaseVolumeIntensity = Mathf.Clamp(0.09f + intensityLog * 0.11f, 0.08f, 0.42f);

            float lensRadius = Mathf.Clamp((float)section.RangeM * 0.038f, 0.12f, 0.38f);
            (Renderer haloRenderer, Material haloMat) = CreateVolumeChild(
                parent, "ExtraLuzHalo", VolumetricLightMesh.Sphere(), shader, color, 0f, 2.5f,
                new Vector3(0f, 0f, 0.03f), Vector3.one * lensRadius);
            busLight.HaloRenderer = haloRenderer;
            busLight.HaloMaterial = haloMat;
            busLight.BaseHaloIntensity = Mathf.Clamp(0.18f + intensityLog * 0.12f, 0.14f, 0.50f);
        }
        else
        {
            float haloRadius = Mathf.Clamp((float)section.RangeM * 0.16f, 0.22f, 0.75f);
            (Renderer haloRenderer, Material haloMat) = CreateVolumeChild(
                parent, "ExtraLuzHalo", VolumetricLightMesh.Sphere(), shader, color, 0f, 2.3f,
                Vector3.zero, Vector3.one * haloRadius);
            busLight.HaloRenderer = haloRenderer;
            busLight.HaloMaterial = haloMat;
            busLight.BaseHaloIntensity = Mathf.Clamp(0.10f + intensityLog * 0.09f, 0.08f, 0.35f);
        }
    }

    (Renderer Renderer, Material Material) CreateVolumeChild(Transform parent, string name, Mesh mesh, Shader shader,
        Color color, float mode, float fresnel, Vector3 localPos, Vector3 localScale)
    {
        var go = new GameObject(name) { layer = ButtonLayer };
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = localScale;

        MeshFilter filter = go.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        var mat = new Material(shader);
        mat.SetColor(VolColorId, color);
        mat.SetFloat(VolModeId, mode);
        mat.SetFloat(VolFresnelId, fresnel);
        mat.SetFloat(VolIntensityId, 0f);
        renderer.sharedMaterial = mat;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.enabled = false;
        _createdMaterials.Add(mat);
        return (renderer, mat);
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
