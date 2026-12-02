using System;
using System.IO;
using HarmonyLib;
using Il2CppVehiclePhysics;
using MelonLoader;
using PBSLoaderCommonExtra.Core.Diagnostics;
using PBSLoaderCommonExtra.Core.Manifest;
using PBSLoaderCommonExtra.Core.Physics;
using PBSLoaderCommonExtra.Core.Physics.Powertrain;
using PBSLoaderCommonExtra.Core.Physics.Systems;
using PBSLoaderCommonExtra.Core.Rendering;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Simulacao;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;
using VPVehicleController = Il2Cpp.VPVehicleController;

namespace PBSLoaderCommonExtra.Physics;

/// <summary>
/// Trem de força do Extra num ônibus Extra com <c>fisica.toml</c>: troca motor, câmbio e retarder do VPP por um
/// <see cref="DirectDrive"/> ligado no diferencial e o alimenta a cada passo físico com o torque da
/// <see cref="PowertrainSimulation"/>. Os ônibus do jogo e os pacotes sem <c>fisica.toml</c> não passam por aqui.
/// </summary>
internal sealed class ExtraPowertrain
{
    static ExtraPowertrain? _active;
    static bool _publishFailed;

    readonly MelonLogger.Instance _log;
    PowertrainSimulation? _simulation;
    PhysicsManifest? _physics;
    VPVehicleController? _vpp;
    DirectDrive? _drive;
    Block? _differential;
    int _differentialSlot;
    string? _busId;
    int _rewires;
    bool _wireFailed;
    double _vppFinalDrive;
    PowertrainOutput _last;
    bool _engineOn;
    EngineBlock _lastBlock;
    string? _lastLock;
    ChassisType? _chassisType;
    bool _twinSteerApplied;

    public ExtraPowertrain(MelonLogger.Instance log)
    {
        _log = log;
        _active = this;
        Ganchos.DepoisDaFisica += OnPhysicsStep;
    }

    /// <summary>Saída do último passo, para o inspetor e o som (E8).</summary>
    public PowertrainOutput Last => _last;

    /// <summary>O ônibus atual usa o trem de força do Extra.</summary>
    public bool Active => _drive is not null;

    /// <summary>O <c>fisica.toml</c> do ônibus atual, ou null (ônibus do jogo, sem arquivo ou com erro).</summary>
    public PhysicsManifest? Physics => _physics;

    /// <summary>
    /// Trava da partida vinda do painel (o motivo, ou null se pode). Vale para qualquer partida, inclusive a tecla do
    /// jogo, não só para o botão 3D.
    /// </summary>
    public Func<string?>? StartLock { get; set; }

    /// <summary>Arrefecimento, bateria e combustível do ônibus Extra atual, ou null fora dele.</summary>
    public SystemsSimulation? Systems { get; private set; }

    /// <summary>Retarder pedido, de 0 a 1 (0 sem retarder).</summary>
    public double RetarderFraction { get; private set; }

    /// <summary>Rotação na saída do câmbio do último passo, em rpm.</summary>
    public double TransmissionRpm { get; private set; }

    /// <summary>
    /// Fração do torque a manter no empurrador (1 = inteiro), vinda da <see cref="ExtraSuspension"/> pelo ângulo da
    /// articulação (antiencanivetamento); 1 fora de um articulado.
    /// </summary>
    public double ArticulationTorqueFraction { get; set; } = 1;

    /// <summary>Id do pacote do ônibus atual quando ele tem <c>fisica.toml</c> válido.</summary>
    public string? BusId => _busId;

