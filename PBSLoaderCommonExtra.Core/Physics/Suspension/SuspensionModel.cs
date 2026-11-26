using System;
using System.Collections.Generic;

namespace PBSLoaderCommonExtra.Core.Physics.Suspension;

/// <summary>Uma roda vista pelo modelo de suspensão.</summary>
/// <param name="Compression">Compressão atual, de 0 (estendida) a 1 (no batente).</param>
/// <param name="LoadN">Carga vertical na roda, em N.</param>
/// <param name="TravelM">Curso da suspensão, em m.</param>
/// <param name="Anchor">Posição de fixação atual no curso (o <c>suspensionAnchor</c> do VPP), de 0 a 1.</param>
/// <param name="Grounded">A roda toca o chão.</param>
public readonly record struct WheelInput(double Compression, double LoadN, double TravelM, double Anchor, bool Grounded);

/// <summary>O que aplicar na roda.</summary>
/// <param name="SpringNPerM">Rigidez, ou null para manter a do jogo.</param>
/// <param name="DamperNsPerM">Amortecimento, ou null para manter o do jogo.</param>
/// <param name="Anchor">Nova posição de fixação.</param>
/// <param name="AirLiters">Ar livre gasto neste passo, em litros.</param>
public readonly record struct WheelOutput(double? SpringNPerM, double? DamperNsPerM, double Anchor, double AirLiters);

/// <summary>Uma roda depois da fase de preparo: rigidez e quanto falta para a altura de referência.</summary>
/// <param name="Active">A roda está no chão, assentada e com suspensão a ar (só então a válvula age).</param>
/// <param name="SpringNPerM">Rigidez a aplicar, ou null para manter a do jogo.</param>
/// <param name="DamperNsPerM">Amortecimento a aplicar, ou null para manter o do jogo.</param>
/// <param name="DeficitM">Referência menos altura atual (positivo = baixa demais).</param>
/// <param name="Transitioning">Ajoelhando, elevando ou voltando: a válvula age sozinha e mais rápido.</param>
public readonly record struct WheelPrepared(bool Active, double? SpringNPerM, double? DamperNsPerM, double DeficitM, bool Transitioning);

/// <summary>
/// Suspensão de uma roda. Na de ar, a rigidez acompanha a carga (frequência própria constante) e a altura no ponto da
/// roda, <c>curso × (anchor − compressão)</c>, volta devagar ao valor de referência pela válvula niveladora; ajoelhar e
/// elevar mudam o alvo dessa altura. O passo tem duas fases (<see cref="Prepare"/> e <see cref="Apply"/>) para que a
/// válvula compartilhada do eixo dianteiro decida o erro entre as rodas (<see cref="SuspensionValves"/>).
/// </summary>
public sealed class WheelSuspension
{
    /// <summary>Gravidade, em m/s².</summary>
    public const double Gravity = 9.81;

    /// <summary>Constante de tempo do filtro da altura (a válvula não reage a solavanco).</summary>
    public const double FilterSeconds = 1.5;

    /// <summary>
    /// Constante de tempo do filtro da carga depois de assentar: a pressão da bolsa acompanha os passageiros, não o
    /// balanço.
    /// </summary>
    public const double LoadFilterSeconds = 10;

    /// <summary>Tempo contínuo no chão antes de medir a altura de referência (o ônibus assenta ao aparecer).</summary>
    public const double SettleSeconds = 2;

    /// <summary>Zona morta da válvula niveladora, em m.</summary>
    public const double DeadbandM = 0.004;

    /// <summary>Pressão atmosférica, em Pa (converte volume da bolsa em litros de ar livre).</summary>
    public const double AtmospherePa = 101325;

    /// <summary>
    /// Razão entre pressão absoluta e manométrica numa bolsa de ônibus (~6 bar manométricos): o ar livre gasto é
    /// carga × Δh ÷ P_atm vezes essa razão.
    /// </summary>
    public const double AbsoluteToGaugeRatio = 1.2;

    /// <summary>Último trecho do assentamento usado para medir a referência (antes dele, o ônibus ainda quica).</summary>
    public const double ReferenceWindowSeconds = 0.5;

    readonly SuspensionSection _section;
    double _groundedSeconds;
    bool _filtering;
    bool _captured;
    double _load;
    double _height;
    double _rawHeight;
    double _reference;
    bool _transition;

    /// <summary>Cria o modelo de uma roda; <paramref name="kneelWheel"/> diz se ela desce ao ajoelhar.</summary>
    public WheelSuspension(SuspensionSection section, bool kneelWheel)
    {
        _section = section;
        KneelWheel = kneelWheel;
    }

    /// <summary>Esta roda desce ao ajoelhar.</summary>
    public bool KneelWheel { get; }

    /// <summary>Altura de referência no ponto da roda, medida depois de o ônibus assentar.</summary>
    public double ReferenceHeightM => _reference;

    /// <summary>A altura de referência já foi medida.</summary>
    public bool Settled => _captured;

    /// <summary>Marca uma troca de alvo (ajoelhar, elevar, voltar): a altura muda na velocidade de ajoelhar.</summary>
    public void BeginTransition() => _transition = true;

