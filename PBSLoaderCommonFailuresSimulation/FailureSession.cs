using System;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;
using PBSLoaderCommonFailuresSimulation.Core;
using PBSLoaderCommonFailuresSimulation.Core.Repair;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Partida;
using PBSLoaderCommonUtils.Simulacao;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace PBSLoaderCommonFailuresSimulation
{
    /// <summary>
    /// Exists as a simulation only while the rules let something fail: off, there is no engine, and with it no gauge, no light and
    /// no workshop. Active failures end with the bus (D4).
    /// </summary>
    internal sealed class FailureSession : IDisposable
    {
        public const string LocalAuthor = "local";
        const string WearKey = "wearKm";
        const string HistoryKey = "serviceHistory";
        // As listas de rodas e portas da Utils são reescaneadas a cada 2 s: o perfil espera elas se firmarem.
        const float ProfileDelaySeconds = 3f;
        const float SaveEverySeconds = 30f;

        readonly FailureSettings _settings;
        readonly UsageSampler _sampler = new();
        readonly EffectApplier _effects = new();
        FailureRules _rules;
        FailureEngine? _engine;
        WearLedger? _wear;
        Gaveta? _drawer;
        Rigidbody? _body;
        List<ServiceRecord> _history = new();
        ulong _meterSeed;
        int _generation = -1;
        float _readyAt, _saveAt;

        public FailureSession(FailureSettings settings)
        {
            _settings = settings;
            _rules = settings.Rules;
            _settings.Changed += ApplyRules;
            Sdk.Quadro += Frame;
            Sdk.PassoFisico += PhysicsStep;
            Ganchos.PortaPedida += DoorRequested;
        }

        /// <summary>null while no bus is being simulated.</summary>
        public FailureEngine? Engine => _engine;

        /// <summary>null while no bus is being simulated.</summary>
        public VehicleProfile? Profile { get; private set; }

        /// <summary>Parts replaced on this bus, oldest first, from every match.</summary>
        public IReadOnlyList<ServiceRecord> History => _history;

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

        public bool IsLeakingAir => _effects.Current.AirLeakLitersPerSecond > 0;

        public PartReading Read(VehiclePart part) => PartMeter.Read(part, FailureOf(part), _meterSeed);

        /// <summary>Puts a new part in. On a healthy part nothing changes besides the history.</summary>
        public void Replace(VehiclePart part, string author)
        {
            if (_engine == null || _drawer == null) return;
            ActiveFailure? failure = FailureOf(part);
            _history.Add(new ServiceRecord(DateTimeOffset.Now, author, part.Kind, part.Index, failure?.Kind));
            _drawer.Gravar(HistoryKey, _history);
            MelonLogger.Msg($"[Falhas] {author} trocou {part.Kind} {part.Index} ({(failure != null ? "tinha defeito" : "estava boa")})");
            if (failure != null) Repair(failure.Kind);
        }

        ActiveFailure? FailureOf(VehiclePart part) => _engine?.Active.FirstOrDefault(part.IsBrokenBy);

        public void Force(FailureKind kind, int? detail = null)
        {
            if (_engine?.Force(kind, detail) == null) return;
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
            if (!_rules.IsActive || Sdk.ModoSeguro || Sdk.Fase != Fase.Dirigindo || !Veiculo.Existe || Veiculo.Fisica != FisicaVeiculo.Vpp || Time.time < _readyAt) return false;
            VehicleProfile profile = ReadProfile();
            _drawer = Salvos.DoOnibus(PBSLoaderCommonFailuresSimulationMod.ModName);
            _wear = WearLedger.FromArray(_drawer.Ler<double[]?>(WearKey, null));
            _history = _drawer.Ler<List<ServiceRecord>?>(HistoryKey, null) ?? new List<ServiceRecord>();
            WorkshopRules? session = BusWorkshop.SessionRules;
            ulong sessionSeed = session?.Seed ?? (_settings.Seed != 0 ? (ulong)(uint)_settings.Seed : NewSeed());
            Profile = profile;
            _meterSeed = SeededRandom.Mix(sessionSeed, session?.PlayerId ?? 0, profile.VehicleId);
            _engine = new FailureEngine(_meterSeed, _rules, FailureTuning.Default, profile, _wear, UsageSampler.AmbientCelsius());
            _body = Avancado.Vpp != null ? Avancado.Vpp.GetComponent<Rigidbody>() : null;
            _sampler.Reset();
            _saveAt = Time.time + SaveEverySeconds;
            MelonLogger.Msg($"[Falhas] {profile.VehicleId}: {profile.WheelCount} rodas, {profile.DoorCount} portas, AC {profile.HasAirConditioning}, " +
                $"manual {profile.ManualGearbox} ({profile.ForwardGears} marchas), ar {profile.HasAirSystem}; regras {_rules}");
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
            _history = new List<ServiceRecord>();
            Profile = null;
            _body = null;
            _sampler.Reset();
            FailuresChanged?.Invoke();
        }

        void ApplyRules()
        {
            _rules = _settings.Rules;
            if (_engine == null) return;
            if (!_rules.IsActive)
            {
                End(vehicleStillHere: Veiculo.Existe && Veiculo.Geracao == _generation);
                return;
            }
            if (_engine.ApplyRules(_rules).Count == 0) return;
            _effects.Apply(_engine.Effects());
            FailuresChanged?.Invoke();
        }

        /// <summary>Raises the corner of a wheel with the jack, from 0 (on the ground) to 1.</summary>
        public void RaiseWheel(int index, float amount) => _effects.RaiseWheel(index, amount);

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
