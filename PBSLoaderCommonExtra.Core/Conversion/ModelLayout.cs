using System.Collections.Generic;
using System.Numerics;
using PBSLoaderCommonExtra.Core.Manifest;

namespace PBSLoaderCommonExtra.Core.Conversion;

/// <summary>Uma porta já convertida: lado, número no lado, uso e posição de cada folha.</summary>
public sealed record DoorLayout(VehicleSide Side, int Number, DoorUse Use, IReadOnlyList<Vector3> Leaves);

/// <summary>
/// Posições medidas no modelo convertido, em metros e na convenção do jogo (frente em +Z, esquerda do motorista em
/// −X, Y para cima), relativas à raiz do modelo.
/// </summary>
public sealed record ModelLayout(
    Vector3 WheelFrontLeft,
    Vector3 WheelFrontRight,
    Vector3 WheelRearLeft,
    Vector3 WheelRearRight,
    Vector3? SteeringWheel,
    Quaternion? SteeringWheelRotation,
    IReadOnlyList<DoorLayout> Doors,
    int SeatCount,
    Vector3 BoundsMin,
    Vector3 BoundsMax);
