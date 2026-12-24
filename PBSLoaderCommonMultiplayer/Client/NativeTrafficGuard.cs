using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppDreamteck.Splines;
using MelonLoader;
using PBSLoaderCommonMultiplayer.Protocol.Messages;
using PBSLoaderCommonMultiplayer.Protocol.Sync;
using PBSLoaderCommonMultiplayer.Protocol.Traffic;
using UnityEngine;

namespace PBSLoaderCommonMultiplayer.Client
{
    /// <summary>
    /// Sala P2P com o tráfego do próprio jogo (sincronização desligada ou mapa sem faixas): faz os carros nativos pararem
    /// para o ônibus do jogador e para os dos outros. O jogo só freia para colisor com tag de jogador e num raio central, então
    /// não vê os fantoches nem um ônibus atravessado. Os fantoches ficam sem a tag porque ela também aciona pontos,
    /// radares e pedágios.
    /// </summary>
    internal sealed class NativeTrafficGuard : IDisposable
    {
        const float RefreshIntervalSeconds = 0.1f;
        const float StoppedSpeedMs = 0.1f;
        const float SplineStepMetres = 3f;
        const int MaxWaypointsAhead = 32;
        // Sem rota conhecida, uma reta mais longa que isto alcançaria a faixa ao lado nas curvas.
        const float StraightReachMetres = 12f;

        static NativeTrafficGuard? _active;

        readonly RemoteRoster _roster;
        readonly PuppetDirector _puppets;
        readonly MapAnchor _anchor;
        readonly List<FootprintBox> _boxes = new();
        readonly RoutePath _route = new();
        readonly Func<float, System.Numerics.Vector3> _pathAhead;
        Il2Cpp.NovoAI_SegueWaypoint _car = null!;
        TrafficProbe _probe;
        bool _routeReady;
        System.Numerics.Vector3 _mapOffset;
        float _nextRefresh;
        bool _failed;

        internal NativeTrafficGuard(RemoteRoster roster, PuppetDirector puppets, MapAnchor anchor)
        {
            _roster = roster;
            _puppets = puppets;
            _anchor = anchor;
            _pathAhead = PointAhead;
            _active = this;
        }

        /// <param name="localSections">Seções do ônibus do jogador em coordenadas de mapa, ou null sem ônibus na pista.</param>
        internal void Tick(long nowMs, float timeSeconds, IReadOnlyList<SectionPose>? localSections, VehicleLayout? localLayout)
        {
            _mapOffset = LocalVehicleCapture.ToNumerics(_anchor.Offset);
            if (timeSeconds < _nextRefresh) return;
            _nextRefresh = timeSeconds + RefreshIntervalSeconds;
            _boxes.Clear();
            if (localSections != null) VehicleFootprint.AddTo(localSections, localLayout, _boxes);
            foreach (RemotePlayer player in _roster.Players)
                if (player.Motion.Sample(nowMs) is { } state) VehicleFootprint.AddTo(state.Sections, _puppets.LayoutOf(player), _boxes);
        }

        internal void Clear() => _boxes.Clear();

        // Só o autoteste liga: mostra o que os carros fazem sem a parada.
        internal bool Paused { get; set; }

        void Limit(Il2Cpp.NovoAI_SegueWaypoint car)
        {
            float speed = car.currentSpeed;
            Transform transform = car.transform;
            System.Numerics.Vector3 position = LocalVehicleCapture.ToNumerics(transform.position) - _mapOffset;
            Vector3 heading = transform.forward;
            var forward = new System.Numerics.Vector3(heading.x, 0f, heading.z);
            float length = forward.Length();
            if (length < 1e-3f) return;
            forward /= length;

            bool bus = car.esseEhUmBusao;
            _probe = new TrafficProbe(position, forward, speed,
                bus ? VehicleAvoidance.BusHalfLength : VehicleAvoidance.CarHalfLength,
                bus ? VehicleAvoidance.BusHalfWidth : VehicleAvoidance.CarHalfWidth);
            _car = car;
            _routeReady = false;
            if (VehicleAvoidance.FindAhead(_boxes, _probe, _pathAhead) is not { } obstacle) return;
            float allowed = VehicleAvoidance.AllowedSpeedMs(obstacle);
            if (allowed >= speed && allowed > StoppedSpeedMs) return;
            bool stop = allowed <= StoppedSpeedMs;
            car.mustSlowDown = true;
            // O jogo pode já ter mandado parar por semáforo ou outro carro.
            car.mustStop |= stop;
            car.currentSpeed = stop ? 0f : allowed;
        }

        System.Numerics.Vector3 PointAhead(float distance)
        {
            if (!_routeReady)
            {
                _routeReady = true;
                BuildRoute(_probe.HalfLength + VehicleAvoidance.ReachMetres(_probe.SpeedMs));
            }
            return _route.At(distance);
        }

        void BuildRoute(float length)
        {
            _route.Restart(_probe.Position);
            switch (Il2Cpp.MEPAI_Traffic_System_Controller.tipoSpline)
            {
                case Il2Cpp.MEPAI_Traffic_System_Controller.tiposDeSpline.legacyTranslate:
                    AddWaypoints(length);
                    break;
                case Il2Cpp.MEPAI_Traffic_System_Controller.tiposDeSpline.dreamteck:
                    AddSpline(length);
                    break;
                default:
                    AddStraight();
                    break;
            }
        }

        void AddStraight() => _route.Add(_probe.Position + _probe.Forward * StraightReachMetres);

        void AddWaypoints(float length)
        {
            Transform next = _car.waypoint;
            if (next == null) AddStraight();
            for (int i = 0; i < MaxWaypointsAhead && next != null && _route.Length < length; i++)
            {
                _route.Add(LocalVehicleCapture.ToNumerics(next.position) - _mapOffset);
                Il2Cpp.WaiPointMEP script = next.GetComponent<Il2Cpp.WaiPointMEP>();
                // Na bifurcação o jogo sorteia a saída só ao chegar nela.
                if (script == null || script.altWayPoint != null) return;
                next = script.nextWayPoint;
            }
        }

        void AddSpline(float length)
        {
            SplineFollower follower = _car.scriptAndanteDreamteck;
            if (follower == null)
            {
                AddStraight();
                return;
            }
            double percent = follower.GetPercent();
            for (float ahead = 0f; ahead < length && percent < 1.0; ahead += SplineStepMetres)
            {
                percent = follower.Travel(percent, SplineStepMetres);
                _route.Add(LocalVehicleCapture.ToNumerics(follower.EvaluatePosition(percent)) - _mapOffset);
            }
        }

        public void Dispose()
        {
            if (_active == this) _active = null;
        }

        // O jogo decide se freia em RodaFisicaRaycasts e move o carro logo depois, no mesmo quadro.
        [HarmonyPatch(typeof(Il2Cpp.NovoAI_SegueWaypoint), nameof(Il2Cpp.NovoAI_SegueWaypoint.RodaFisicaRaycasts))]
        static class AfterNativeObstacleCheck
        {
            static void Postfix(Il2Cpp.NovoAI_SegueWaypoint __instance)
            {
                if (_active is not { _failed: false, Paused: false } guard || guard._boxes.Count == 0) return;
                try
                {
                    guard.Limit(__instance);
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    guard._failed = true;
                    MelonLogger.Warning($"[Multiplayer] tráfego nativo sem a parada para os ônibus: {e}");
                }
            }
        }
    }
}
