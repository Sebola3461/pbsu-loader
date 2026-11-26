using System;
using System.Numerics;
using PBSLoaderCommonExtra.Core.State;
using PBSLoaderCommonExtra.Core.State.Expressions;

namespace PBSLoaderCommonExtra.Core.Interaction;

/// <summary>Resultado da trava de um botão.</summary>
/// <param name="Allowed">O botão pode ser usado agora.</param>
/// <param name="Reason">Por que não pode (texto do pacote ou a expressão), ou null.</param>
public readonly record struct ButtonCheck(bool Allowed, string? Reason);

/// <summary>Comando do jogo que um clique produziu.</summary>
/// <param name="Action">Qual comando.</param>
/// <param name="Active">Apertou (true) ou soltou (false); no tipo alternar vem sempre true.</param>
public readonly record struct ButtonEffect(GameAction Action, bool Active);

/// <summary>
/// Um botão do painel: trava, mudança do estado do pacote, comando do jogo e quanto ele está afundado. O mod chama
/// <see cref="Press"/> e <see cref="Release"/> com o mouse e aplica o comando devolvido.
/// </summary>
public sealed class ButtonLogic
{
    /// <summary>Tempo para afundar ou voltar por completo, em segundos.</summary>
    public const double TravelSeconds = 0.06;

    /// <summary>Quanto tempo o botão de alternar fica afundado depois do clique.</summary>
    public const double ToggleFlashSeconds = 0.15;

    readonly StateRegistry _registry;
    readonly Expression? _requires;
    readonly int _state;
    double _flash;

    /// <summary>Liga o botão ao estado do ônibus.</summary>
    /// <exception cref="ArgumentException">Estado ou expressão que não existem no registro (o leitor já recusa).</exception>
    public ButtonLogic(ButtonSection section, StateRegistry registry)
    {
        Section = section;
        _registry = registry;
        _state = section.State is null ? -1 : registry.IndexOf(section.State);
        if (section.State is not null && _state < 0) throw new ArgumentException($"Unknown state \"{section.State}\".", nameof(section));
        if (section.Requires is not null)
            _requires = Expression.Compile(section.Requires, registry, out _) ?? throw new ArgumentException("Invalid expression.", nameof(section));
    }

    /// <summary>A seção do <c>pacote.toml</c>.</summary>
    public ButtonSection Section { get; }

    /// <summary>Apertado agora (tipo pressionar).</summary>
    public bool Held { get; private set; }

    /// <summary>Quanto está afundado, de 0 a 1.</summary>
    public double Depth { get; private set; }

    /// <summary>Estado do pacote ligado ao botão (false sem estado).</summary>
    public bool On => _state >= 0 && _registry.GetFlag(_state);

    /// <summary>Confere a trava.</summary>
    public ButtonCheck Check() =>
        _requires is null || _requires.IsTrue(_registry.Values)
            ? new ButtonCheck(true, null)
            : new ButtonCheck(false, Section.BlockedText ?? "Requer: " + Section.Requires);

    /// <summary>Clique: devolve o comando do jogo, ou null se a trava não deixa ou o botão não tem comando.</summary>
    public ButtonEffect? Press()
    {
        if (!Check().Allowed) return null;
        if (Section.Kind == ButtonKind.Hold)
        {
            Held = true;
            if (_state >= 0) _registry.SetFlag(_state, true);
        }
        else
        {
            _flash = ToggleFlashSeconds;
            if (_state >= 0) _registry.SetFlag(_state, !_registry.GetFlag(_state));
        }

        return Section.Action == GameAction.None ? null : new ButtonEffect(Section.Action, true);
    }

    /// <summary>Soltou o mouse: no tipo pressionar desfaz o estado e devolve o fim do comando.</summary>
    public ButtonEffect? Release()
    {
        if (!Held) return null;
        Held = false;
        if (_state >= 0) _registry.SetFlag(_state, false);
        return Section.Action == GameAction.None ? null : new ButtonEffect(Section.Action, false);
    }

    /// <summary>Avança a animação de afundar.</summary>
    public double Step(double deltaSeconds)
    {
        if (!(deltaSeconds > 0) || !double.IsFinite(deltaSeconds)) return Depth;
        _flash = Math.Max(0, _flash - deltaSeconds);
        double target = Held || _flash > 0 ? 1 : 0;
        double move = deltaSeconds / TravelSeconds;
        Depth = target > Depth ? Math.Min(target, Depth + move) : Math.Max(target, Depth - move);
        return Depth;
    }
}

