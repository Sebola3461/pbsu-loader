using System;
using System.Linq;

namespace PBSLoaderCommonExtra.Core.Physics.Powertrain;

/// <summary>Posição do seletor do câmbio automático.</summary>
public enum GearSelector
{
    /// <summary>Estacionamento: sem torque nas rodas.</summary>
    Park,

    /// <summary>Ré.</summary>
    Reverse,

    /// <summary>Neutro.</summary>
    Neutral,

    /// <summary>Drive: todas as marchas.</summary>
    Drive,

    /// <summary>Reduzida: segura até a 2ª.</summary>
    Low,
}

/// <summary>Entrada de um passo físico.</summary>
/// <param name="DeltaSeconds">Duração do passo.</param>
/// <param name="ShaftRadPerSec">Rotação da entrada do diferencial (saída do câmbio), em rad/s; negativa andando de ré.</param>
/// <param name="SpeedKmh">Velocidade do ônibus com sinal (negativa de ré).</param>
/// <param name="Throttle">Acelerador, de 0 a 1.</param>
/// <param name="EngineRunning">Ignição do motor ligada no jogo; ao passar de desligada para ligada, o motor dá partida.</param>
/// <param name="Selector">Seletor do automático.</param>
/// <param name="ManualGear">Marcha do manual: −1 ré, 0 neutro, 1.. à frente.</param>
/// <param name="ClutchPedal">Pedal de embreagem do manual, de 0 (solto) a 1 (no fundo).</param>
/// <param name="RetarderLevel">Nível pedido do retarder (0 = desligado).</param>
/// <param name="ShaftInertiaKgm2">
/// Inércia da transmissão vista na entrada do diferencial; com valor positivo, o torque de saída é amortecido pela
/// rigidez do acoplamento (ver <see cref="PowertrainSimulation.Step"/>). Zero desliga o amortecimento.
/// </param>
public readonly record struct PowertrainInput(double DeltaSeconds, double ShaftRadPerSec, double SpeedKmh, double Throttle,
    bool EngineRunning, GearSelector Selector, int ManualGear, double ClutchPedal, int RetarderLevel, double ShaftInertiaKgm2 = 0);

/// <summary>Saída de um passo físico.</summary>
/// <param name="DriveTorqueNm">Torque na entrada do diferencial.</param>
/// <param name="EngineRpm">Rotação do motor.</param>
/// <param name="Gear">Marcha engatada: −1 ré, 0 neutro, 1.. à frente.</param>
/// <param name="EngineLoad">Carga do motor, de 0 a 1.</param>
/// <param name="ConverterLocked">Conversor travado, ou embreagem fechada no manual.</param>
/// <param name="Shifting">Trocando de marcha.</param>
/// <param name="Stalled">O motor morreu e só volta com nova partida (ignição desligada e ligada).</param>
/// <param name="EngineTorqueNm">Torque líquido do motor no volante (o que o painel mostra como torque do motor).</param>
/// <param name="MaxShaftRadPerSec">
/// Rotação máxima da entrada do diferencial que a marcha engatada permite (corte do motor); infinita em neutro. Serve
/// de teto para o eixo do VPP, que sem o motor dele fica leve e dispara quando a roda patina.
/// </param>
public readonly record struct PowertrainOutput(double DriveTorqueNm, double EngineRpm, int Gear, double EngineLoad, bool ConverterLocked,
    bool Shifting, bool Stalled, double MaxShaftRadPerSec = double.PositiveInfinity, double EngineTorqueNm = 0);

/// <summary>
/// Motor, conversor ou embreagem, câmbio e retarder do ônibus Extra. O motor é integrado em subpassos com a rotação do
/// eixo constante dentro do passo físico, o que evita a oscilação do acoplamento a 50 Hz.
/// </summary>
public sealed class PowertrainSimulation
{
    /// <summary>Subpassos por passo físico.</summary>
    public const int Substeps = 8;

    /// <summary>Tempo para a embreagem de trava do conversor chegar à capacidade total.</summary>
    public const double LockRampSeconds = 0.5;

    /// <summary>Capacidade da embreagem de trava, em múltiplos do torque máximo do motor.</summary>
    public const double LockCapacityFactor = 1.5;

    /// <summary>Deslizamento, em rad/s, abaixo do qual embreagem ou trava passam a girar junto com o eixo.</summary>
    public const double LockSlipRadPerSec = 2;

    /// <summary>Velocidade abaixo da qual o retarder perde força até zero.</summary>
    public const double RetarderFadeKmh = 8;

    /// <summary>Acima desta velocidade no sentido contrário, ré ou marcha à frente não engatam (ficam em neutro).</summary>
    public const double DirectionGuardKmh = 3;

