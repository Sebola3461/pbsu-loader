using System;
using System.Collections.Generic;
using System.Linq;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonUtils.Midia;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>The hiss of an air leak at the tank, for whoever walks around the bus looking for it.</summary>
    internal sealed class LeakSound
    {
        const float LoudestVolume = 0.7f, FullVolumeMetres = 0.7f, ReachMetres = 25f;

        Som3D? _hiss;

        public bool IsPlaying => _hiss is { Tocando: true, Volume: > 0f };

        /// <param name="tank">Middle of the air tank, in coordinates of <paramref name="root"/>.</param>
        public void Play(Transform root, Vector3 tank, float loudness)
        {
            if (_hiss == null || _hiss.Fonte == null || _hiss.Fonte.WasCollected)
                _hiss = RepairSounds.ClipOf(RepairSound.Gas) is { } clip ? Sons.Tocar(clip, root, tank, 0f, loop: true, FullVolumeMetres, ReachMetres) : null;
            if (_hiss != null) _hiss.Volume = LoudestVolume * loudness;
        }

        public void Stop()
        {
            _hiss?.Parar();
            _hiss = null;
        }
    }

    /// <summary>One hiss per leaking bus around, whoever owns it.</summary>
    internal sealed class LeakSounds
    {
        readonly Dictionary<int, LeakSound> _playing = new();

        public bool IsPlaying(Transform root) => _playing.TryGetValue(root.GetInstanceID(), out LeakSound? sound) && sound.IsPlaying;

        public void Frame(IReadOnlyList<(Transform Root, Vector3 Tank, float Loudness)> leaks)
        {
            foreach (int silent in _playing.Keys.Where(id => !leaks.Any(l => l.Root.GetInstanceID() == id)).ToList())
            {
                _playing[silent].Stop();
                _playing.Remove(silent);
            }
            foreach (var (root, tank, loudness) in leaks)
            {
                int id = root.GetInstanceID();
                if (!_playing.TryGetValue(id, out LeakSound? sound)) _playing[id] = sound = new LeakSound();
                sound.Play(root, tank, loudness);
            }
        }

        public void Stop() => Frame(Array.Empty<(Transform, Vector3, float)>());
    }
}
