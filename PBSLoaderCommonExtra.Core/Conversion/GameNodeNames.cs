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

    static readonly Regex ExtraWheelPattern = new(@"^_wheel_r[lr]\d_$", RegexOptions.CultureInvariant);
    static readonly Regex PartSuffixPattern = new(@"_t\d_", RegexOptions.CultureInvariant);
    static readonly Regex ArticulationPattern = new(@"_articulation\d+_(?:middle_)?", RegexOptions.CultureInvariant);

    /// <summary>O nó é uma sanfona do articulado (<c>_articulationN_</c> ou <c>_articulationN_middle_</c>).</summary>
    public static bool IsArticulation(string name) => ArticulationPattern.IsMatch(name);

    /// <summary>
    /// Nome de nó de sanfona (parte <paramref name="part"/>, a partir de 1; <paramref name="middle"/> para o miolo/aro
    /// rígido do meio) preservando sufixos de material que o jogo ainda possa ler.
    /// </summary>
    public static string Articulation(int part, bool middle, int index) =>
        string.Create(CultureInfo.InvariantCulture, $"_articulation{part}_{(middle ? "middle_" : "")}{index:000}");

    /// <summary>
    /// Roda de um eixo além dos dois da frente: o jogo liga <c>_wheel_rlN_</c> à roda N+1 do <c>rodas.txt</c>
    /// (<c>MEPControlesBus</c>), então o eixo da parte 1 do articulado, roda 3, é <c>_wheel_rl2_</c>.
    /// </summary>
    public static string ExtraWheel(VehicleSide side, int wheelNumber) =>
        string.Create(CultureInfo.InvariantCulture, $"_wheel_r{(side == VehicleSide.Right ? 'r' : 'l')}{wheelNumber - 1}_");

    /// <summary>
    /// Marca de parte do articulado: o jogo move todo nó cujo nome contém <c>_t1_</c> para a segunda parte e
    /// <c>_t2_</c> para a terceira (<c>MEPControlesBus.ConfiguraBusaoTemp</c>).
    /// </summary>
    public static string PartSuffix(int part) => string.Create(CultureInfo.InvariantCulture, $"_t{part}_");

    /// <summary>Banco número <paramref name="index"/> (a partir de 1).</summary>
    public static string Seat(int index) => string.Create(CultureInfo.InvariantCulture, $"{SeatPrefix}.{index:000}");

    /// <summary>O nome é um banco gerado pelo Extra.</summary>
    public static bool IsSeat(string name) => name.StartsWith(SeatPrefix, StringComparison.Ordinal);

    /// <summary>
    /// O nome é uma marca que o Extra gera (roda, volante, porta, banco ou parte). Num nó que o <c>pacote.toml</c> não
    /// cita, ela faria o jogo ligar uma peça que o Extra não conhece.
    /// </summary>
    public static bool IsGeneratedMarker(string name) =>
        name is WheelFrontLeft or WheelFrontRight or WheelRearLeft or WheelRearRight or SteeringWheel
        || IsSeat(name) || DoorLeafPattern.IsMatch(name) || ExtraWheelPattern.IsMatch(name) || PartSuffixPattern.IsMatch(name);
}