    public void OnVehicleChanged()
    {
        Release();
        _simulation = null;
        _physics = null;
        _vpp = null;
        _busId = null;
        _rewires = 0;
        _wireFailed = false;
        _engineOn = false;
        _last = default;
        RetarderFraction = 0;
        TransmissionRpm = 0;
        _lastBlock = EngineBlock.None;
        _chassisType = null;
        _twinSteerApplied = false;
        Systems = null;
        if (!Veiculo.Existe || ExtraShaders.ExtraBusId(Veiculo.Pasta) is not { } busId) return;

        string packageDirectory = Path.GetDirectoryName(Veiculo.Pasta.TrimEnd('/', '\\'))!;
        _chassisType = PackageManifestReader.Read(packageDirectory).Manifest?.Chassis.Type;
        PhysicsReadResult read = PhysicsManifestReader.Read(packageDirectory);
        foreach (PackageDiagnostic diagnostic in read.Diagnostics) _log.Error($"{busId}: {diagnostic}");
        if (read.Missing || read.Manifest is null) return;

        _physics = read.Manifest;
        _busId = busId;
        _simulation = new PowertrainSimulation(read.Manifest);
        Systems = new SystemsSimulation(read.Manifest.Cooling, read.Manifest.Electrical, read.Manifest.Fuel, read.Manifest.Engine.IdleRpm);
        _engineOn = Veiculo.Motor.Ligado;
        if (_engineOn) _simulation.SetEngineRpm(read.Manifest.Engine.IdleRpm);
        _log.Msg($"{busId}: trem de força do Extra ({read.Manifest.Gearbox.Type}, {read.Manifest.Gearbox.Ratios.Count} marchas)");
    }

    // O VPP do ônibus pode montar (ou remontar) o grafo de blocos depois da troca de veículo; a religação feita antes
    // disso some e o motor do VPP volta a tracionar. Por isso a ligação é conferida a cada quadro e a cada passo físico.
    public void Tick()
    {
        if (_chassisType == ChassisType.TwinSteer6x2 && !_twinSteerApplied && Avancado.Vpp is { WasCollected: false } mainVpp)
            ApplyTwinFrontSteering(mainVpp);
        EnsureWired();
    }

    // No chassi trucado_frontal (6x2 com 2 eixos dianteiros esterçantes, ex.: VW 26.280), a casca usa 6x2_nodirectional
    // com o 2º eixo dianteiro no slot 3 (índice 2): registramos essas rodas no Steering do VPP em modo Steerable para
    // acompanhar o Ackermann automaticamente pelo Z do eixo.
    void ApplyTwinFrontSteering(VPVehicleController vpp)
    {
        if (vpp.axles is not { Length: >= 3 } axles || vpp.m_steering is not { } steering || vpp.m_wheelState is not { Length: >= 6 } states) return;
        var axle = axles[2];
        if (axle is null || axle.leftWheel == null || axle.rightWheel == null) return;
        axle.steeringMode = Steering.SteeringMode.Steerable;
        axle.steeringRatio = 1f;
        Vector3 leftPos = vpp.transform.InverseTransformPoint(axle.leftWheel.transform.position);
        Vector3 rightPos = vpp.transform.InverseTransformPoint(axle.rightWheel.transform.position);
        steering.AddWheel(states[4], leftPos, Steering.SteeringMode.Steerable, 1f);
        steering.AddWheel(states[5], rightPos, Steering.SteeringMode.Steerable, 1f);
        _twinSteerApplied = true;
        _log.Msg($"{_busId ?? "extra"}: 2º eixo dianteiro esterçante (trucado_frontal) ligado ao VPP");
    }

    bool EnsureWired()
    {
        if (_physics is null || _busId is null || DriveVpp() is not { } vpp) return false;
        if (_vpp?.Pointer != vpp.Pointer)
        {
            Release();
            _vpp = vpp;
            _wireFailed = false;
            _vppFinalDrive = vpp.differential.gearRatio > 0 ? vpp.differential.gearRatio : _physics.FinalDriveRatio;
        }

        foreach (VPVehicleController controller in Avancado.TodosVpp)
            if (Avancado.DoJogador(controller)) ApplyBrakes(controller, _physics.Brakes);

        if (IsWired(vpp)) return true;
        if (!_wireFailed) Rewire(vpp, _busId);
        return _drive is not null;
    }

    // Num articulado empurrador o motor fica no VPP do reboque, não no principal: o trem de força vai no VPP que tem
    // motor.
    VPVehicleController? DriveVpp()
    {
        if (_vpp is { WasCollected: false } current && Avancado.DoJogador(current)) return current;
        foreach (VPVehicleController candidate in Avancado.TodosVpp)
            if (Avancado.DoJogador(candidate) && candidate.m_engine != null) return candidate;
        return Avancado.Vpp;
    }