    /// <summary>
    /// Fase 1: atualiza filtros e assentamento e calcula rigidez e déficit de altura. A carga da entrada deve ser a média
    /// do eixo, para as duas rodas terem a mesma rigidez.
    /// </summary>
    public WheelPrepared Prepare(double deltaSeconds, in WheelInput wheel)
    {
        if (_section.Type == SuspensionType.Spring)
            return new WheelPrepared(false, _section.Spring!.SpringNPerM, _section.Spring.DamperNsPerM, 0, false);
        if (!wheel.Grounded || !(wheel.TravelM > 0) || !(deltaSeconds > 0))
        {
            if (!_captured) _groundedSeconds = 0;
            return new WheelPrepared(false, null, null, 0, false);
        }

        _rawHeight = wheel.TravelM * (wheel.Anchor - wheel.Compression);
        Filter(deltaSeconds, wheel.LoadN, _rawHeight);
        if (!_captured)
        {
            double before = _groundedSeconds;
            _groundedSeconds += deltaSeconds;
            // Recomeça os filtros no último trecho do assentamento, longe da queda ao aparecer.
            if (before < SettleSeconds - ReferenceWindowSeconds && _groundedSeconds >= SettleSeconds - ReferenceWindowSeconds)
            {
                _height = _rawHeight;
                _load = wheel.LoadN;
            }

            if (_groundedSeconds < SettleSeconds) return new WheelPrepared(false, null, null, 0, false);
            _captured = true;
            _reference = _height;
            _transition = true;
        }

        AirSuspension air = _section.Air!;
        double mass = Math.Max(_load, 0) / Gravity;
        double omega = 2 * Math.PI * air.FrequencyHz;
        double spring = mass * omega * omega;
        double damper = 2 * air.DampingRatio * Math.Sqrt(spring * mass);
        // Na transição a válvula segue a altura medida; nivelando, a filtrada, para não reagir a solavanco.
        double deficit = _reference - (_transition ? _rawHeight : _height);
        return new WheelPrepared(true, spring, damper, deficit, _transition);
    }

    /// <summary>Fase 2: move a fixação pelo erro que a válvula decidiu (déficit mais o deslocamento pedido).</summary>
    public WheelOutput Apply(double deltaSeconds, in WheelInput wheel, in WheelPrepared prepared, double errorM, bool airAvailable)
    {
        if (!prepared.Active) return new WheelOutput(prepared.SpringNPerM, prepared.DamperNsPerM, wheel.Anchor, 0);
        if (Math.Abs(errorM) < DeadbandM)
        {
            // O filtro ficou para trás durante a transição; sem isso o nivelamento continuaria descendo (ou subindo).
            if (_transition) _height = _rawHeight;
            _transition = false;
            return new WheelOutput(prepared.SpringNPerM, prepared.DamperNsPerM, wheel.Anchor, 0);
        }

        AirSuspension air = _section.Air!;
        double rate = (_transition ? Math.Max(air.KneelMmPerS, air.LevelingMmPerS) : air.LevelingMmPerS) / 1000;
        double move = Math.Clamp(errorM, -rate * deltaSeconds, rate * deltaSeconds);
        if (move > 0 && !airAvailable) move = 0;

        double target = wheel.Anchor + move / wheel.TravelM;
        double anchor = Math.Clamp(target, 0, 1);
        // No batente a altura pedida não é alcançável: a transição termina para a roda voltar a nivelar.
        if (_transition && anchor != target)
        {
            _transition = false;
            _height = _rawHeight;
        }

        double raised = (anchor - wheel.Anchor) * wheel.TravelM;
        double liters = raised > 0 ? raised * Math.Max(_load, 0) / AtmospherePa * AbsoluteToGaugeRatio * 1000 : 0;
        return new WheelOutput(prepared.SpringNPerM, prepared.DamperNsPerM, anchor, liters);
    }

    /// <summary>As duas fases com válvula própria (erro = déficit da roda mais <paramref name="offsetM"/>).</summary>
    public WheelOutput Step(double deltaSeconds, in WheelInput wheel, double offsetM, bool airAvailable)
    {
        WheelPrepared prepared = Prepare(deltaSeconds, wheel);
        return Apply(deltaSeconds, wheel, prepared, prepared.DeficitM + offsetM, airAvailable);
    }

    void Filter(double deltaSeconds, double load, double height)
    {
        if (!_filtering)
        {
            _filtering = true;
            _load = load;
            _height = height;
            return;
        }

        _height += (height - _height) * (1 - Math.Exp(-deltaSeconds / FilterSeconds));
        double loadSeconds = _captured ? LoadFilterSeconds : FilterSeconds;
        _load += (load - _load) * (1 - Math.Exp(-deltaSeconds / loadSeconds));
    }
}

/// <summary>
/// Válvulas de nivelamento em três pontos, como nos ônibus a ar: uma no centro do eixo dianteiro e uma por roda nos
/// outros eixos. Com uma válvula por roda nos quatro cantos, as válvulas brigam em diagonal (o ônibus torce e gasta ar
/// sem parar). As bolsas da válvula compartilhada ficam com a mesma pressão: além do déficit médio, as rodas do grupo
/// convergem para a mesma fixação e a carga entre elas se divide sozinha. A roda que ajoelha, eleva ou volta age só.
/// </summary>
public static class SuspensionValves
{
    /// <summary>Grupo das rodas que têm válvula própria.</summary>
    public const int OwnValve = -1;

