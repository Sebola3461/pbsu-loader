using System;
using System.Collections.Generic;
using MelonLoader;
using PBSLoaderCommonExtra.Core.Physics.Suspension;
using PBSLoaderCommonUtils;
using PBSLoaderCommonUtils.Entrada;
using PBSLoaderCommonUtils.Interface;
using PBSLoaderCommonUtils.Simulacao;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;
using VPVehicleController = Il2Cpp.VPVehicleController;
using VPWheelCollider = Il2Cpp.VPWheelCollider;

namespace PBSLoaderCommonExtra.Physics;

/// <summary>
/// Suspensão e articulação do Extra num ônibus Extra com <c>[suspensao]</c>/<c>[articulacao]</c> no <c>fisica.toml</c>:
/// a cada passo físico ajusta mola, amortecedor e fixação de cada roda de todos os VPP do ônibus (o articulado tem um
/// por parte) e, ao entrar no ônibus, o amortecimento e o limite das juntas entre as partes.
/// </summary>
internal sealed class ExtraSuspension
{
    // Pressão abaixo da qual a válvula de proteção não deixa a suspensão encher, para não roubar ar do freio.
    const float MinimumAirBar = 5.5f;
    const string AirSource = "suspensao";
    const float JointRetrySeconds = 1f;
    const float JointGiveUpSeconds = 15f;

    sealed class Wheel
    {
        public VPWheelCollider Collider = null!;
        public WheelSuspension Model = null!;
        public int Axle;
        public float OriginalAnchor;
        public float OriginalSpring;
        public float OriginalDamper;
        public WheelInput Input;
    }

    readonly string _modName;
    readonly MelonLogger.Instance _log;
    readonly ExtraPowertrain _powertrain;
    readonly Dictionary<IntPtr, Wheel> _wheels = new();
    readonly List<Wheel> _stepWheels = new();
    readonly List<(WheelPrepared, double, int, double, double)> _valves = new();
    readonly Dictionary<int, (double Sum, int Count)> _axleLoads = new();
    SuspensionControl _control = new(null);
    SuspensionSection? _section;
    bool _jointsDone;
    float _jointsSince, _nextJointTry;

    public ExtraSuspension(string modName, MelonLogger.Instance log, ExtraPowertrain powertrain)
    {
        _modName = modName;
        _log = log;
        _powertrain = powertrain;
        Ganchos.DepoisDaFisica += OnPhysicsStep;
        Atalhos.Registrar(modName, "Ajoelhar", "Ajoelhar o ônibus", "Ctrl+Alt+K", ToggleKneel, "Abaixa o lado da porta (parado)");
        Atalhos.Registrar(modName, "Elevar", "Elevar o ônibus", "Ctrl+Alt+L", ToggleLift, "Sobe a suspensão (até 30 km/h)");
    }

    /// <summary>Ajoelhado.</summary>
    public bool Kneeling => _control.Kneeling;

    /// <summary>Elevado.</summary>
    public bool Lifted => _control.Lifted;

    public void OnVehicleChanged()
    {
        RestoreWheels();
        _jointsDone = false;
        _jointsSince = Time.unscaledTime;
        _nextJointTry = 0;
        _section = _powertrain.Physics?.Suspension;
        _control = new SuspensionControl(_section);
    }

    public void Tick()
    {
        if (_section is null && _wheels.Count > 0) RestoreWheels();
        if (_jointsDone || _powertrain.Physics?.Articulation is not { } articulation || Time.unscaledTime < _nextJointTry) return;
        _nextJointTry = Time.unscaledTime + JointRetrySeconds;
        int joints = ConfigureJoints(articulation);
        if (joints > 0 || Time.unscaledTime - _jointsSince > JointGiveUpSeconds)
        {
            _jointsDone = true;
            _log.Msg($"{_powertrain.BusId}: articulação ajustada em {joints} junta(s)");
        }
    }

    void RestoreWheels()
    {
        foreach (Wheel wheel in _wheels.Values)
        {
            if (wheel.Collider == null || wheel.Collider.WasCollected) continue;
            wheel.Collider.suspensionAnchor = wheel.OriginalAnchor;
            wheel.Collider.springRate = wheel.OriginalSpring;
            wheel.Collider.damperRate = wheel.OriginalDamper;
        }

        _wheels.Clear();
    }

