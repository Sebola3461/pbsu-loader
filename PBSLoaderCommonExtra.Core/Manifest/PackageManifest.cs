using System.Collections.Generic;

namespace PBSLoaderCommonExtra.Core.Manifest;

/// <summary>Direção da frente do ônibus no GLB exportado.</summary>
public enum ModelFront
{
    /// <summary>Frente em +Z, a convenção do glTF exportado pelo Blender.</summary>
    PositiveZ,

    /// <summary>Frente em −Z.</summary>
    NegativeZ,
}

/// <summary>Tipo de chassi.</summary>
public enum ChassisType
{
    /// <summary>Ônibus de uma parte só.</summary>
    Rigid,

    /// <summary>Duas partes com uma articulação.</summary>
    Articulated,

    /// <summary>Três partes com duas articulações.</summary>
    BiArticulated,
}

/// <summary>Qual parte do articulado traciona.</summary>
public enum Traction
{
    /// <summary>Motor e eixo de tração na parte de trás (empurrador).</summary>
    Pusher,

    /// <summary>Motor e eixo de tração na parte da frente (puxador).</summary>
    Puller,
}

/// <summary>Lado do ônibus, do ponto de vista do motorista.</summary>
public enum VehicleSide
{
    /// <summary>Direito.</summary>
    Right,

    /// <summary>Esquerdo.</summary>
    Left,
}

/// <summary>Uso de uma porta pelos passageiros.</summary>
public enum DoorUse
{
    /// <summary>Só entrada.</summary>
    Entrance,

    /// <summary>Só saída.</summary>
    Exit,

    /// <summary>Entrada e saída.</summary>
    Both,
}

/// <summary>Seção <c>[modelo]</c>.</summary>
/// <param name="File">Caminho do GLB, relativo à pasta do pacote.</param>
/// <param name="Front">Frente do ônibus no GLB.</param>
public sealed record ModelSection(string File, ModelFront Front);

/// <summary>Seção <c>[chassi]</c>.</summary>
/// <param name="Type">Tipo de chassi.</param>
/// <param name="MassKg">Massa em kg (no articulado, só a parte da frente).</param>
/// <param name="Traction">Qual parte traciona, no articulado.</param>
public sealed record ChassisSection(ChassisType Type, double MassKg, Traction Traction = Traction.Pusher);

/// <summary>Um item de <c>[[parte]]</c>: cada parte do articulado depois da frente, na ordem.</summary>
/// <param name="MassKg">Massa da parte, em kg.</param>
/// <param name="NodePrefix">Os nós do GLB cujo nome começa com este prefixo (e os filhos deles) são desta parte.</param>
/// <param name="LeftWheel">Nó da roda esquerda do eixo desta parte.</param>
/// <param name="RightWheel">Nó da roda direita.</param>
/// <param name="Joint">Nó no pivô da articulação entre esta parte e a anterior.</param>
public sealed record PartSection(double MassKg, string NodePrefix, string LeftWheel, string RightWheel, string Joint);

/// <summary>Seção <c>[rodas]</c>: raio e o nó de cada roda no GLB.</summary>
public sealed record WheelsSection(double RadiusM, string FrontLeft, string FrontRight, string RearLeft, string RearRight);

/// <summary>Seção <c>[volante]</c>.</summary>
/// <param name="Node">Nó do volante no GLB.</param>
/// <param name="Turns">Voltas de batente a batente.</param>
public sealed record SteeringWheelSection(string Node, double Turns);

/// <summary>Um item de <c>[[portas]]</c>.</summary>
/// <param name="Side">Lado.</param>
/// <param name="Leaves">Nós das folhas no GLB (uma ou duas).</param>
/// <param name="Use">Uso pelos passageiros.</param>
public sealed record DoorSection(VehicleSide Side, IReadOnlyList<string> Leaves, DoorUse Use);

/// <summary>Seção <c>[bancos]</c>.</summary>
/// <param name="Prefix">Todo nó cujo nome começa com este prefixo vira um banco.</param>
public sealed record SeatsSection(string Prefix);

/// <summary>
/// O <c>pacote.toml</c> de um ônibus Extra, já validado. <c>Values</c> são os estados e parâmetros declarados em
/// <c>[[estado]]</c> e <c>[[parametro]]</c> (lista vazia quando não há); <c>Parts</c>, as partes do articulado depois
/// da frente (vazia no rígido); <c>Buttons</c>, <c>Animations</c> e <c>Clips</c>, os <c>[[botao]]</c>, <c>[[animar]]</c> e
/// <c>[[clipe]]</c>.
/// </summary>
public sealed record PackageManifest(
    int Format,
    string Id,
    string Name,
    string Author,
    string Version,
    ModelSection Model,
    ChassisSection Chassis,
    WheelsSection Wheels,
    SteeringWheelSection? SteeringWheel,
    IReadOnlyList<DoorSection> Doors,
    SeatsSection? Seats,
    IReadOnlyList<State.ValueDefinition> Values,
    IReadOnlyList<PartSection>? Parts = null,
    IReadOnlyList<Interaction.ButtonSection>? Buttons = null,
    IReadOnlyList<Interaction.AnimationSection>? Animations = null,
    IReadOnlyList<Interaction.ClipSection>? Clips = null,
    IReadOnlyList<Screens.ScreenSection>? Screens = null);
