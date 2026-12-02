namespace PBSLoaderCommonExtra.Core.Interaction;

/// <summary>Como o botão responde ao clique.</summary>
public enum ButtonKind
{
    /// <summary>Interruptor: cada clique inverte o estado e fica travado afundado enquanto ligado.</summary>
    Toggle,

    /// <summary>Pulso (campainha): afunda no clique e volta sozinho.</summary>
    Pulse,

    /// <summary>Ativo e afundado enquanto o botão do mouse fica apertado.</summary>
    Hold,

    /// <summary>Seletor giratório segmentado: cada clique avança uma posição (e clique direito volta).</summary>
    Rotary,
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

    /// <summary>Abre ou fecha a porta direita 1.</summary>
    DoorRight1,
    /// <summary>Abre ou fecha a porta direita 2.</summary>
    DoorRight2,
    /// <summary>Abre ou fecha a porta direita 3.</summary>
    DoorRight3,
    /// <summary>Abre ou fecha a porta direita 4.</summary>
    DoorRight4,
    /// <summary>Abre ou fecha a porta direita 5.</summary>
    DoorRight5,
    /// <summary>Abre ou fecha a porta direita 6.</summary>
    DoorRight6,

    /// <summary>Abre ou fecha a porta esquerda 1.</summary>
    DoorLeft1,
    /// <summary>Abre ou fecha a porta esquerda 2.</summary>
    DoorLeft2,
    /// <summary>Abre ou fecha a porta esquerda 3.</summary>
    DoorLeft3,
    /// <summary>Abre ou fecha a porta esquerda 4.</summary>
    DoorLeft4,
    /// <summary>Abre ou fecha a porta esquerda 5.</summary>
    DoorLeft5,
    /// <summary>Abre ou fecha a porta esquerda 6.</summary>
    DoorLeft6,

    /// <summary>Abre ou fecha todas as portas.</summary>
    AllDoors,

    /// <summary>Liga ou desliga o farol baixo.</summary>
    LowBeam,
    /// <summary>Liga ou desliga o farol alto.</summary>
    HighBeam,
    /// <summary>Liga ou desliga a seta esquerda.</summary>
    LeftBlinker,
    /// <summary>Liga ou desliga a seta direita.</summary>
    RightBlinker,
    /// <summary>Liga ou desliga o pisca-alerta.</summary>
    Hazard,

    /// <summary>Liga ou desliga a luz interna 1 (salão).</summary>
    InteriorLight1,
    /// <summary>Liga ou desliga a luz interna 2 (salão).</summary>
    InteriorLight2,
    /// <summary>Liga ou desliga a luz interna 3 (salão).</summary>
    InteriorLight3,

    /// <summary>Liga ou desliga os limpadores.</summary>
    Wipers,
    /// <summary>Liga ou desliga os limpadores rápidos.</summary>
    WipersFast,
    /// <summary>Liga ou desliga o ar-condicionado.</summary>
    AirConditioning,
    /// <summary>Passa para o próximo nível do ventilador do ar-condicionado.</summary>
    AirConditioningFan,

    /// <summary>Engata ré (R) no câmbio automático.</summary>
    GearReverse,
    /// <summary>Engata neutro (N) no câmbio automático.</summary>
    GearNeutral,
    /// <summary>Engata drive (D) no câmbio automático.</summary>
    GearDrive,

    /// <summary>Aumenta o nível do retarder.</summary>
    RetarderUp,
    /// <summary>Diminui o nível do retarder.</summary>
    RetarderDown,
    /// <summary>Liga ou desliga o retarder automático.</summary>
    RetarderAuto,

    /// <summary>Liga ou desliga o piloto automático.</summary>
    CruiseControl,
    /// <summary>Liga ou desliga o limitador de velocidade.</summary>
    SpeedLimiter,

    /// <summary>Toca/alterna a campainha de parada solicitada.</summary>
    StopRequest,

    /// <summary>Buzina (enquanto apertado).</summary>
    Horn,

    /// <summary>Seletor giratório de farol (0 = desligado, 1 = baixo, 2 = alto).</summary>
    HeadlightSelector,

    /// <summary>Seletor giratório de limpadores (0 = desligado, 1 = normal, 2 = rápido).</summary>
    WiperSelector,

    /// <summary>Seletor giratório de câmbio automático (0 = R, 1 = N, 2 = D).</summary>
    GearSelector,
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
/// <param name="RotateDeg">Ângulo de giro em graus ao acionar (switch/gangorra) ou por posição (giratório).</param>
/// <param name="RotateAxis">Eixo local do Blender em torno do qual o botão gira.</param>
/// <param name="Positions">Número de posições segmentadas no tipo <see cref="ButtonKind.Rotary"/> (2 a 12).</param>
public sealed record ButtonSection(string Node, string Title, ButtonKind Kind, string? State, GameAction Action, string? Requires,
    string? BlockedText, double TravelMm, BlenderAxis TravelAxis, string? Event = null,
    double RotateDeg = 0, BlenderAxis RotateAxis = default, int Positions = 3);

/// <summary>Um item de <c>[[clipe]]</c>: um clipe do Blender que toca para a frente quando a expressão fica verdadeira e
/// volta quando fica falsa.</summary>
/// <param name="Name">Nome do clipe (a ação do Blender).</param>
/// <param name="When">Expressão do estado.</param>
/// <param name="Speed">Velocidade (1 = a duração do Blender).</param>
public sealed record ClipSection(string Name, string When, double Speed);

/// <summary>Tipo de luz real da Unity criada pelo Extra.</summary>
public enum LightKind
{
    /// <summary>Luz pontual em todas as direções (salão, cabine, degrau).</summary>
    Point,

    /// <summary>Foco direcional em cone (farol baixo/alto, neblina, ré).</summary>
    Spot,
}

/// <summary>Um item de <c>[[luz]]</c>: uma luz real (PointLight ou SpotLight) presa a um nó do GLB.</summary>
/// <param name="Node">Nó do GLB (Light ou Empty do Blender) onde a luz fica.</param>
/// <param name="Kind">Ponto ou spot.</param>
/// <param name="When">Expressão do estado que liga/modula a luz (0 = apagada, 1 = força total).</param>
/// <param name="ColorHex">Cor em formato <c>#RRGGBB</c>.</param>
/// <param name="Intensity">Intensidade da luz na Unity.</param>
/// <param name="RangeM">Alcance em metros.</param>
/// <param name="SpotAngleDeg">Abertura do cone em graus (usada no tipo spot).</param>
/// <param name="Direction">Eixo local do Blender para onde o spot aponta, ou null para usar a direção nativa da Light do Blender.</param>
/// <param name="Atmosphere">Intensidade do feixe/halo atmosférico (0 = desligado, 1 = automático, até 3 = mais forte).</param>
public sealed record LightSection(string Node, LightKind Kind, string When, string ColorHex, double Intensity, double RangeM,
    double SpotAngleDeg, BlenderAxis? Direction = null, double Atmosphere = 1.0);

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