    /// <summary>Fração da marcha lenta abaixo da qual o motor morre.</summary>
    public const double StallFraction = 0.5;

    /// <summary>Margem do teto de rotação do eixo sobre o corte do motor.</summary>
    public const double ShaftLimitMargin = 1.1;

    /// <summary>Teto da rotação do motor, em múltiplos do corte (nem o ônibus empurrando passa disso).</summary>
    public const double EngineOverspeedFactor = 2;

    readonly PhysicsManifest _physics;
    readonly EngineModel _engine;
    readonly TorqueConverterModel? _converter;
    readonly ShiftSchedule? _schedule;
    readonly double _clutchCapacity;
    readonly double _lockCapacity;

    double _engineW;
    int _autoGear = 1;
    int _pendingGear;
    double _shiftLeft;
    double _lockProgress;
    bool _locked;
    double _couplingStiffness;
    bool _stalled;
    bool _ignitionWasOn;
    GearSelector _lastSelector = GearSelector.Neutral;
    int _lastManualGear;

    /// <summary>Monta o trem de força a partir do <c>fisica.toml</c>.</summary>
    public PowertrainSimulation(PhysicsManifest physics)
    {
        _physics = physics;
        _engine = new EngineModel(physics.Engine);
        if (physics.Converter is not null) _converter = new TorqueConverterModel(physics.Converter, _engine);
        if (physics.Gearbox.Shift is not null) _schedule = new ShiftSchedule(physics.Gearbox.Shift, physics.Gearbox.Ratios.Count);
        _clutchCapacity = physics.Clutch?.MaxTorqueNm ?? 0;
        _lockCapacity = physics.Engine.Torque.Max(p => p.Nm) * LockCapacityFactor;
    }

    /// <summary>Rotação atual do motor.</summary>
    public double EngineRpm => _engineW / TorqueConverterModel.RpmToRadPerSec;

    /// <summary>
    /// Assume um motor que já está girando (ônibus carregado com o motor ligado): define a rotação e conta a ignição como
    /// ligada, sem nova partida.
    /// </summary>
    public void SetEngineRpm(double rpm)
    {
        _engineW = Math.Max(0, rpm) * TorqueConverterModel.RpmToRadPerSec;
        _ignitionWasOn = _engineW > 0;
        _stalled = false;
    }

    /// <summary>Avança um passo físico.</summary>
    public PowertrainOutput Step(in PowertrainInput rawInput)
    {
        PowertrainInput input = Sanitize(rawInput);
        if (!(input.DeltaSeconds > 0) || !double.IsFinite(input.DeltaSeconds)) return Output(input, 0, CurrentGear(input));

        UpdateIgnition(input.EngineRunning);
        int gear = _converter is not null ? StepAutomaticGear(input) : StepManualGear(input);
        double ratio = Ratio(gear);
        double turbineW = input.ShaftRadPerSec * ratio;
        double gearboxInput = _converter is not null ? StepConverter(input, gear, turbineW) : StepClutch(input, gear, turbineW);

        if (input.EngineRunning && !_stalled && EngineRpm < _engine.IdleRpm * StallFraction) _stalled = true;
        double drive = _shiftLeft > 0 ? 0 : gearboxInput * ratio * CouplingDamping(input, ratio);
        drive += RetarderTorque(input, gear);
        return Output(input, drive, gear);
    }

    // O VPP integra a transmissão de forma explícita com o torque deste passo. Como o torque do conversor e da
    // embreagem cai quando o eixo acelera (rigidez D), um eixo leve com D grande diverge a 50 Hz. Escalar o torque por
    // I / (I + dt·|D|) dá o mesmo Δω de um passo implícito (Euler semi-implícito), estável para qualquer D.
    double CouplingDamping(in PowertrainInput input, double ratio)
    {
        double inertia = input.ShaftInertiaKgm2;
        if (!(inertia > 0) || !double.IsFinite(inertia)) return 1;
        double stiffness = Math.Abs(_couplingStiffness) * ratio * ratio;
        return inertia / (inertia + input.DeltaSeconds * stiffness);
    }

    static PowertrainInput Sanitize(in PowertrainInput input) => input with
    {
        ShaftRadPerSec = Finite(input.ShaftRadPerSec),
        SpeedKmh = Finite(input.SpeedKmh),
        Throttle = Math.Clamp(Finite(input.Throttle), 0, 1),
        ClutchPedal = Math.Clamp(Finite(input.ClutchPedal), 0, 1),
    };

    static double Finite(double value) => double.IsFinite(value) ? value : 0;