    bool IsWired(VPVehicleController vpp) =>
        _drive is not null && _differential is not null && vpp.m_retarder?.outputs?[0]?.input is null
        && _differential.inputs[_differentialSlot]?.output?.Pointer == _drive.Pointer;

    void Rewire(VPVehicleController vpp, string busId)
    {
        _drive = null;
        var link = vpp.m_retarder?.outputs?[0];
        Block? differential = link?.input;
        if (differential is null) return;

        var drive = new DirectDrive { maxMotorTorque = 1f, maxRpm = (float)VppBridge.UnlimitedRpm, damping = 0.95f, motorInput = 0f };
        int slot = link!.inputSlot;
        bool ok = Block.Connect(differential, slot, drive, 0) && drive.CheckConnections() && vpp.m_solver.Initialize(vpp.m_wheels, true);
        if (!ok)
        {
            _wireFailed = true;
            Block.Connect(differential, slot, vpp.m_retarder, 0);
            vpp.m_solver.Initialize(vpp.m_wheels, true);
            _log.Error($"{busId}: o VPP não aceitou o trem de força do Extra; o ônibus fica com o motor da casca");
            return;
        }

        _drive = drive;
        _differential = differential;
        _differentialSlot = slot;
        _rewires++;
        _log.Msg($"{busId}: VPP ligado ao trem de força do Extra (ligação {_rewires})");
    }

    // Devolve ao VPP o grafo original (retarder no diferencial), para nenhum DirectDrive ficar ligado com torque velho.
    void Release()
    {
        if (_drive is not null && _differential is not null && _vpp is { WasCollected: false } vpp && vpp.m_retarder is { } retarder)
        {
            _drive.motorInput = 0f;
            Block.Connect(_differential, _differentialSlot, retarder, 0);
            vpp.m_solver.Initialize(vpp.m_wheels, true);
        }

        _drive = null;
        _differential = null;
    }

    static void ApplyBrakes(VPVehicleController vpp, BrakesSection? brakes)
    {
        if (vpp.brakes is not { } settings) return;
        if (brakes?.MaxTorqueNm is { } service) settings.maxBrakeTorque = (float)service;
        if (brakes?.ParkingTorqueNm is { } parking) settings.handbrakeTorque = (float)parking;

        // No prefab articulado_pusher do jogo (BUS TRAILER), o eixo de tração vem com brakeCircuit = NoBrakes (3) e
        // m_brakes.m_wheelData fica vazio: sem isso o reboque tem brakeTorque = 0 e o creep do conversor no eixo traseiro
        // arrasta o vagão dianteiro mesmo com freio de serviço e freio de estacionamento aplicados.
        if (vpp.m_brakes is { m_wheelData.Count: 0 } block && vpp.axles is { Length: > 0 } axles
            && vpp.m_wheelState is { } states && vpp.m_wheels is { } wheels)
        {
            int wheelIndex = 0;
            for (int a = 0; a < axles.Length && wheelIndex + 1 < states.Length && wheelIndex + 1 < wheels.Length; a++, wheelIndex += 2)
            {
                var axle = axles[a];
                if (axle is null) continue;
                var circuit = axle.brakeCircuit == Brakes.BrakeCircuit.NoBrakes ? Brakes.BrakeCircuit.Rear : axle.brakeCircuit;
                axle.brakeCircuit = circuit;
                block.AddWheel(states[wheelIndex], wheels[wheelIndex], circuit, Brakes.LateralPosition.Left);
                block.AddWheel(states[wheelIndex + 1], wheels[wheelIndex + 1], circuit, Brakes.LateralPosition.Right);
            }
        }
    }

    // Raio da roda do último eixo, o de tração nos ônibus rígidos; a roda 0 costuma ser a dianteira.
    static double DrivenWheelRadius(VPVehicleController vpp)
    {
        var axles = vpp.axles;
        if (axles is { Length: > 0 } && axles[axles.Length - 1]?.leftWheel is { } wheel) return wheel.radius;
        return vpp.GetWheelRadius(0);
    }