/// <summary>Uma animação ligada a uma expressão: ponteiro, alavanca, luz que acende.</summary>
public sealed class AnimationLogic
{
    readonly StateRegistry _registry;
    readonly Expression _value;
    bool _started;

    /// <summary>Liga a animação ao estado do ônibus.</summary>
    /// <exception cref="ArgumentException">Expressão inválida (o leitor já recusa).</exception>
    public AnimationLogic(AnimationSection section, StateRegistry registry)
    {
        Section = section;
        _registry = registry;
        _value = Expression.Compile(section.Value, registry, out _) ?? throw new ArgumentException("Invalid expression.", nameof(section));
    }

    /// <summary>A seção do <c>pacote.toml</c>.</summary>
    public AnimationSection Section { get; }

    /// <summary>Saída atual: graus, mm, ou 1/0 (mostrar).</summary>
    public double Output { get; private set; }

    /// <summary>Avança: calcula a saída pela faixa (limitada às pontas) e suaviza.</summary>
    public double Step(double deltaSeconds)
    {
        double input = _value.Evaluate(_registry.Values);
        if (!double.IsFinite(input)) return Output;
        AnimationSection s = Section;
        double target = s.Kind == AnimationKind.Show
            ? (input != 0 ? 1 : 0)
            : s.OutFrom + (s.OutTo - s.OutFrom) * Math.Clamp((input - s.InFrom) / (s.InTo - s.InFrom), 0, 1);

        if (!_started || s.SmoothingSeconds <= 0 || s.Kind == AnimationKind.Show)
        {
            _started = true;
            Output = target;
        }
        else if (deltaSeconds > 0 && double.IsFinite(deltaSeconds))
            Output += (target - Output) * (1 - Math.Exp(-deltaSeconds / s.SmoothingSeconds));

        return Output;
    }
}

/// <summary>Um clipe do Blender ligado a uma expressão: diz para que lado tocar quando ela muda.</summary>
public sealed class ClipLogic
{
    readonly StateRegistry _registry;
    readonly Expression _when;
    bool? _last;

    /// <summary>Liga o clipe ao estado do ônibus.</summary>
    /// <exception cref="ArgumentException">Expressão inválida (o leitor já recusa).</exception>
    public ClipLogic(ClipSection section, StateRegistry registry)
    {
        Section = section;
        _registry = registry;
        _when = Expression.Compile(section.When, registry, out _) ?? throw new ArgumentException("Invalid expression.", nameof(section));
    }

    /// <summary>A seção do <c>pacote.toml</c>.</summary>
    public ClipSection Section { get; }

    /// <summary>
    /// Velocidade com sinal quando a expressão mudou (para a frente ao ficar verdadeira, de volta ao ficar falsa), ou
    /// null se nada mudou. Na primeira chamada devolve o lado atual com <paramref name="snap"/> = true: o mod põe o
    /// clipe direto na ponta, sem tocar.
    /// </summary>
    public double? Update(out bool snap)
    {
        bool now = _when.IsTrue(_registry.Values);
        snap = _last is null;
        if (_last == now) return null;
        _last = now;
        return now ? Section.Speed : -Section.Speed;
    }
}

/// <summary>Eixos locais do Blender no Unity, depois da conversão (glTF Y para cima e o espelho em Z do Piglet).</summary>
public static class BlenderAxes
{
    /// <summary>
    /// Eixo local do Unity para <paramref name="axis"/> do Blender: X fica X, Y vira Z e Z vira Y, mantendo o sentido.
    /// Serve para deslocamento; para rotação use <see cref="RotationSign"/>.
    /// </summary>
    public static Vector3 ToUnity(BlenderAxis axis)
    {
        Vector3 unit = axis.Index switch { 0 => Vector3.UnitX, 1 => Vector3.UnitZ, _ => Vector3.UnitY };
        return unit * axis.Sign;
    }

    /// <summary>
    /// O espelho em Z inverte o sentido de giro: um ângulo positivo em torno de um eixo no Blender é negativo em torno
    /// do eixo correspondente no Unity.
    /// </summary>
    public const int RotationSign = -1;
}
