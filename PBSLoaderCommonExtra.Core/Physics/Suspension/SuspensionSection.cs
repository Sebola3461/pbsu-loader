namespace PBSLoaderCommonExtra.Core.Physics.Suspension;

/// <summary>Tipo de suspensão.</summary>
public enum SuspensionType
{
    /// <summary>Mola e amortecedor fixos.</summary>
    Spring,

    /// <summary>Mola a ar, com nivelamento, ajoelhamento e elevação.</summary>
    Air,
}

/// <summary>Quais rodas do lado da porta descem ao ajoelhar.</summary>
public enum KneelAxles
{
    /// <summary>Só a roda dianteira do lado da porta.</summary>
    Front,

    /// <summary>Todas as rodas do lado da porta.</summary>
    All,
}

/// <summary>Seção <c>[suspensao]</c>, tipo mola.</summary>
/// <param name="SpringNPerM">Rigidez por roda, em N/m.</param>
/// <param name="DamperNsPerM">Amortecimento por roda, em N·s/m.</param>
public sealed record SpringSuspension(double SpringNPerM, double DamperNsPerM);

/// <summary>Seção <c>[suspensao]</c>, tipo ar.</summary>
/// <param name="FrequencyHz">Frequência própria (a rigidez acompanha a carga para mantê-la).</param>
/// <param name="DampingRatio">Razão de amortecimento crítico.</param>
/// <param name="LevelingMmPerS">Velocidade da válvula niveladora.</param>
/// <param name="KneelMm">Quanto o lado da porta desce ao ajoelhar (0 = sem ajoelhamento).</param>
/// <param name="KneelRight">A porta fica do lado direito.</param>
/// <param name="KneelAxles">Rodas que descem.</param>
/// <param name="KneelMmPerS">Velocidade de ajoelhar, elevar e voltar.</param>
/// <param name="LiftMm">Quanto o ônibus sobe ao elevar (0 = sem elevação).</param>
public sealed record AirSuspension(double FrequencyHz, double DampingRatio, double LevelingMmPerS, double KneelMm, bool KneelRight,
    KneelAxles KneelAxles, double KneelMmPerS, double LiftMm);

/// <summary>Seção <c>[suspensao]</c>.</summary>
/// <param name="Type">Tipo.</param>
/// <param name="Spring">Parâmetros da mola, quando o tipo é mola.</param>
/// <param name="Air">Parâmetros do ar, quando o tipo é ar.</param>
public sealed record SuspensionSection(SuspensionType Type, SpringSuspension? Spring, AirSuspension? Air);

/// <summary>Seção <c>[articulacao]</c>, aplicada às juntas entre as partes do ônibus.</summary>
/// <param name="DampingNmsPerRad">Amortecimento da guinada (dobra), em N·m·s/rad, na folga.</param>
/// <param name="LimitDegrees">Ângulo máximo de dobra (batente duro da junta).</param>
/// <param name="SoftLimitDegrees">
/// A partir deste ângulo o amortecimento da guinada cresce e o trem de força do empurrador perde torque (0 no
/// batente); antes dele vale só <see cref="DampingNmsPerRad"/>, sem crescer.
/// </param>
/// <param name="LateralDampingNmsPerRad">
/// Amortecimento de rolagem/arfagem entre as partes, em N·m·s/rad (só amortecedor, sem mola: a bucha do pivô não tem
/// uma "posição reta" confiável para travar — ver <c>ExtraSuspension.ConfigureJoint</c>).
/// </param>
public sealed record ArticulationSection(
    double DampingNmsPerRad,
    double LimitDegrees,
    double SoftLimitDegrees,
    double LateralDampingNmsPerRad);
