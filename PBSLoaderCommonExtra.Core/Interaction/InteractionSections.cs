namespace PBSLoaderCommonExtra.Core.Interaction;

/// <summary>Como o botão responde ao clique.</summary>
public enum ButtonKind
{
    /// <summary>Cada clique inverte o estado.</summary>
    Toggle,

    /// <summary>Ativo enquanto o botão do mouse fica apertado.</summary>
    Hold,
}

/// <summary>Comando do jogo que um botão dispara.</summary>
public enum GameAction
{
    /// <summary>Nenhum; o botão só muda o estado do pacote.</summary>
    None,

    /// <summary>Motor de partida (enquanto apertado).</summary>
    Start,

    /// <summary>Liga ou desliga a elétrica.</summary>
    Electrics,

    /// <summary>Puxa ou solta o freio de estacionamento.</summary>
    ParkingBrake,
}

/// <summary>O que uma animação faz com o nó.</summary>
public enum AnimationKind
{
    /// <summary>Gira em torno de um eixo local, em graus.</summary>
    Rotate,

    /// <summary>Desloca ao longo de um eixo local, em mm.</summary>
    Move,

    /// <summary>Mostra o nó quando o valor é diferente de zero.</summary>
    Show,
}

/// <summary>Eixo local do Blender com sentido: <paramref name="Index"/> 0 = X, 1 = Y, 2 = Z.</summary>
public readonly record struct BlenderAxis(int Index, int Sign);

/// <summary>Um item de <c>[[botao]]</c>.</summary>
/// <param name="Node">Nó do GLB que vira botão.</param>
/// <param name="Title">Título da dica.</param>
/// <param name="Kind">Como responde ao clique.</param>
/// <param name="State">Estado sim/não do pacote que o botão muda, ou null.</param>
/// <param name="Action">Comando do jogo.</param>
/// <param name="Requires">Expressão da trava, ou null.</param>
/// <param name="BlockedText">Texto da dica quando a trava não deixa, ou null para mostrar a expressão.</param>
/// <param name="TravelMm">Quanto o botão afunda, em mm.</param>
/// <param name="TravelAxis">Eixo local do Blender em que afunda.</param>
/// <param name="Event">Evento entregue a <c>ao_evento</c> dos scripts das telas, ou null.</param>
public sealed record ButtonSection(string Node, string Title, ButtonKind Kind, string? State, GameAction Action, string? Requires,
    string? BlockedText, double TravelMm, BlenderAxis TravelAxis, string? Event = null);

/// <summary>Um item de <c>[[clipe]]</c>: um clipe do Blender que toca para a frente quando a expressão fica verdadeira e
/// volta quando fica falsa.</summary>
/// <param name="Name">Nome do clipe (a ação do Blender).</param>
/// <param name="When">Expressão do estado.</param>
/// <param name="Speed">Velocidade (1 = a duração do Blender).</param>
public sealed record ClipSection(string Name, string When, double Speed);

/// <summary>Um item de <c>[[animar]]</c>: liga um nó a uma expressão do estado.</summary>
/// <param name="Node">Nó do GLB.</param>
/// <param name="Kind">Girar, mover ou mostrar.</param>
/// <param name="Axis">Eixo local do Blender (girar e mover).</param>
/// <param name="Value">Expressão de entrada.</param>
/// <param name="InFrom">Início da faixa da entrada.</param>
/// <param name="InTo">Fim da faixa da entrada.</param>
/// <param name="OutFrom">Saída no início da faixa (graus ou mm).</param>
/// <param name="OutTo">Saída no fim da faixa.</param>
/// <param name="SmoothingSeconds">Constante de tempo do movimento (0 = imediato).</param>
public sealed record AnimationSection(string Node, AnimationKind Kind, BlenderAxis Axis, string Value, double InFrom, double InTo,
    double OutFrom, double OutTo, double SmoothingSeconds);
