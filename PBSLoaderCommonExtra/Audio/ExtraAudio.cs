#if FMOD
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using MelonLoader;
using MelonLoader.Utils;
using PBSLoaderCommonExtra.Core.Audio;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.State;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;
using Studio = FMOD.Studio;

namespace PBSLoaderCommonExtra.Audio;

/// <summary>
/// Som do ônibus Extra pelo FMOD Studio: carrega os bancos do <c>som.toml</c>, toca os eventos pelo estado, liga os
/// parâmetros, põe o som no ônibus (3D) com o ouvinte na câmera, pausa com o jogo e segue o volume dele.
/// </summary>
internal sealed class ExtraAudio
{
    const int MaxChannels = 128;

    // Um evento tocado pelo Extra: declarado no som.toml (Manual) ou reconhecido pelo nome (Auto). Os parâmetros com
    // nome da convenção que o som.toml não fixou vão em AutoParameters.
    sealed class Sound
    {
        public string Path = "";
        public SoundEventLogic? Manual;
        public AutoSoundLogic? Auto;
        public Studio.EventDescription Description;
        public Studio.EventInstance? Instance;
        public Transform? Node;
        public readonly List<(string Name, SoundSignal Signal, float Min, float Max)> AutoParameters = new();
    }

    readonly MelonLogger.Instance _log;
    readonly ExtraBusState _state;
    readonly Physics.ExtraPowertrain _powertrain;
    readonly List<Studio.Bank> _banks = new();
    readonly List<Sound> _sounds = new();
    Studio.System _studio;
    Studio.Bus _master;
    bool _ready;
    PackageManifest? _manifest;
    SoundManifest? _sound;

    public ExtraAudio(MelonLogger.Instance log, ExtraBusState state, Physics.ExtraPowertrain powertrain)
    {
        _log = log;
        _state = state;
        _powertrain = powertrain;
    }

    /// <summary>
    /// O ônibus atual tem som de motor do Extra (evento de papel motor ou declarado no som.toml) e pediu para calar o
    /// motor da casca. Sem som de motor próprio, a casca segue tocando.
    /// </summary>
    public bool MutesGameEngine { get; private set; }

    /// <summary>Liga o FMOD; sem as DLLs nativas o Extra segue sem som próprio.</summary>
    public void Start()
    {
        try
        {
            System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(typeof(Studio.System).Assembly, ResolveNative);
            if (Check(Studio.System.create(out _studio), "criar o FMOD Studio")
                && Check(_studio.initialize(MaxChannels, Studio.INITFLAGS.NORMAL, FMOD.INITFLAGS.NORMAL, IntPtr.Zero), "iniciar o FMOD Studio"))
                _ready = true;
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            _log.Error($"FMOD indisponível ({e.Message}); o Extra fica sem som próprio");
        }
    }