    // Inércia rotacional das duas rodas do eixo de tração (I = ½·m·r² por roda, igual a VehiclePhysics.Wheel.RecalculateConstants).
    static double DrivenAxleWheelInertia(VPVehicleController vpp)
    {
        var axles = vpp.axles;
        if (axles is not { Length: > 0 } || axles[axles.Length - 1] is not { } axle) return 0;
        double inertia = 0;
        if (axle.leftWheel is { } left) inertia += 0.5 * left.mass * left.radius * left.radius;
        if (axle.rightWheel is { } right) inertia += 0.5 * right.mass * right.radius * right.radius;
        return inertia;
    }

    void OnPhysicsStep(VPVehicleController vpp)
    {
        if (_simulation is null || _physics is null || !EnsureWired() || vpp.Pointer != _vpp?.Pointer) return;
        var input = vpp.data.Get(Channel.Input);
        var output = _drive!.outputs[0];
        double fallbackRatio = vpp.differential.gearRatio > 0 ? vpp.differential.gearRatio : _physics.FinalDriveRatio;
        _vppFinalDrive = VppBridge.EffectiveDifferentialRatio(DrivenAxleWheelInertia(vpp), output?.I ?? 0, fallbackRatio);
        double vppShaft = output is { I: > 0f } ? output.L / output.I : 0;
        double speedMs = Veiculo.VelocidadeSinalKmh / 3.6;

        int key = input[InputData.Key];
        // Sem elétrica a válvula de combustível do diesel fecha; o jogo não leva a chave a desligado nesse caso.
        _engineOn = AllowedBySystems(VppBridge.EngineOn(_engineOn, key, _last.Stalled)) && Veiculo.EletricaLigada;
        double throttle = VppBridge.Pedal(input[InputData.Throttle]) * (Systems?.ThrottleFactor ?? 1);
        double shaftInertia = output?.I ?? 0;
        double inertia = VppBridge.EffectiveVppInertia(shaftInertia, Veiculo.Massa, DrivenWheelRadius(vpp), _vppFinalDrive, vppShaft, speedMs);
        var step = new PowertrainInput(
            Time.fixedDeltaTime,
            VppBridge.ModelShaft(vppShaft, _physics.FinalDriveRatio, _vppFinalDrive),
            Veiculo.VelocidadeSinalKmh,
            throttle,
            _engineOn,
            VppBridge.SelectorFromVpp(input[InputData.AutomaticGear]),
            input[InputData.ManualGear],
            VppBridge.Pedal(input[InputData.Clutch]),
            input[InputData.Retarder],
            VppBridge.ModelInertia(inertia, _physics.FinalDriveRatio, _vppFinalDrive));
        _last = _simulation.Step(step);
        RetarderFraction = _physics.Retarder is { Levels: > 0 } retarder ? Math.Clamp((double)step.RetarderLevel / retarder.Levels, 0, 1) : 0;
        TransmissionRpm = step.ShaftRadPerSec * 30 / Math.PI;
        double rawVppTorque = VppBridge.VppTorque(_last.DriveTorqueNm, _physics.FinalDriveRatio, _vppFinalDrive);
        double torqueCut = Math.Clamp(ArticulationTorqueFraction, 0, 1);
        _drive.motorInput = (float)(rawVppTorque * torqueCut);
        _drive.maxRpm = (float)VppBridge.VppMaxRpm(_last.MaxShaftRadPerSec, _physics.FinalDriveRatio, _vppFinalDrive);
        Systems?.Step(new SystemsInput(Time.fixedDeltaTime, _engineOn && !_last.Stalled, _last.EngineRpm, _last.EngineTorqueNm,
            _last.EngineLoad, throttle, Veiculo.VelocidadeKmh, key >= 0, key > 0 && !_engineOn));
    }

    // Os sistemas não ligam o motor, só impedem: a partida (sem combustível, quente demais, bateria fraca) e o
    // funcionamento (tanque vazio, corte de temperatura). Desligado por eles, o motor só volta com nova partida.
    bool AllowedBySystems(bool wanted)
    {
        if (wanted && !_engineOn && StartLock?.Invoke() is { } reason)
        {
            if (_lastLock != reason) _log.Msg($"{_busId}: partida travada pelo painel: {reason}");
            _lastLock = reason;
            return false;
        }

        _lastLock = null;
        if (!wanted || Systems is null) return wanted;
        EngineBlock block = _engineOn ? Systems.RunBlock : Systems.StartBlock;
        if (block != _lastBlock && block != EngineBlock.None)
            _log.Msg($"{_busId}: {(_engineOn ? "o motor parou" : "o motor não pegou")}: {BlockText(block)}");
        _lastBlock = block;
        return block == EngineBlock.None;
    }