    void UpdateIgnition(bool on)
    {
        if (on && !_ignitionWasOn)
        {
            _stalled = false;
            _engineW = Math.Max(_engineW, _engine.IdleRpm * TorqueConverterModel.RpmToRadPerSec);
        }

        _ignitionWasOn = on;
    }

    bool Running(in PowertrainInput input) => input.EngineRunning && !_stalled;

    PowertrainOutput Output(in PowertrainInput input, double drive, int gear)
    {
        double load = _engine.EffectiveThrottle(EngineRpm, input.Throttle, Running(input));
        double ratio = Math.Abs(Ratio(gear));
        double maxShaft = ratio > 0 ? _engine.CutoffRpm * ShaftLimitMargin * TorqueConverterModel.RpmToRadPerSec / ratio : double.PositiveInfinity;
        return new PowertrainOutput(drive, EngineRpm, gear, load, _locked, _shiftLeft > 0, _stalled, maxShaft, EngineTorqueNow(input));
    }

    int CurrentGear(in PowertrainInput input) => _converter is not null ? AutomaticGearFor(input.Selector) : input.ManualGear;

    double Ratio(int gear)
    {
        var gearbox = _physics.Gearbox;
        if (gear == 0) return 0;
        if (gear < 0) return -gearbox.ReverseRatio;
        return gearbox.Ratios[Math.Min(gear, gearbox.Ratios.Count) - 1];
    }

    static int GuardDirection(int gear, double speedKmh) =>
        (gear < 0 && speedKmh > DirectionGuardKmh) || (gear > 0 && speedKmh < -DirectionGuardKmh) ? 0 : gear;

    int AutomaticGearFor(GearSelector selector) => selector switch
    {
        GearSelector.Reverse => -1,
        GearSelector.Drive or GearSelector.Low => _autoGear,
        _ => 0,
    };

    int StepManualGear(in PowertrainInput input)
    {
        int gear = GuardDirection(input.ManualGear, input.SpeedKmh);
        if (gear != _lastManualGear) _locked = false;
        _lastManualGear = gear;
        return gear;
    }

    int StepAutomaticGear(in PowertrainInput input)
    {
        bool driving = input.Selector is GearSelector.Drive or GearSelector.Low;
        int maxGear = input.Selector == GearSelector.Low ? 2 : _schedule!.Gears;
        if (driving && _lastSelector is not (GearSelector.Drive or GearSelector.Low))
            _autoGear = _schedule!.GearForSpeed(input.SpeedKmh, maxGear);
        _lastSelector = input.Selector;

        if (!driving)
        {
            _shiftLeft = 0;
            return GuardDirection(AutomaticGearFor(input.Selector), input.SpeedKmh);
        }

        if (_shiftLeft > 0)
        {
            _shiftLeft -= input.DeltaSeconds;
            if (_shiftLeft <= 0) _autoGear = _pendingGear;
            return GuardDirection(_autoGear, input.SpeedKmh);
        }

        int target = _schedule!.Target(_autoGear, input.SpeedKmh, input.Throttle, maxGear);
        if (target != _autoGear)
        {
            _pendingGear = target;
            _shiftLeft = _schedule.ShiftSeconds;
            if (_shiftLeft <= 0) _autoGear = target;
        }

        return GuardDirection(_autoGear, input.SpeedKmh);
    }

    double StepConverter(in PowertrainInput input, int gear, double turbineW)
    {
        if (gear == 0) turbineW = _engineW;
        bool lockWanted = gear != 0 && LockWanted(gear, turbineW, input.Throttle);
        _lockProgress = lockWanted ? Math.Min(1, _lockProgress + input.DeltaSeconds / LockRampSeconds) : 0;
        double lockCapacity = _lockProgress * _lockCapacity;

        _couplingStiffness = 0;
        if (_locked && lockWanted && StaysCoupled(input, turbineW, lockCapacity)) return Coupled(input, turbineW);
        _locked = false;

        double h = input.DeltaSeconds / Substeps;
        double outputSum = 0;
        for (int i = 0; i < Substeps; i++)
        {
            double net = EngineTorqueNow(input);
            double pump = Math.Max(_converter!.PumpTorque(_engineW, turbineW), -_lockCapacity);
            double turbine = ClampedTurbineTorque(turbineW);
            double lockTorque = ClutchTorque(_engineW - turbineW, lockCapacity, h);
            _engineW = LimitEngine(_engineW + (net - pump - lockTorque) / _engine.InertiaKgm2 * h);
            outputSum += turbine + lockTorque;
        }

        // Derivada numérica do torque da turbina (inclui a queda da multiplicação e zera quando o freio satura), mais a
        // trava enquanto ela não satura.
        double eps = Math.Max(0.5, 0.01 * Math.Abs(turbineW));
        double slope = (ClampedTurbineTorque(turbineW + eps) - ClampedTurbineTorque(turbineW - eps)) / (2 * eps);
        _couplingStiffness = gear == 0 ? 0 : Math.Max(0, -slope) + ClutchStiffness(_engineW - turbineW, lockCapacity, h);
        TryCouple(turbineW, lockCapacity, EngineTorqueNow(input));
        return gear == 0 ? 0 : outputSum / Substeps;
    }