    // As DLLs nativas do FMOD ficam em UserLibs, ao lado do wrapper; o carregador padrão só olharia a pasta do jogo.
    static IntPtr ResolveNative(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name is not ("fmod" or "fmodstudio")) return IntPtr.Zero;
        return System.Runtime.InteropServices.NativeLibrary.Load(Path.Combine(MelonEnvironment.UserLibsDirectory, name + ".dll"));
    }

    public void OnVehicleChanged() => Unload();

    /// <summary>Depois de o jogo atualizar uma camada do som de motor da casca: cala se o som do Extra assumiu.</summary>
    public void OnGameEngineSound(Il2Cpp.MepSomMotor layer)
    {
        if (!MutesGameEngine || layer == null) return;
        foreach (AudioSource source in layer.GetComponentsInChildren<AudioSource>(true)) source.volume = 0f;
    }

    public void Tick()
    {
        if (!_ready) return;
        if (_state.Session is null || _state.Manifest is not { } manifest)
        {
            if (_manifest is not null) Unload();
        }
        else if (!ReferenceEquals(manifest, _manifest))
        {
            Unload();
            _manifest = manifest;
            Load(manifest);
        }

        UpdateMixer();
        UpdateListener();
        if (_sounds.Count > 0)
        {
            SoundSignals signals = ReadSignals();
            foreach (Sound sound in _sounds) UpdateSound(sound, signals);
        }

        _studio.update();
    }

    void Load(PackageManifest manifest)
    {
        string packageDirectory = Path.GetDirectoryName(Veiculo.Pasta.TrimEnd('/', '\\'))!;
        SoundReadResult read = SoundManifestReader.Read(packageDirectory, manifest.Values);
        foreach (PackageDiagnostic diagnostic in read.Diagnostics) _log.Error($"{manifest.Id}: {diagnostic}");
        if (read.Manifest is not { } sound) return;

        foreach (string bank in sound.Banks)
        {
            if (!Check(_studio.loadBankFile(Path.Combine(packageDirectory, bank), Studio.LOAD_BANK_FLAGS.NORMAL, out Studio.Bank loaded), $"carregar {bank}"))
            {
                Unload();
                return;
            }

            _banks.Add(loaded);
        }

        Dictionary<string, Transform> nodes = IndexNodes();
        foreach (SoundEventSection section in sound.Events)
        {
            if (!Check(_studio.getEvent(section.Path, out Studio.EventDescription description), $"achar {section.Path}")) continue;
            Transform? node = null;
            if (section.Node is { } name && !nodes.TryGetValue(name.Replace('.', '_'), out node))
                _log.Warning($"som \"{section.Path}\": nó \"{name}\" não está no modelo; o som fica no centro do ônibus");
            _sounds.Add(Describe(new Sound { Path = section.Path, Manual = new SoundEventLogic(section, _state.Session!.Registry), Description = description, Node = node }));
        }

        AddRoleEvents(sound);
        if (sound.Automatic) AddConventionEvents();
        _sound = sound;
        MutesGameEngine = sound.MuteGameEngine && _sounds.Any(s => s.Manual is not null || s.Auto?.Role == SoundRole.Engine);
        _log.Msg($"{manifest.Id}: som do Extra com {_banks.Count} banco(s) e {_sounds.Count} evento(s): " +
                 string.Join(", ", _sounds.Select(s => s.Auto is { } auto ? $"{s.Path} ({auto.Role})" : s.Path)) +
                 (MutesGameEngine ? "; motor do jogo calado" : "; sem som de motor próprio, o motor do jogo continua"));
    }

    // Eventos com papel dado no [papeis] do som.toml (bancos com nomes fora da convenção).
    void AddRoleEvents(SoundManifest sound)
    {
        foreach ((SoundRole role, string path) in sound.Roles ?? new Dictionary<SoundRole, string>())
        {
            if (_sounds.Any(s => s.Path == path) || !Check(_studio.getEvent(path, out Studio.EventDescription description), $"achar {path}")) continue;
            _sounds.Add(Describe(new Sound { Path = path, Auto = new AutoSoundLogic(role), Description = description }));
        }
    }

    // Eventos dos bancos cujo nome é um papel da convenção (event:/Onibus/Motor...), fora os que o som.toml já declarou.
    void AddConventionEvents()
    {
        var declared = new HashSet<string>(_sounds.Select(s => s.Path), StringComparer.Ordinal);
        foreach (Studio.Bank bank in _banks)
        {
            if (bank.getEventList(out Studio.EventDescription[] events) != FMOD.RESULT.OK) continue;
            foreach (Studio.EventDescription description in events)
            {
                if (description.getPath(out string path) != FMOD.RESULT.OK || declared.Contains(path)) continue;
                if (SoundConventions.RoleOf(path) is not { } role) continue;
                _sounds.Add(Describe(new Sound { Path = path, Auto = new AutoSoundLogic(role), Description = description }));
                declared.Add(path);
            }
        }
    }

    // Parâmetros do evento com nome da convenção, controlados pelo jogo e não fixados no som.toml.
    static Sound Describe(Sound sound)
    {
        var fixedNames = new HashSet<string>(sound.Manual?.Section.Parameters.Select(p => p.Name) ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        sound.Description.getParameterDescriptionCount(out int count);
        for (int i = 0; i < count; i++)
        {
            if (sound.Description.getParameterDescriptionByIndex(i, out Studio.PARAMETER_DESCRIPTION parameter) != FMOD.RESULT.OK) continue;
            string name = parameter.name;
            if (parameter.type != Studio.PARAMETER_TYPE.GAME_CONTROLLED || fixedNames.Contains(name)) continue;
            if (SoundConventions.SignalOf(name) is { } signal) sound.AutoParameters.Add((name, signal, parameter.minimum, parameter.maximum));
        }

        return sound;
    }

    SoundSignals ReadSignals()
    {
        var registry = _state.Session!.Registry;
        bool Flag(string name) => registry.IndexOf(name) is int i and >= 0 && registry.GetFlag(i);
        PBSLoaderCommonExtra.Core.Physics.PhysicsManifest? physics = _powertrain.Physics;
        return new SoundSignals(Veiculo.Motor.Ligado, Veiculo.Motor.Rpm, Veiculo.Motor.Carga, Veiculo.Pedais.Acelerador, Veiculo.Pedais.Freio,
            _powertrain.RetarderFraction, Veiculo.VelocidadeKmh, Veiculo.Cambio.Marcha,
            PBSLoaderCommonUtils.Simulacao.Ar.PressaoCorte > 0 ? PBSLoaderCommonUtils.Simulacao.Ar.Pressao / PBSLoaderCommonUtils.Simulacao.Ar.PressaoCorte : 0,
            Vista.Interna, _powertrain.TransmissionRpm, Flag("jogo.portas_abertas"), Flag("jogo.pisca_aceso"), Veiculo.Pedais.FreioDeMaoPuxado,
            Flag(PBSLoaderCommonExtra.Core.State.BuiltInValues.Fan), PBSLoaderCommonUtils.Simulacao.Ar.CompressorCarregando,
            physics?.Engine.IdleRpm ?? 600, physics?.Engine.CutoffRpm ?? 2400);
    }

    static Dictionary<string, Transform> IndexNodes()
    {
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        if (Veiculo.Raiz != null)
            foreach (Transform t in Veiculo.Raiz.GetComponentsInChildren<Transform>(true)) nodes.TryAdd(t.name, t);
        return nodes;
    }

    // O barramento mestre vem do Master.bank do pacote; sem bancos carregados não há o que mixar.
    void UpdateMixer()
    {
        if (_banks.Count == 0) return;
        if (!_master.isValid() && !Check(_studio.getBus("bus:/", out _master), "achar o barramento mestre")) return;
        _master.setPaused(Sessao.Pausado);
        _master.setVolume(AudioListener.volume);
    }

    void UpdateListener()
    {
        if (Camera.main is not { } camera) return;
        Transform t = camera.transform;
        _studio.setListenerAttributes(0, Attributes(t.position, Vector3.zero, t.forward, t.up));
    }

    void UpdateSound(Sound sound, in SoundSignals signals)
    {
        SoundCommand command = sound.Manual?.Update() ?? sound.Auto!.Update(signals);
        if (command.Start && sound.Instance is null && Check(sound.Description.createInstance(out Studio.EventInstance created), "criar instância"))
        {
            sound.Instance = created;
            Place(sound, created, signals);
            created.start();
        }

        if (command.Stop && sound.Instance is { } playing)
        {
            playing.stop(Studio.STOP_MODE.ALLOWFADEOUT);
            playing.release();
            sound.Instance = null;
        }

        if (command.Fire && Check(sound.Description.createInstance(out Studio.EventInstance once), "criar instância"))
        {
            Place(sound, once, signals);
            once.start();
            once.release();
        }

        if (sound.Instance is { } live) Place(sound, live, signals);
    }

    void Place(Sound sound, Studio.EventInstance instance, in SoundSignals signals)
    {
        Transform? anchor = sound.Node != null ? sound.Node : Veiculo.Raiz;
        if (anchor != null)
        {
            Vector3 velocity = Avancado.Vpp?.cachedRigidbody is { } body ? body.velocity : Vector3.zero;
            instance.set3DAttributes(Attributes(anchor.position, velocity, anchor.forward, anchor.up));
        }

        if (sound.Manual is { } manual)
        {
            SoundEventSection section = manual.Section;
            instance.setVolume((float)(Vista.Interna ? section.InsideVolume : section.OutsideVolume));
            for (int i = 0; i < section.Parameters.Count; i++)
                instance.setParameterByName(section.Parameters[i].Name, (float)manual.ParameterValues[i]);
        }

        foreach ((string name, SoundSignal signal, float min, float max) in sound.AutoParameters)
            instance.setParameterByName(name, (float)SoundConventions.ToParameter(signal, signals, min, max));
    }

    static FMOD.ATTRIBUTES_3D Attributes(Vector3 position, Vector3 velocity, Vector3 forward, Vector3 up) => new()
    {
        position = Vector(position), velocity = Vector(velocity), forward = Vector(forward), up = Vector(up),
    };

    static FMOD.VECTOR Vector(Vector3 v) => new() { x = v.x, y = v.y, z = v.z };

    bool Check(FMOD.RESULT result, string what)
    {
        if (result == FMOD.RESULT.OK) return true;
        _log.Error($"FMOD: não deu para {what} ({result})");
        return false;
    }

    void Unload()
    {
        foreach (Sound sound in _sounds)
            if (sound.Instance is { } instance)
            {
                instance.stop(Studio.STOP_MODE.IMMEDIATE);
                instance.release();
            }

        foreach (Studio.Bank bank in _banks) bank.unload();
        _sounds.Clear();
        _banks.Clear();
        _master = default;
        (_manifest, _sound) = (null, null);
        MutesGameEngine = false;
    }

    public void Stop()
    {
        if (!_ready) return;
        Unload();
        _studio.release();
        _ready = false;
    }
}
#endif
