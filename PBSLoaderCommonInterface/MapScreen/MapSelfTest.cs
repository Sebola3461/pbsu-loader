using System;
using System.IO;
using MelonLoader;
using MelonLoader.Utils;
using PBSLoaderCommonInterface.MapView;
using UnityEngine;

namespace PBSLoaderCommonInterface.MapScreen
{
    /// <summary>
    /// Teste no jogo (--pbsloadercommoninterface-teste-mapa, junto com --pbsloadercommoninterface-partida): espera o mapa
    /// ficar pronto, fotografa o minimapa, o mapa todo e o ônibus de perto em UserData/PBSLoaderCommonInterface e fecha o jogo.
    /// </summary>
    internal static class MapSelfTest
    {
        const float SettleSeconds = 14f, StepSeconds = 2f, GiveUpSeconds = 120f;

        static readonly bool _active = Environment.CommandLine.Contains("--pbsloadercommoninterface-teste-mapa");
        static readonly (string Capture, Action Next)[] _steps =
        {
            ("mapa_minimapa", MapScreen.Toggle),
            ("mapa_todo", MapScreen.ShowBus),
            ("mapa_onibus", MapScreen.Toggle),
            ("mapa_fechado", Application.Quit),
        };
        static int _step;
        static bool _captured;
        static float _drivingSince = -1f, _stepAt;

        internal static void Update()
        {
            if (!_active || _step >= _steps.Length || Sdk.Fase != Fase.Dirigindo) return;
            float now = Time.unscaledTime;
            if (_drivingSince < 0f) (_drivingSince, _stepAt) = (now, now + SettleSeconds);
            bool ready = MapSession.Tiles != null && MapSession.Textures.Count == MapSession.Tiles.Tiles.Count;
            if (now < _stepAt || (!ready && now - _drivingSince < GiveUpSeconds)) return;
            _stepAt = now + StepSeconds;
            (string capture, Action next) = _steps[_step];
            if (!_captured) Capture(capture);
            else
            {
                next();
                _step++;
            }
            _captured = !_captured;
        }

        static void Capture(string name)
        {
            Vector3 world = Veiculo.Raiz.position, map = MapSession.ToMap(world);
            MelonLogger.Msg($"[TesteMapa] {name}: estado {MapSession.State}, {MapSession.Textures.Count} quadrados, aberto {MapScreen.IsOpen}, " +
                $"mundo ({world.x:0.0}; {world.z:0.0}), origem ({MapSession.OriginOffset.x:0.0}; {MapSession.OriginOffset.z:0.0}), mapa ({map.x:0.0}; {map.z:0.0})");
            ScreenCapture.CaptureScreenshot(Path.Combine(MelonEnvironment.UserDataDirectory, "PBSLoaderCommonInterface", name + ".png"));
        }
    }
}