    // Com a turbina mais rápida que a bomba o conversor freia, mas satura: limitado à capacidade da trava.
    double ClampedTurbineTorque(double turbineW) => Math.Max(_converter!.TurbineTorque(_engineW, turbineW), -_lockCapacity);

    double ClutchStiffness(double slipW, double capacity, double h)
    {
        double slope = _engine.InertiaKgm2 / (2 * h);
        return capacity > 0 && Math.Abs(slipW * slope) < capacity ? slope : 0;
    }

    bool LockWanted(int gear, double turbineW, double throttle) =>
        gear >= _converter!.LockFromGear && _shiftLeft <= 0 && throttle < ShiftSchedule.KickdownThrottle
        && turbineW / TorqueConverterModel.RpmToRadPerSec > _engine.IdleRpm + 150;

    double StepClutch(in PowertrainInput input, int gear, double shaftEngineSideW)
    {
        double capacity = gear == 0 ? 0 : _clutchCapacity * (1 - input.ClutchPedal);
        _couplingStiffness = 0;
        if (_locked && StaysCoupled(input, shaftEngineSideW, capacity)) return Coupled(input, shaftEngineSideW);
        _locked = false;

        double h = input.DeltaSeconds / Substeps;
        double clutchSum = 0;
        for (int i = 0; i < Substeps; i++)
        {
            double clutch = ClutchTorque(_engineW - shaftEngineSideW, capacity, h);
            _engineW = LimitEngine(_engineW + (EngineTorqueNow(input) - clutch) / _engine.InertiaKgm2 * h);
            clutchSum += clutch;
        }

        _couplingStiffness = ClutchStiffness(_engineW - shaftEngineSideW, capacity, h);
        TryCouple(shaftEngineSideW, capacity, EngineTorqueNow(input));
        return clutchSum / Substeps;
    }

    // Para seguir o eixo, a embreagem passa o torque do motor menos o que acelera a inércia dele; acima da capacidade
    // ela patina. O motor não gira ao contrário, então eixo negativo também solta.
    bool StaysCoupled(in PowertrainInput input, double shaftW, double capacity)
    {
        if (shaftW < 0 || capacity <= 0) return false;
        double required = EngineTorqueNow(input) - _engine.InertiaKgm2 * (shaftW - _engineW) / input.DeltaSeconds;
        return Math.Abs(required) <= capacity;
    }

    double LimitEngine(double engineW) =>
        Math.Clamp(engineW, 0, _engine.CutoffRpm * EngineOverspeedFactor * TorqueConverterModel.RpmToRadPerSec);

    double Coupled(in PowertrainInput input, double shaftW)
    {
        _engineW = LimitEngine(shaftW);
        return EngineTorqueNow(input);
    }

    void TryCouple(double shaftW, double capacity, double engineTorque)
    {
        if (shaftW >= 0 && capacity > 0 && Math.Abs(_engineW - shaftW) < LockSlipRadPerSec && Math.Abs(engineTorque) <= capacity)
            _locked = true;
    }

    // Embreagem que puxa o deslizamento para zero em um subpasso, limitada à capacidade; a forma de sinal seco
    // (capacidade × sinal do deslizamento) trepida quando o deslizamento passa perto de zero.
    double ClutchTorque(double slipW, double capacity, double h) =>
        Math.Clamp(slipW * _engine.InertiaKgm2 / (2 * h), -capacity, capacity);

    double EngineTorqueNow(in PowertrainInput input) =>
        _engine.NetTorque(EngineRpm, _engine.EffectiveThrottle(EngineRpm, input.Throttle, Running(input)));

    double RetarderTorque(in PowertrainInput input, int gear)
    {
        RetarderSection? retarder = _physics.Retarder;
        if (retarder is null || gear == 0 || input.RetarderLevel <= 0) return 0;
        double level = Math.Min(input.RetarderLevel, retarder.Levels) / (double)retarder.Levels;
        double fade = Math.Clamp(Math.Abs(input.SpeedKmh) / RetarderFadeKmh, 0, 1);
        return -Math.Sign(input.ShaftRadPerSec) * retarder.MaxTorqueNm * level * fade;
    }
}