    void ToggleKneel()
    {
        if (_control.ToggleKneel(Veiculo.VelocidadeKmh)) { BeginTransition(); return; }
        if (_control.HasKneel && !_control.Kneeling)
            Avisos.Notificar(_modName, "ajoelhar", Gravidade.Info, "Ajoelhar só com o ônibus parado", "", 3f);
    }

    void ToggleLift()
    {
        if (_control.ToggleLift(Veiculo.VelocidadeKmh)) BeginTransition();
    }

    void BeginTransition()
    {
        foreach (Wheel wheel in _wheels.Values) wheel.Model.BeginTransition();
    }

    static bool AirAvailable() => !Ar.Simulando || Ar.Pressao >= MinimumAirBar;

    void OnPhysicsStep(VPVehicleController vpp)
    {
        if (_section is null || Avancado.Vpp is not { } mainVpp) return;
        if (_control.ApplySpeedLimits(Veiculo.VelocidadeKmh)) BeginTransition();
        var states = vpp.m_wheelState;
        if (states is null) return;
        bool main = vpp.Pointer == mainVpp.Pointer;
        float dt = Time.fixedDeltaTime;

        _stepWheels.Clear();
        _axleLoads.Clear();
        for (int i = 0; i < states.Length; i++)
        {
            var state = states[i];
            if (state?.wheelCol is not { } collider) continue;
            Wheel wheel = WheelFor(vpp, collider, main);
            wheel.Input = new WheelInput(state.suspensionCompression, state.downforce, collider.suspensionDistance, collider.suspensionAnchor, state.grounded);
            _stepWheels.Add(wheel);
            if (!state.grounded) continue;
            _axleLoads.TryGetValue(wheel.Axle, out var entry);
            _axleLoads[wheel.Axle] = (entry.Sum + state.downforce, entry.Count + 1);
        }

        _valves.Clear();
        foreach (Wheel wheel in _stepWheels)
        {
            if (_axleLoads.TryGetValue(wheel.Axle, out var load)) wheel.Input = wheel.Input with { LoadN = load.Sum / load.Count };
            _valves.Add((wheel.Model.Prepare(dt, wheel.Input), _control.OffsetFor(wheel.Model), ValveGroup(wheel, main), wheel.Input.Anchor, wheel.Input.TravelM));
        }

        double[] errors = SuspensionValves.Errors(_valves);
        bool airAvailable = AirAvailable();
        double air = 0;
        for (int i = 0; i < _stepWheels.Count; i++)
        {
            Wheel wheel = _stepWheels[i];
            WheelOutput output = wheel.Model.Apply(dt, wheel.Input, _valves[i].Item1, errors[i], airAvailable);
            if (output.SpringNPerM is { } spring) wheel.Collider.springRate = (float)spring;
            if (output.DamperNsPerM is { } damper) wheel.Collider.damperRate = (float)damper;
            wheel.Collider.suspensionAnchor = (float)output.Anchor;
            air += output.AirLiters;
        }

        if (air > 0 && Ar.Simulando) Ar.Gastar(AirSource, (float)air);
    }

    // Nivelamento em três pontos na frente (válvula central no eixo dianteiro, uma por lado atrás) e uma válvula central
    // por eixo nas partes de trás: a rolagem delas já vem da junta, e válvulas por lado ali brigam com a frente,
    // torcem o ônibus e tiram carga da roda de tração interna na curva.
    static int ValveGroup(Wheel wheel, bool main) =>
        !main ? wheel.Axle : wheel.Axle == 0 ? 0 : SuspensionValves.OwnValve;

    Wheel WheelFor(VPVehicleController vpp, VPWheelCollider collider, bool main)
    {
        if (_wheels.TryGetValue(collider.Pointer, out Wheel? wheel)) return wheel;
        (int axle, bool right) = Locate(vpp, collider);
        // As partes traseiras do articulado nunca contam como eixo dianteiro.
        int globalAxle = main ? axle : axle + 100;
        wheel = new Wheel
        {
            Collider = collider,
            Model = new WheelSuspension(_section!, _control.IsKneelWheel(globalAxle, right)),
            Axle = globalAxle,
            OriginalAnchor = collider.suspensionAnchor,
            OriginalSpring = collider.springRate,
            OriginalDamper = collider.damperRate,
        };
        _wheels[collider.Pointer] = wheel;
        return wheel;
    }

