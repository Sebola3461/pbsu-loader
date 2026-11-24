using System;
using System.Globalization;
using System.Text.RegularExpressions;
using PBSLoaderCommonExtra.Core.Manifest;

namespace PBSLoaderCommonExtra.Core.Conversion;

/// <summary>Nomes de nó que o jogo reconhece no modelo do ônibus (strings do jogo, conferidas na E0).</summary>
public static class GameNodeNames
{
    /// <summary>Roda dianteira esquerda.</summary>
    public const string WheelFrontLeft = "_wheel_fl_";

    /// <summary>Roda dianteira direita.</summary>
    public const string WheelFrontRight = "_wheel_fr_";

    /// <summary>Roda traseira esquerda.</summary>
    public const string WheelRearLeft = "_wheel_rl_";

    /// <summary>Roda traseira direita.</summary>
    public const string WheelRearRight = "_wheel_rr_";

    /// <summary>Volante.</summary>
    public const string SteeringWheel = "_steering_wheel_";

    const string SeatPrefix = "_sit_";

    static readonly Regex DoorLeafPattern = new(@"^_[rl]door_\d+x\d+_$", RegexOptions.CultureInvariant);

    /// <summary>Folha de porta: lado, número da porta naquele lado (a partir de 1) e número da folha (1 ou 2).</summary>
    public static string DoorLeaf(VehicleSide side, int door, int leaf) =>
        string.Create(CultureInfo.InvariantCulture, $"_{(side == VehicleSide.Right ? 'r' : 'l')}door_{door}x{leaf}_");

    /// <summary>Banco número <paramref name="index"/> (a partir de 1).</summary>
    public static string Seat(int index) => string.Create(CultureInfo.InvariantCulture, $"{SeatPrefix}.{index:000}");

    /// <summary>O nome é um banco gerado pelo Extra.</summary>
    public static bool IsSeat(string name) => name.StartsWith(SeatPrefix, StringComparison.Ordinal);

    /// <summary>
    /// O nome é uma marca que o Extra gera (roda, volante, porta ou banco). Num nó que o <c>pacote.toml</c> não
    /// cita, ela faria o jogo ligar uma peça que o Extra não conhece.
    /// </summary>
    public static bool IsGeneratedMarker(string name) =>
        name is WheelFrontLeft or WheelFrontRight or WheelRearLeft or WheelRearRight or SteeringWheel
        || IsSeat(name) || DoorLeafPattern.IsMatch(name);
}
