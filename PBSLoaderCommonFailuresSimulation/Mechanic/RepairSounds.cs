using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MelonLoader.Utils;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonUtils.Midia;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>Plays, at the part, the sound of the step being held.</summary>
    internal sealed class RepairSounds
    {
        const float Volume = 0.8f, FadeSeconds = 0.12f;

        static readonly Dictionary<RepairSound, AudioClip?> Clips = new();

        Som3D? _playing;
        RepairSound _sound;

        public bool IsPlaying => _playing is { Tocando: true };

        public void Frame(Transform root, PartSpot? spot, RepairSound sound, float deltaSeconds)
        {
            if (sound != RepairSound.None && (sound != _sound || !IsPlaying) && spot is PartSpot at) Play(root, at, sound);
            if (_playing == null) return;
            float target = sound == RepairSound.None ? 0f : Volume;
            _playing.Volume = Mathf.MoveTowards(_playing.Volume, target, Volume / FadeSeconds * deltaSeconds);
            if (_playing.Volume <= 0f) Stop();
        }

        public void Stop()
        {
            _playing?.Parar();
            _playing = null;
            _sound = RepairSound.None;
        }

        void Play(Transform root, PartSpot spot, RepairSound sound)
        {
            Stop();
            if (ClipOf(sound) is not { } clip) return;
            _playing = Sons.Tocar(clip, root, spot.Box.Center.ToUnity(), Volume, loop: true);
            _sound = sound;
        }

        static AudioClip? ClipOf(RepairSound sound)
        {
            if (!Clips.TryGetValue(sound, out AudioClip? clip)) Clips[sound] = clip = Load(sound);
            return clip;
        }

        // O carregador de sons do jogo só abre arquivo em disco.
        static AudioClip? Load(RepairSound sound)
        {
            string name = sound switch
            {
                RepairSound.ImpactWrench => "impact_wrench.wav",
                RepairSound.Wrench => "wrench.wav",
                RepairSound.Gas => "gas_leak.wav",
                RepairSound.Water => "pouring_water.wav",
                _ => throw new ArgumentOutOfRangeException(nameof(sound), sound, null),
            };
            using Stream? resource = typeof(RepairSounds).Assembly.GetManifestResourceStream(name);
            if (resource == null) return null;
            using var copy = new MemoryStream();
            resource.CopyTo(copy);
            byte[] bytes = copy.ToArray();

            string path = Path.Combine(MelonEnvironment.UserDataDirectory, FailureSettings.Category, "sounds", name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(bytes)) File.WriteAllBytes(path, bytes);
            return Carregar.Som(path);
        }
    }
}
