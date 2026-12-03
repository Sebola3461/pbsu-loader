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
/// <param name="Active">Apertou (true) ou soltou (false); no tipo alternar/giratório vem sempre true.</param>
/// <param name="Position">Posição segmentada alvo (0..N-1) no tipo <see cref="ButtonKind.Rotary"/>.</param>
public readonly record struct ButtonEffect(GameAction Action, bool Active, int Position = 0);

/// <summary>
/// Um botão do painel: trava, mudança do estado do pacote, comando do jogo e quanto ele está afundado ou girado.
/// O mod chama <see cref="Press"/> e <see cref="Release"/> com o mouse e aplica o comando devolvido.
/// </summary>
public sealed class ButtonLogic
{
    /// <summary>Tempo para afundar ou voltar por completo (ou avançar 1 estágio giratório), em segundos.</summary>
    public const double TravelSeconds = 0.06;

    /// <summary>Quanto tempo o botão de alternar/pulso fica afundado depois do clique.</summary>
    public const double ToggleFlashSeconds = 0.15;

    readonly StateRegistry _registry;
    readonly Expression? _requires;
    readonly int _state;
    bool _latched;
    int _position;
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
        if (section.Kind == ButtonKind.Rotary && _state >= 0)
            _position = ClampPosition((int)Math.Round(_registry.Values[_state]));
    }

    /// <summary>A seção do <c>pacote.toml</c>.</summary>
    public ButtonSection Section { get; }

    /// <summary>Apertado agora (tipo pressionar).</summary>
    public bool Held { get; private set; }

    /// <summary>Quanto está afundado (0..1) ou posição contínua no tipo giratório (0..Positions-1).</summary>
    public double Depth { get; private set; }

    /// <summary>Estado ligado do botão (do pacote quando há <c>estado</c>, ou trava interna no tipo alternar).</summary>
    public bool On => Section.Kind == ButtonKind.Rotary
        ? Position > 0
        : (_state >= 0 ? _registry.GetFlag(_state) : _latched);

    /// <summary>Posição segmentada atual (0..Positions-1) para botões giratórios.</summary>
    public int Position => _state >= 0 && Section.Kind == ButtonKind.Rotary
        ? ClampPosition((int)Math.Round(_registry.Values[_state]))
        : _position;

    /// <summary>Confere a trava.</summary>
    public ButtonCheck Check() =>
        _requires is null || _requires.IsTrue(_registry.Values)
            ? new ButtonCheck(true, null)
            : new ButtonCheck(false, Section.BlockedText ?? "Requer: " + Section.Requires);

    /// <summary>Clique: devolve o comando do jogo, ou null se a trava não deixa ou o botão não tem comando.</summary>
    /// <param name="delta">Sentido do passo em botões giratórios (+1 clique esquerdo, -1 clique direito).</param>
    /// <param name="externalPosition">Posição atual vinda do jogo (quando o seletor controla uma ação do jogo).</param>
    /// <param name="externalOn">Estado ligado atual vindo do jogo (quando um botão alternar acompanha uma ação do jogo).</param>
    public ButtonEffect? Press(int delta = 1, int? externalPosition = null, bool? externalOn = null)
    {
        if (!Check().Allowed) return null;
        if (Section.Kind == ButtonKind.Rotary)
        {
            int count = Math.Max(2, Section.Positions);
            int current = externalPosition is { } ext ? ClampPosition(ext) : Position;
            int step = delta < 0 ? -1 : 1;
            int next = ((current + step) % count + count) % count;
            _position = next;
            if (_state >= 0) _registry.Set(_state, next);
            return Section.Action == GameAction.None ? null : new ButtonEffect(Section.Action, true, next);
        }

        if (Section.Kind == ButtonKind.Hold)
        {
            Held = true;
            if (_state >= 0) _registry.SetFlag(_state, true);
        }
        else if (Section.Kind == ButtonKind.Pulse)
        {
            _flash = ToggleFlashSeconds;
            if (_state >= 0) _registry.SetFlag(_state, !_registry.GetFlag(_state));
        }
        else
        {
            bool next = !(externalOn ?? On);
            if (_state >= 0) _registry.SetFlag(_state, next);
            else _latched = next;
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

    /// <summary>Avança a animação de afundar/girar. Em <c>alternar</c>/<c>giratorio</c>, o valor externo sincroniza com o jogo.</summary>
    public double Step(double deltaSeconds, bool? externalOn = null, int? externalPosition = null)
    {
        if (!(deltaSeconds > 0) || !double.IsFinite(deltaSeconds)) return Depth;
        _flash = Math.Max(0, _flash - deltaSeconds);
        double target;
        if (Section.Kind == ButtonKind.Rotary)
        {
            int pos = externalPosition is { } ext ? ClampPosition(ext) : Position;
            _position = pos;
            if (_state >= 0 && externalPosition is not null) _registry.Set(_state, pos);
            target = pos;
        }
        else
        {
            if (Section.Kind == ButtonKind.Toggle && externalOn is { } extOn)
            {
                _latched = extOn;
                if (_state >= 0) _registry.SetFlag(_state, extOn);
            }

            target = Section.Kind switch
            {
                ButtonKind.Hold => Held ? 1 : 0,
                ButtonKind.Pulse => _flash > 0 ? 1 : 0,
                _ => On ? 1 : 0,
            };
        }

        double move = deltaSeconds / TravelSeconds;
        Depth = target > Depth ? Math.Min(target, Depth + move) : Math.Max(target, Depth - move);
        return Depth;
    }

    int ClampPosition(int value) => Math.Clamp(value, 0, Math.Max(2, Section.Positions) - 1);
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