    /// <summary>Erro de cada roda, na ordem da entrada.</summary>
    /// <param name="wheels">
    /// Preparo, deslocamento pedido, grupo da válvula (<see cref="OwnValve"/> para válvula própria; rodas com o mesmo
    /// grupo dividem uma válvula), fixação atual e curso.
    /// </param>
    public static double[] Errors(IReadOnlyList<(WheelPrepared Prepared, double OffsetM, int ValveGroup, double Anchor, double TravelM)> wheels)
    {
        var groups = new Dictionary<int, (double Deficit, double Anchor, int Count)>();
        foreach (var wheel in wheels)
        {
            if (!InShared(wheel.Prepared, wheel.OffsetM, wheel.ValveGroup)) continue;
            groups.TryGetValue(wheel.ValveGroup, out var sum);
            groups[wheel.ValveGroup] = (sum.Deficit + wheel.Prepared.DeficitM, sum.Anchor + wheel.Anchor, sum.Count + 1);
        }

        var errors = new double[wheels.Count];
        for (int i = 0; i < wheels.Count; i++)
        {
            var wheel = wheels[i];
            if (!InShared(wheel.Prepared, wheel.OffsetM, wheel.ValveGroup))
            {
                errors[i] = wheel.Prepared.DeficitM + wheel.OffsetM;
                continue;
            }

            var (deficit, anchor, count) = groups[wheel.ValveGroup];
            errors[i] = deficit / count + (anchor / count - wheel.Anchor) * wheel.TravelM;
        }

        return errors;
    }

    static bool InShared(in WheelPrepared prepared, double offset, int group) =>
        group != OwnValve && prepared.Active && offset == 0 && !prepared.Transitioning;
}

/// <summary>Pedidos do motorista para a suspensão a ar, com as travas por velocidade.</summary>
public sealed class SuspensionControl
{
    /// <summary>Acima desta velocidade o ajoelhamento não é aceito e, se estiver ativo, desfaz.</summary>
    public const double KneelMaxKmh = 5;

    /// <summary>Acima desta velocidade a elevação não é aceita e, se estiver ativa, desfaz.</summary>
    public const double LiftMaxKmh = 30;

    readonly AirSuspension? _air;

    /// <summary>Cria o controle; sem suspensão a ar, os pedidos não fazem nada.</summary>
    public SuspensionControl(SuspensionSection? section) => _air = section?.Type == SuspensionType.Air ? section.Air : null;

    /// <summary>Ajoelhado.</summary>
    public bool Kneeling { get; private set; }

    /// <summary>Elevado.</summary>
    public bool Lifted { get; private set; }

    /// <summary>O ônibus tem ajoelhamento configurado.</summary>
    public bool HasKneel => _air is { KneelMm: > 0 };

    /// <summary>Alterna o ajoelhamento; devolve falso quando não é aceito (sem ar, sem ajoelhamento ou rápido demais).</summary>
    public bool ToggleKneel(double speedKmh)
    {
        if (_air is null || _air.KneelMm <= 0) return false;
        if (!Kneeling && Math.Abs(speedKmh) > KneelMaxKmh) return false;
        Kneeling = !Kneeling;
        if (Kneeling) Lifted = false;
        return true;
    }

    /// <summary>Alterna a elevação; devolve falso quando não é aceita.</summary>
    public bool ToggleLift(double speedKmh)
    {
        if (_air is null || _air.LiftMm <= 0) return false;
        if (!Lifted && Math.Abs(speedKmh) > LiftMaxKmh) return false;
        Lifted = !Lifted;
        if (Lifted) Kneeling = false;
        return true;
    }

    /// <summary>Desfaz o que a velocidade não permite. Devolve verdadeiro se mudou algo.</summary>
    public bool ApplySpeedLimits(double speedKmh)
    {
        bool changed = false;
        if (Kneeling && Math.Abs(speedKmh) > KneelMaxKmh) { Kneeling = false; changed = true; }
        if (Lifted && Math.Abs(speedKmh) > LiftMaxKmh) { Lifted = false; changed = true; }
        return changed;
    }

    /// <summary>Deslocamento de altura pedido para uma roda, em m.</summary>
    public double OffsetFor(WheelSuspension wheel)
    {
        if (_air is null) return 0;
        if (Lifted) return _air.LiftMm / 1000;
        return Kneeling && wheel.KneelWheel ? -_air.KneelMm / 1000 : 0;
    }

    /// <summary>
    /// Diz se a roda <paramref name="axleIndex"/> (0 = dianteiro) do lado <paramref name="right"/> desce ao ajoelhar.
    /// </summary>
    public bool IsKneelWheel(int axleIndex, bool right) =>
        _air is not null && _air.KneelMm > 0 && right == _air.KneelRight && (_air.KneelAxles == KneelAxles.All || axleIndex == 0);
}