    static string BlockText(EngineBlock block) => block switch
    {
        EngineBlock.NoFuel => "sem combustível",
        EngineBlock.Overheated => "temperatura no corte",
        _ => "bateria sem carga para a partida",
    };

    // O jogo deriva "motor ligado" (HUD, som, painel) do EngineWorking do canal do veículo, que antes vinha do motor do
    // VPP; agora é o motor do Extra que diz se está funcionando. Vai em todas as partes do articulado, porque o jogo e a
    // Utils leem o canal do VPP principal, que no empurrador não é o do motor.
    void Publish(VPVehicleController vpp)
    {
        if (_drive is null || !Avancado.DoJogador(vpp)) return;
        var vehicle = vpp.data.Get(Channel.Vehicle);
        bool working = _engineOn && !_last.Stalled;
        vehicle[VehicleData.EngineRpm] = VppBridge.ToDataBus(_last.EngineRpm);
        vehicle[VehicleData.EngineLoad] = VppBridge.ToDataBus(_last.EngineLoad);
        vehicle[VehicleData.EngineTorque] = VppBridge.ToDataBus(_last.EngineTorqueNm);
        vehicle[VehicleData.EngineWorking] = working ? 1 : 0;
        vehicle[VehicleData.EngineStalled] = _last.Stalled ? 1 : 0;
        vehicle[VehicleData.GearboxGear] = _last.Gear;
        vehicle[VehicleData.GearboxShifting] = _last.Shifting ? 1 : 0;
        vehicle[VehicleData.ClutchLock] = _last.ConverterLocked ? 1000 : 0;

        // VehicleBase.FixedUpdate recalcula wheelCol.canSleep logo antes de DoUpdateData: quando >= 50% das rodas de um
        // VPP estão com inTd == 0 e velocidade baixa (todas as 4 rodas do vagão dianteiro num articulado pusher), o VPP
        // liga canSleep = true e zera o micro-torque do PhysX WheelCollider, deixando as rodas "coladas" no chão mesmo
        // depois que o freio solta. Só desliga canSleep quando os freios estão soltos (ou o motorista está acelerando).
        vpp.vehicleSleepCriteria = VehicleBase.VehicleSleepCriteria.Relaxed;
        var input = vpp.data.Get(Channel.Input);
        bool brakesReleased = Ar.FreioEfetivo <= 0.01f && Ar.FreioMolas <= 0.01f && !Veiculo.Pedais.FreioDeMaoPuxado
            && input[InputData.Brake] <= 100 && input[InputData.Handbrake] <= 100;
        bool driverAccelerating = input[InputData.Throttle] > 100 && !Veiculo.Pedais.FreioDeMaoPuxado && Ar.FreioMolas <= 0.01f;
        if (working && (brakesReleased || driverAccelerating) && vpp.wheelState is { } wheels)
        {
            for (int i = 0; i < wheels.Length; i++)
                if (wheels[i]?.wheelCol is { } col) col.canSleep = false;
            if (vpp.cachedRigidbody is { } rb && rb.IsSleeping()) rb.WakeUp();
        }
    }

    // O VPP reescreve o canal do veículo com o motor dele (já desligado do grafo) a cada passo; a publicação do Extra
    // precisa vir depois, para o HUD, o som do jogo e a Utils lerem os valores do trem de força do Extra.
    [HarmonyPatch(typeof(VPVehicleController), "DoUpdateData")]
    static class PatchPublish
    {
        static void Postfix(VPVehicleController __instance)
        {
            if (_publishFailed) return;
            try
            {
                _active?.Publish(__instance);
            }
            catch (Exception e)
            {
                _publishFailed = true;
                MelonLogger.Error("[PBSLoaderCommonExtra] publicação do trem de força desligada após erro: " + e);
            }
        }
    }
}
