using System;
using System.Collections.Generic;
using MelonLoader;
using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Simulacao;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation
{
    /// <summary>Active failures end with the bus (D4).</summary>
    internal sealed class FailureSession : IDisposable
    {
        const string WearKey = "wearKm";
        // As listas de rodas e portas da Utils são reescaneadas a cada 2 s: o perfil espera elas se firmarem.
        const float ProfileDelaySeconds = 3f;
        const float SaveEverySeconds = 30f;

        readonly FailureSettings _settings;
        readonly UsageSampler _sampler = new();
        readonly EffectApplier _effects = new();
        FailureEngine? _engine;
        WearLedger? _wear;
        Gaveta? _drawer;
        Rigidbody? _body;
        int _generation = -1;
        float _readyAt, _saveAt;

        public FailureSession(FailureSettings settings)
        {
            _settings = settings;
            _settings.Changed += ApplyRules;
            Sdk.Quadro += Frame;
            Sdk.PassoFisico += PhysicsStep;
            Ganchos.PortaPedida += DoorRequested;
        }

        public FailureEngine? Engine => _engine;

        public event Action? FailuresChanged;

        public void Dispose()
        {
            _settings.Changed -= ApplyRules;
            Sdk.Quadro -= Frame;
            Sdk.PassoFisico -= PhysicsStep;
            Ganchos.PortaPedida -= DoorRequested;
            End(vehicleStillHere: Veiculo.Existe && Veiculo.Geracao == _generation);
        }

        public void Repair(FailureKind kind)
        {
            if (_engine == null || !_engine.Repair(kind)) return;
            _effects.Apply(_engine.Effects());
            SaveWear();
            FailuresChanged?.Invoke();
        }

        public void Force(FailureKind kind)
        {
            if (_engine?.Force(kind) == null) return;
            _effects.Apply(_engine.Effects());
            FailuresChanged?.Invoke();
        }

        void Frame()
        {
            if (Veiculo.Geracao != _generation)
            {
                End(vehicleStillHere: false);
                _generation = Veiculo.Geracao;
                _readyAt = Time.time + ProfileDelaySeconds;
            }
            if (_engine == null && !TryBegin()) return;
            if (Sdk.ModoSeguro || !Veiculo.Existe) { End(vehicleStillHere: false); return; }

            float dt = Time.deltaTime;
            _effects.Frame(dt);
            if (_sampler.Frame(dt, out UsageSample sample))
            {
                IReadOnlyList<ActiveFailure> raised = _engine!.Step(sample);
                _effects.Apply(_engine.Effects());
                if (raised.Count > 0)
                {
                    foreach (ActiveFailure failure in raised) MelonLogger.Msg($"[Falhas] {failure.Kind} ({failure.Detail}) aos {failure.SinceSeconds:0} s");
                    FailuresChanged?.Invoke();
                }
            }
            if (Time.time >= _saveAt) SaveWear();
        }

        bool TryBegin()
        {
            if (Sdk.ModoSeguro || Sdk.Fase != Fase.Dirigindo || !Veiculo.Existe || Veiculo.Fisica != FisicaVeiculo.Vpp || Time.time < _readyAt) return false;
            VehicleProfile profile = ReadProfile();
            _drawer = Salvos.DoOnibus(PBSLoaderCommonFailuresSimulationMod.ModName);
            _wear = WearLedger.FromArray(_drawer.Ler<double[]?>(WearKey, null));
            ulong sessionSeed = _settings.Seed != 0 ? (ulong)(uint)_settings.Seed : NewSeed();
            _engine = new FailureEngine(SeededRandom.Mix(sessionSeed, 0, profile.VehicleId), _settings.Rules, FailureTuning.Default, profile, _wear, UsageSampler.AmbientCelsius());
            _body = Avancado.Vpp != null ? Avancado.Vpp.GetComponent<Rigidbody>() : null;
            _sampler.Reset();
            _saveAt = Time.time + SaveEverySeconds;
            MelonLogger.Msg($"[Falhas] {profile.VehicleId}: {profile.WheelCount} rodas, {profile.DoorCount} portas, AC {profile.HasAirConditioning}, " +
                $"manual {profile.ManualGearbox} ({profile.ForwardGears} marchas), ar {profile.HasAirSystem}; regras {_settings.Rules}");
            FailuresChanged?.Invoke();
            return true;
        }

        void End(bool vehicleStillHere)
        {
            if (_engine == null) return;
            SaveWear();
            if (vehicleStillHere) _effects.Clear(); else _effects.Forget();
            _engine = null;
            _wear = null;
            _drawer = null;
            _body = null;
            _sampler.Reset();
            FailuresChanged?.Invoke();
        }

        void ApplyRules()
        {
            if (_engine == null) return;
            if (_engine.ApplyRules(_settings.Rules).Count == 0) return;
            _effects.Apply(_engine.Effects());
            FailuresChanged?.Invoke();
        }

        void PhysicsStep()
        {
            if (_engine == null) return;
            _sampler.PhysicsStep(_body, Time.fixedDeltaTime);
            _effects.PhysicsStep();
        }

        void DoorRequested(PedidoDePorta request)
        {
            // "Todas as portas" chama as doze portas possíveis; só conta a que existe neste ônibus.
            if (_engine == null || request.Cancelado || request.Porta == null) return;
            if (EffectGate.LockedDoor is var (side, number) && request.Lado == side && request.Numero == number)
            {
                request.Cancelar(PBSLoaderCommonFailuresSimulationMod.ModName);
                return;
            }
            _sampler.CountDoorCycle();
        }

        void SaveWear()
        {
            _saveAt = Time.time + SaveEverySeconds;
            if (_wear == null || _drawer == null) return;
            _drawer.Gravar(WearKey, _wear.ToArray());
        }

        static ulong NewSeed()
        {
            Span<byte> bytes = stackalloc byte[8];
            System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
            return BitConverter.ToUInt64(bytes);
        }

        static VehicleProfile ReadProfile()
        {
            bool manual = Veiculo.Cambio.Manual && !Veiculo.Cambio.Automatizado;
            int forwardGears = 0;
            try { forwardGears = Avancado.Vpp?.gearbox?.forwardGearRatios?.Length ?? 0; }
            catch (Exception e) { MelonLogger.Warning($"[Falhas] marchas: {e.Message}"); }
            string id = string.IsNullOrWhiteSpace(Veiculo.Nome) ? "bus" : Veiculo.Nome;
            return new VehicleProfile(id, Veiculo.Rodas.Todas.Count, Veiculo.Portas.Todas.Count, Veiculo.Cabine.TemArCondicionado,
                manual, forwardGears, Ar.Simulando);
        }
    }
}
