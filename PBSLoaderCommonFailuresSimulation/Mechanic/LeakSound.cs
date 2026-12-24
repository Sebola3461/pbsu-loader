using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonUtils.Midia;
using PBSLoaderCommonUtils.Simulacao;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation.Mechanic
{
    /// <summary>The hiss of an air leak at the tank, for whoever walks around the bus looking for it.</summary>
    internal sealed class LeakSound
    {
        const float LoudestVolume = 0.7f, FullVolumeMetres = 0.7f, ReachMetres = 25f;

        Som3D? _hiss;

        public bool IsPlaying => _hiss is { Tocando: true, Volume: > 0f };

        public void Play(IServicedBus bus)
        {
            if (_hiss == null || _hiss.Fonte == null || _hiss.Fonte.WasCollected) _hiss = Start(bus);
            if (_hiss != null) _hiss.Volume = LoudestVolume * LeakHiss.Volume(Ar.Pressao, Ar.PressaoCorte);
        }

        public void Stop()
        {
            _hiss?.Parar();
            _hiss = null;
        }

        static Som3D? Start(IServicedBus bus)
        {
            foreach (PartSpot spot in bus.Spots)
                if (spot.Part.Kind == PartKind.AirSystem && RepairSounds.ClipOf(RepairSound.Gas) is { } clip)
                    return Sons.Tocar(clip, bus.Root, spot.Box.Center.ToUnity(), 0f, loop: true, FullVolumeMetres, ReachMetres);
            return null;
        }
    }
}