    static (int Axle, bool Right) Locate(VPVehicleController vpp, VPWheelCollider collider)
    {
        var axles = vpp.axles;
        for (int i = 0; axles != null && i < axles.Length; i++)
        {
            if (axles[i]?.leftWheel?.Pointer == collider.Pointer) return (i, false);
            if (axles[i]?.rightWheel?.Pointer == collider.Pointer) return (i, true);
        }

        return (50, collider.transform.localPosition.x > 0);
    }

    // As juntas do template ligam os corpos das partes do ônibus. O drive angular sem mola faz o papel do amortecedor
    // hidráulico da articulação.
    static int ConfigureJoints(ArticulationSection articulation)
    {
        var bodies = new HashSet<IntPtr>();
        foreach (VPVehicleController vpp in Avancado.TodosVpp)
            if (Avancado.DoJogador(vpp) && vpp.cachedRigidbody != null) bodies.Add(vpp.cachedRigidbody.Pointer);

        int count = 0;
        foreach (ConfigurableJoint joint in UnityEngine.Object.FindObjectsOfType<ConfigurableJoint>())
        {
            if (joint.connectedBody == null || !bodies.Contains(joint.connectedBody.Pointer)) continue;
            Rigidbody own = joint.GetComponent<Rigidbody>();
            if (own == null || !bodies.Contains(own.Pointer)) continue;
            ConfigureJoint(joint, articulation);
            count++;
        }

        return count;
    }

    // A junta do template torce em torno do eixo lateral, e guinada e rolagem são os dois swings do PhysX, que dividem
    // um limite em cone elíptico: com a rolagem da curva o cone corta a guinada muito antes do limite dela e as partes
    // batem. O eixo de torção passa para a vertical (guinada com limite próprio) e o cone fica com rolagem e arfagem,
    // com os limites que o template dava a elas. Roda logo depois de o ônibus aparecer, ainda reto.
    static void ConfigureJoint(ConfigurableJoint joint, ArticulationSection articulation)
    {
        Vector3[] axes = { joint.axis.normalized, joint.secondaryAxis.normalized, Vector3.Cross(joint.axis, joint.secondaryAxis).normalized };
        float[] limits = { Mathf.Max(Mathf.Abs(joint.lowAngularXLimit.limit), Mathf.Abs(joint.highAngularXLimit.limit)), joint.angularYLimit.limit, joint.angularZLimit.limit };
        int vertical = MostAligned(axes, joint.transform.InverseTransformDirection(Vector3.up), -1);
        int longitudinal = MostAligned(axes, Vector3.forward, vertical);
        int lateral = 3 - vertical - longitudinal;

        joint.axis = axes[vertical];
        joint.secondaryAxis = axes[longitudinal];
        float yaw = (float)articulation.LimitDegrees;
        joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Limited;
        joint.lowAngularXLimit = joint.lowAngularXLimit with { limit = -yaw };
        joint.highAngularXLimit = joint.highAngularXLimit with { limit = yaw };
        joint.angularYLimit = joint.angularYLimit with { limit = limits[longitudinal] };
        joint.angularZLimit = joint.angularZLimit with { limit = limits[lateral] };
        joint.rotationDriveMode = RotationDriveMode.XYAndZ;
        joint.angularXDrive = new JointDrive { positionSpring = 0f, positionDamper = (float)articulation.DampingNmsPerRad, maximumForce = float.MaxValue };
        joint.angularYZDrive = new JointDrive { maximumForce = float.MaxValue };
    }

    static int MostAligned(Vector3[] axes, Vector3 direction, int skip)
    {
        int best = -1;
        for (int i = 0; i < axes.Length; i++)
            if (i != skip && (best < 0 || Mathf.Abs(Vector3.Dot(axes[i], direction)) > Mathf.Abs(Vector3.Dot(axes[best], direction)))) best = i;
        return best;
    }
}
