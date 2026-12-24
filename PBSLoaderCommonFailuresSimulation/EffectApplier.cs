using System;
using MelonLoader;
using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Simulacao;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation
{
    /// <summary>
    /// Each change has its undo here, because the game does not restore the engine key, the gearbox override or the
    /// exhaust smoke by itself.
    /// </summary>
    internal sealed class EffectApplier
    {
        const float FlatSpringFactor = 0.35f, JackSpringFactor = 2f;
        const float FlatDragNewtons = 6000f;
        const float SmokeExtra = 6f;
        const float SmokeStep = 0.05f;

        EffectPlan _current = EffectPlan.None;
        float? _originalSmoke;
        float _appliedSmoke;
        Rigidbody? _flatBody;
        int? _raisedWheel;
        float _raised;

        public EffectPlan Current => _current;

        public void Apply(EffectPlan plan)
        {
            EffectPlan before = _current;
            _current = plan;
            EffectGate.ThrottleCap = (float)plan.ThrottleCap;
            EffectGate.EngineDisabled = plan.EngineDisabled;
            EffectGate.BlockedGear = plan.BlockedGear;
            EffectGate.AirConditioningBroken = plan.AirConditioningBroken;
            EffectGate.WipersBroken = plan.WipersBroken;
            SetLockedDoor(plan.LockedDoor);
            if (plan.FlatWheel != before.FlatWheel) RestoreWheel(before.FlatWheel);
            if (plan.GearStuck != before.GearStuck) SetGearStuck(plan.GearStuck);
            if (plan.AirConditioningBroken && !before.AirConditioningBroken && Veiculo.Cabine.ArCondicionadoLigado)
                EffectGate.Force(c => c.ClicouLigaDesligaArCondicionado());
            if (plan.WipersBroken && !before.WipersBroken) StopWipers();
            if (before.EngineDisabled && !plan.EngineDisabled) Comandos.Motor(true);
            SetSmoke((float)plan.SmokeLevel);
        }

        public void Clear()
        {
            Apply(EffectPlan.None);
            Forget();
        }

        /// <summary>
        /// Drops the state of a bus that is already gone, without touching the game: the undo would land on the next bus
        /// (crank its engine, put it in neutral, copy the old smoke setting).
        /// </summary>
        public void Forget()
        {
            _current = EffectPlan.None;
            _originalSmoke = null;
            _appliedSmoke = 0f;
            _flatBody = null;
            _raisedWheel = null;
            EffectGate.Reset();
        }

        public void Frame(float dt)
        {
            if (_current.AirLeakLitersPerSecond > 0 && dt > 0f)
                Ar.Gastar(PBSLoaderCommonFailuresSimulationMod.ModName, (float)_current.AirLeakLitersPerSecond * dt);
        }

        /// <summary>The jack takes the weight off a wheel, from 0 (none) to 1. The corner of the bus goes up on a stiffer spring.</summary>
        public void RaiseWheel(int index, float amount)
        {
            if (amount <= 0f && _raisedWheel != index) return;
            if (amount <= 0f) RestoreSpring(index);
            _raisedWheel = amount > 0f ? index : null;
            _raised = amount;
        }

        /// <summary>The VPP resets the spring each step.</summary>
        public void PhysicsStep()
        {
            if (_raisedWheel is int raised) HoldRaised(raised);
            else DragFlatWheel();
        }

        void HoldRaised(int index)
        {
            if (!TryWheel(index, out Roda wheel) || wheel.Jogo == null) return;
            float onTheGround = _current.FlatWheel == index ? FlatSpringFactor : 1f;
            wheel.Jogo.runtimeSpringRate = wheel.Jogo.springRate * Mathf.Lerp(onTheGround, JackSpringFactor, _raised);
            Rigidbody? body = wheel.Controlador != null ? wheel.Controlador.GetComponent<Rigidbody>() : null;
            if (body != null) body.WakeUp();
        }

        void DragFlatWheel()
        {
            if (_current.FlatWheel is not int index || !TryWheel(index, out Roda wheel) || wheel.Jogo == null) return;
            wheel.Jogo.runtimeSpringRate = wheel.Jogo.springRate * FlatSpringFactor;
            _flatBody ??= wheel.Controlador != null ? wheel.Controlador.GetComponent<Rigidbody>() : null;
            if (_flatBody == null || Veiculo.Raiz == null) return;
            Vector3 at = Veiculo.Raiz.TransformPoint(wheel.PosicaoLocal);
            Vector3 forward = Veiculo.Raiz.forward;
            float along = Vector3.Dot(_flatBody.GetPointVelocity(at), forward);
            if (Mathf.Abs(along) < 0.1f) return;
            _flatBody.AddForceAtPosition(-Mathf.Sign(along) * FlatDragNewtons * forward, at);
        }

        static bool TryWheel(int index, out Roda wheel)
        {
            var wheels = Veiculo.Rodas.Todas;
            wheel = index >= 0 && index < wheels.Count ? wheels[index] : null!;
            return wheel != null;
        }

        void RestoreWheel(int? before)
        {
            _flatBody = null;
            if (before is int old) RestoreSpring(old);
        }

        static void RestoreSpring(int index)
        {
            if (TryWheel(index, out Roda wheel) && wheel.Jogo != null) wheel.Jogo.runtimeSpringRate = wheel.Jogo.springRate;
        }

        static void SetLockedDoor(int? index)
        {
            var doors = Veiculo.Portas.Todas;
            if (index is int i && i >= 0 && i < doors.Count) EffectGate.LockedDoor = (doors[i].Lado, doors[i].Numero);
            else EffectGate.LockedDoor = null;
        }

        static void SetGearStuck(bool stuck)
        {
            if (stuck)
            {
                // Em neutro ou ré o ônibus não iria a lugar nenhum: a falha prende a primeira para ele chegar à garagem.
                EffectGate.StuckGear = Math.Max(1, Veiculo.Cambio.Marcha);
                return;
            }
            EffectGate.StuckGear = null;
            EffectGate.ReleaseAutoShiftOverride();
            // Solto o câmbio, ele fica em neutro: o motorista escolhe a marcha de novo, sem o ônibus sair sozinho.
            if (Veiculo.Cambio.Manual) Conducao.Marcha(PBSLoaderCommonFailuresSimulationMod.ModName, 0);
            else Comandos.Marcha(0);
        }

        static void StopWipers()
        {
            var controls = Avancado.Controles;
            if (controls == null) return;
            try
            {
                controls.limpadoresAtivados = false;
                controls.limpadoresRapidosLigados = false;
            }
            catch (Exception e) { MelonLogger.Warning($"[Falhas] limpador: {e.Message}"); }
        }

        void SetSmoke(float level)
        {
            if (Mathf.Abs(level - _appliedSmoke) < SmokeStep && !(level == 0f && _appliedSmoke > 0f)) return;
            var controls = Avancado.Controles;
            if (controls == null) return;
            try
            {
                _originalSmoke ??= controls.multiplicadorFumacaEscapamento;
                controls.multiplicadorFumacaEscapamento = _originalSmoke.Value * (1f + SmokeExtra * level);
                ParticleSystem smoke = controls.fumacaEscapamento;
                if (level > 0f && smoke != null && !smoke.isPlaying) smoke.Play();
                _appliedSmoke = level;
            }
            catch (Exception e) { MelonLogger.Warning($"[Falhas] fumaça: {e.Message}"); }
        }
    }
}
