using System;
using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Mundo;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation
{
    /// <summary>
    /// Samples have a fixed length of game time, which keeps two machines with different frame rates close to the
    /// same failure point.
    /// </summary>
    internal sealed class UsageSampler
    {
        public const float SampleSeconds = 0.5f;
        const float HardBrakeMetersPerSecond2 = 3.5f;
        const float ImpactMetersPerSecond = 1.2f;
        const float ImpactCooldownSeconds = 0.4f;
        const float HarshShiftRevs = 0.9f;
        const float ClutchPressed = 0.3f;

        float _seconds, _distance, _rpmTime, _loadTime, _runningTime, _speedAtStart = -1f;
        int _doors, _shifts, _harshShifts, _impacts, _lastGear = int.MinValue;
        float _lastVerticalSpeed = float.NaN, _impactCooldown;

        public void Reset()
        {
            _seconds = _distance = _rpmTime = _loadTime = _runningTime = 0f;
            _speedAtStart = -1f;
            _doors = _shifts = _harshShifts = _impacts = 0;
            _lastGear = int.MinValue;
            _lastVerticalSpeed = float.NaN;
            _impactCooldown = 0f;
        }

        public void CountDoorCycle() => _doors++;

        public bool Frame(float dt, out UsageSample sample)
        {
            sample = default;
            if (dt <= 0f) return false;
            float speed = Mathf.Abs(Veiculo.VelocidadeKmh) / 3.6f;
            if (_speedAtStart < 0f) _speedAtStart = speed;
            _seconds += dt;
            _distance += speed * dt;
            float revs = Veiculo.Motor.RpmMax > 0f ? Veiculo.Motor.Rpm / Veiculo.Motor.RpmMax : 0f;
            if (Veiculo.Motor.Ligado)
            {
                _runningTime += dt;
                _rpmTime += revs * dt;
                _loadTime += Veiculo.Motor.Carga * dt;
            }
            CountShift(revs, speed);
            if (_seconds < SampleSeconds) return false;

            bool running = _runningTime >= _seconds * 0.5f;
            float decel = (_speedAtStart - speed) / _seconds;
            sample = new UsageSample(
                _seconds,
                _distance,
                running,
                _runningTime > 0f ? _rpmTime / _runningTime : 0f,
                _runningTime > 0f ? _loadTime / _runningTime : 0f,
                AmbientCelsius(),
                _doors,
                _shifts,
                _harshShifts,
                _impacts,
                decel >= HardBrakeMetersPerSecond2 ? 1 : 0,
                Veiculo.Cabine.ArCondicionadoLigado ? Math.Max(1, Veiculo.Cabine.ArCondicionadoVentilador) : 0,
                Veiculo.Cabine.Limpadores);
            int gear = _lastGear;
            float vertical = _lastVerticalSpeed, cooldown = _impactCooldown;
            Reset();
            _lastGear = gear;
            _lastVerticalSpeed = vertical;
            _impactCooldown = cooldown;
            _speedAtStart = speed;
            return true;
        }

        public void PhysicsStep(Rigidbody? body, float dt)
        {
            if (body == null) { _lastVerticalSpeed = float.NaN; return; }
            float vertical = body.velocity.y;
            _impactCooldown = Mathf.Max(0f, _impactCooldown - dt);
            if (!float.IsNaN(_lastVerticalSpeed) && _impactCooldown <= 0f && Mathf.Abs(vertical - _lastVerticalSpeed) >= ImpactMetersPerSecond)
            {
                _impacts++;
                _impactCooldown = ImpactCooldownSeconds;
            }
            _lastVerticalSpeed = vertical;
        }

        void CountShift(float revs, float speed)
        {
            int gear = Veiculo.Cambio.Marcha;
            if (_lastGear == int.MinValue) { _lastGear = gear; return; }
            if (gear == _lastGear) return;
            _shifts++;
            bool reversedWhileMoving = Math.Sign(gear) != Math.Sign(_lastGear) && gear != 0 && _lastGear != 0 && speed > 1f;
            bool driverShifts = Veiculo.Cambio.Manual && !Veiculo.Cambio.Automatizado;
            bool abusive = driverShifts && (Veiculo.Pedais.Embreagem < ClutchPressed || revs > HarshShiftRevs);
            if (reversedWhileMoving || abusive) _harshShifts++;
            _lastGear = gear;
        }

        // O jogo não tem temperatura externa.
        internal static double AmbientCelsius()
        {
            if (!Tempo.Existe) return 25;
            double hours = Tempo.HoraDecimal;
            double celsius = 23 + 7 * Math.Cos((hours - 15) / 24.0 * 2 * Math.PI);
            return Clima.Chovendo ? celsius - 4 : celsius;
        }
    }
}
