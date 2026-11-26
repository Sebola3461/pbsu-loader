#if FMOD
using System;
using System.Collections.Generic;
using System.IO;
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

    sealed class Sound
    {
        public SoundEventLogic Logic = null!;
        public Studio.EventDescription Description;
        public Studio.EventInstance? Instance;
        public Transform? Node;
    }

    readonly MelonLogger.Instance _log;
    readonly ExtraBusState _state;
    readonly List<Studio.Bank> _banks = new();
    readonly List<Sound> _sounds = new();
    Studio.System _studio;
    Studio.Bus _master;
    bool _ready;
    PackageManifest? _manifest;
    SoundManifest? _sound;

    public ExtraAudio(MelonLogger.Instance log, ExtraBusState state)
    {
        _log = log;
        _state = state;
    }

    /// <summary>O ônibus atual tem som do Extra e pediu para calar o motor da casca.</summary>
    public bool MutesGameEngine => _sound is { MuteGameEngine: true };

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
        foreach (Sound sound in _sounds) UpdateSound(sound);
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
            _sounds.Add(new Sound { Logic = new SoundEventLogic(section, _state.Session!.Registry), Description = description, Node = node });
        }

        _sound = sound;
        _log.Msg($"{manifest.Id}: som do Extra com {_banks.Count} banco(s) e {_sounds.Count} evento(s)");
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

    void UpdateSound(Sound sound)
    {
        SoundCommand command = sound.Logic.Update();
        if (command.Start && sound.Instance is null && Check(sound.Description.createInstance(out Studio.EventInstance created), "criar instância"))
        {
            sound.Instance = created;
            Place(sound, created);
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
            Place(sound, once);
            once.start();
            once.release();
        }

        if (sound.Instance is { } live) Place(sound, live);
    }

    void Place(Sound sound, Studio.EventInstance instance)
    {
        Transform? anchor = sound.Node != null ? sound.Node : Veiculo.Raiz;
        if (anchor != null)
        {
            Vector3 velocity = Avancado.Vpp?.cachedRigidbody is { } body ? body.velocity : Vector3.zero;
            instance.set3DAttributes(Attributes(anchor.position, velocity, anchor.forward, anchor.up));
        }

        SoundEventSection section = sound.Logic.Section;
        instance.setVolume((float)(Vista.Interna ? section.InsideVolume : section.OutsideVolume));
        for (int i = 0; i < section.Parameters.Count; i++)
            instance.setParameterByName(section.Parameters[i].Name, (float)sound.Logic.ParameterValues[i]);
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
