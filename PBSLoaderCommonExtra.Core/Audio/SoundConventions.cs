using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PBSLoaderCommonExtra.Core.Audio;

/// <summary>Papel de um evento do FMOD reconhecido pelo nome.</summary>
public enum SoundRole
{
    /// <summary>Contínuo enquanto o motor funciona.</summary>
    Engine,

    /// <summary>Uma vez quando o motor pega.</summary>
    Start,

    /// <summary>Uma vez quando o motor para.</summary>
    Stop,

    /// <summary>Contínuo com o retarder agindo.</summary>
    Retarder,

    /// <summary>Contínuo com a ventoinha do radiador ligada.</summary>
    Fan,

    /// <summary>Contínuo com o compressor de ar carregando.</summary>
    Compressor,

    /// <summary>Contínuo com o ônibus andando (rodagem, pneus).</summary>
    Rolling,

    /// <summary>Uma vez quando as portas abrem.</summary>
    DoorOpen,

    /// <summary>Uma vez quando as portas fecham.</summary>
    DoorClose,

    /// <summary>Uma vez a cada piscada da seta.</summary>
    Indicator,

    /// <summary>Uma vez ao puxar ou soltar o freio de estacionamento.</summary>
    Handbrake,

    /// <summary>Uma vez a cada troca de marcha.</summary>
    GearShift,

    /// <summary>Uma vez ao soltar o pedal de freio (alívio do ar).</summary>
    BrakeRelease,

    /// <summary>Contínuo enquanto a buzina é pedida.</summary>
    Horn,

    /// <summary>Contínuo com a ré engatada (alarme de ré).</summary>
    Reverse,

    /// <summary>Uma vez quando a luz da seta apaga, em cada piscada.</summary>
    IndicatorOff,

    /// <summary>Uma vez ao puxar o freio de estacionamento.</summary>
    HandbrakeApply,

    /// <summary>Uma vez ao soltar o freio de estacionamento.</summary>
    HandbrakeRelease,

    /// <summary>Uma vez quando o compressor para de carregar (válvula de descarga).</summary>
    AirCutoff,
}

/// <summary>Grandeza do ônibus que alimenta um parâmetro do FMOD reconhecido pelo nome.</summary>
public enum SoundSignal
{
    /// <summary>Rotação do motor, em rpm (valor real).</summary>
    Rpm,

    /// <summary>Carga do motor, de 0 a 1.</summary>
    Load,

    /// <summary>Acelerador, de 0 a 1.</summary>
    Throttle,

    /// <summary>Freio, de 0 a 1.</summary>
    Brake,

    /// <summary>Retarder, de 0 a 1.</summary>
    Retarder,

    /// <summary>Velocidade, em km/h (valor real).</summary>
    SpeedKmh,

    /// <summary>Marcha engatada (valor real).</summary>
    Gear,

    /// <summary>Pressão do turbo estimada, de 0 a 1.</summary>
    Turbo,

    /// <summary>Pressão do ar em relação ao corte do compressor, de 0 a 1.</summary>
    Air,

    /// <summary>Câmera dentro do ônibus (1) ou fora (0).</summary>
    Inside,

    /// <summary>Rotação na saída do câmbio, em rpm (valor real).</summary>
    TransmissionRpm,

    /// <summary>Motor funcionando (1) ou não (0); é o <c>play</c> dos sons de motor da SCS.</summary>
    Play,

    /// <summary>Câmera fora do ônibus (1) ou dentro (0).</summary>
    Outside,
}

/// <summary>O estado do ônibus que os sons automáticos usam, lido a cada quadro.</summary>
public readonly record struct SoundSignals(bool EngineRunning, double Rpm, double Load, double Throttle, double Brake, double Retarder,
    double SpeedKmh, int Gear, double Air, bool Inside, double TransmissionRpm, bool DoorsOpen, bool Indicator, bool Handbrake,
    bool Fan, bool Compressor, double IdleRpm, double CutoffRpm, bool Horn = false);

/// <summary>
/// Convenção de nomes do som automático: o papel de cada evento vem do fim do caminho (<c>event:/Onibus/Motor</c>) e a
/// fonte de cada parâmetro vem do nome dele, em português ou inglês, sem diferença de maiúsculas, acento, espaço ou
/// hífen.
/// </summary>
public static class SoundConventions
{
    static readonly Dictionary<string, SoundRole> Roles = Table(new (SoundRole, string[])[]
    {
        (SoundRole.Engine, new[] { "motor", "engine", "exhaust", "escapamento", "turbo" }),
        (SoundRole.Start, new[] { "partida", "start", "starter", "motor_partida", "engine_start" }),
        (SoundRole.Stop, new[] { "desligar", "desligamento", "stop", "engine_stop", "motor_desligar" }),
        (SoundRole.Retarder, new[] { "retarder", "retardador" }),
        (SoundRole.Fan, new[] { "ventoinha", "ventilador", "fan" }),
        (SoundRole.Compressor, new[] { "compressor", "compressor_ar", "air_compressor" }),
        (SoundRole.Rolling, new[] { "rodagem", "pneus", "rolling", "tyres", "tires", "road", "aero_noise", "vento" }),
        (SoundRole.DoorOpen, new[] { "porta_abrir", "porta_abre", "abrir_porta", "door_open" }),
        (SoundRole.DoorClose, new[] { "porta_fechar", "porta_fecha", "fechar_porta", "door_close" }),
        (SoundRole.Indicator, new[] { "seta", "pisca", "indicator", "blinker", "blinker_on", "turn_signal", "seta_on", "pisca_on" }),
        (SoundRole.IndicatorOff, new[] { "blinker_off", "seta_off", "pisca_off", "indicator_off" }),
        (SoundRole.Horn, new[] { "buzina", "horn", "air_horn", "buzina_ar" }),
        (SoundRole.Reverse, new[] { "reverse", "alarme_re", "bip_re", "reverse_beep" }),
        (SoundRole.HandbrakeApply, new[] { "stick_park_brake", "puxar_freio_de_mao", "handbrake_on", "park_brake_on" }),
        (SoundRole.HandbrakeRelease, new[] { "stick_park_brake_off", "soltar_freio_de_mao", "handbrake_off", "park_brake_off" }),
        (SoundRole.AirCutoff, new[] { "air_cutoff", "descarga_compressor", "corte_compressor" }),
        (SoundRole.Handbrake, new[] { "freio_de_mao", "freio_estacionamento", "handbrake", "parking_brake" }),
        (SoundRole.GearShift, new[] { "cambio", "troca_marcha", "troca_de_marcha", "gear_shift", "shift", "gearbox", "air_gear" }),
        (SoundRole.BrakeRelease, new[] { "alivio_freio", "freio_ar", "brake_release", "air_brake" }),
    });

    static readonly Dictionary<string, SoundSignal> Signals = Table(new (SoundSignal, string[])[]
    {
        (SoundSignal.Rpm, new[] { "rpm", "rotacao", "engine_rpm", "motor_rpm" }),
        (SoundSignal.Load, new[] { "carga", "load", "engine_load" }),
        (SoundSignal.Throttle, new[] { "acelerador", "throttle", "gas" }),
        (SoundSignal.Brake, new[] { "freio", "brake" }),
        (SoundSignal.Retarder, new[] { "retarder", "retardador" }),
        (SoundSignal.SpeedKmh, new[] { "velocidade", "speed", "kmh", "aero_speed" }),
        (SoundSignal.Gear, new[] { "marcha", "gear" }),
        (SoundSignal.Turbo, new[] { "turbo", "boost" }),
        (SoundSignal.Air, new[] { "ar", "air", "air_pressure", "pressao_ar" }),
        (SoundSignal.Inside, new[] { "interno", "interior", "inside" }),
        (SoundSignal.TransmissionRpm, new[] { "trans_rpm", "cambio_rpm", "cardan_rpm", "transmission_rpm" }),
        (SoundSignal.Play, new[] { "play", "tocar" }),
        (SoundSignal.Outside, new[] { "cabin_out", "externo", "exterior", "outside" }),
    });

    /// <summary>
    /// Papel do evento pelo último trecho do caminho, ou null se não for reconhecido. Um número no fim
    /// (<c>horn_01</c>, <c>air_horn_04</c>) é ignorado.
    /// </summary>
    public static SoundRole? RoleOf(string eventPath)
    {
        int slash = eventPath.LastIndexOf('/');
        string name = Normalize(slash >= 0 ? eventPath[(slash + 1)..] : eventPath);
        if (Roles.TryGetValue(name, out SoundRole role)) return role;
        string withoutNumber = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').TrimEnd('_');
        return withoutNumber.Length < name.Length && Roles.TryGetValue(withoutNumber, out role) ? role : null;
    }

    /// <summary>
    /// Papel de um evento sem nome (banco sem <c>Master.strings.bank</c> nem arquivo de GUIDs que bata) pelos parâmetros
    /// dele, como no modelo de som da SCS: com <c>rpm</c> é motor ou escapamento, com <c>turbo</c> e <c>play</c> é turbo
    /// (os dois tocam com o motor), com <c>retarder</c> é retarder. Eventos de uma vez não têm como ser reconhecidos.
    /// </summary>
    public static SoundRole? RoleFromParameters(IEnumerable<string> parameterNames, bool oneShot)
    {
        if (oneShot) return null;
        var signals = new HashSet<SoundSignal>();
        foreach (string name in parameterNames)
            if (SignalOf(name) is { } signal) signals.Add(signal);
        if (signals.Contains(SoundSignal.Rpm) && signals.Contains(SoundSignal.Play)) return SoundRole.Engine;
        if (signals.Contains(SoundSignal.Turbo) && signals.Contains(SoundSignal.Play)) return SoundRole.Engine;
        return signals.Contains(SoundSignal.Retarder) ? SoundRole.Retarder : null;
    }

    /// <summary>Grandeza do parâmetro pelo nome, ou null se não for reconhecido.</summary>
    public static SoundSignal? SignalOf(string parameterName) =>
        Signals.TryGetValue(Normalize(parameterName), out SoundSignal signal) ? signal : null;

    /// <summary>A grandeza vem de 0 a 1 e é levada à faixa do parâmetro; as outras vão em valor real, limitadas à faixa.</summary>
    public static bool IsFraction(SoundSignal signal) =>
        signal is not (SoundSignal.Rpm or SoundSignal.SpeedKmh or SoundSignal.Gear or SoundSignal.TransmissionRpm);

    /// <summary>Valor da grandeza.</summary>
    public static double Read(SoundSignal signal, in SoundSignals s) => signal switch
    {
        SoundSignal.Rpm => s.Rpm,
        SoundSignal.Load => s.Load,
        SoundSignal.Throttle => s.Throttle,
        SoundSignal.Brake => s.Brake,
        SoundSignal.Retarder => s.Retarder,
        SoundSignal.SpeedKmh => Math.Abs(s.SpeedKmh),
        SoundSignal.Gear => s.Gear,
        SoundSignal.Turbo => s.Load * Math.Clamp((s.Rpm - s.IdleRpm) / Math.Max(1, s.CutoffRpm - s.IdleRpm), 0, 1),
        SoundSignal.Air => s.Air,
        SoundSignal.Inside => s.Inside ? 1 : 0,
        SoundSignal.Play => s.EngineRunning ? 1 : 0,
        SoundSignal.Outside => s.Inside ? 0 : 1,
        _ => Math.Abs(s.TransmissionRpm),
    };

    /// <summary>Valor que vai para o parâmetro do FMOD com faixa [<paramref name="min"/>, <paramref name="max"/>].</summary>
    public static double ToParameter(SoundSignal signal, in SoundSignals s, double min, double max)
    {
        double value = Read(signal, s);
        if (!double.IsFinite(value)) value = 0;
        if (IsFraction(signal)) value = min + (max - min) * Math.Clamp(value, 0, 1);
        return max >= min ? Math.Clamp(value, min, max) : value;
    }

    /// <summary>Nome sem acento, minúsculo, com espaço e hífen virando "_".</summary>
    public static string Normalize(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (char c in name.Trim().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(c is ' ' or '-' ? '_' : char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }

    static Dictionary<string, T> Table<T>((T Value, string[] Names)[] rows) where T : struct
    {
        var table = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach ((T value, string[] names) in rows)
            foreach (string name in names) table[name] = value;
        return table;
    }
}

/// <summary>Decide quando um evento de papel reconhecido toca, para ou dispara, pelo estado do ônibus.</summary>
public sealed class AutoSoundLogic
{
    const double MovingKmh = 1;
    const double RetarderMinKmh = 3;
    const double BrakePressed = 0.3, BrakeReleased = 0.05;

    bool _initialized;
    bool _playing;
    SoundSignals _last;
    bool _brakeArmed;

    /// <summary>Cria a lógica do papel.</summary>
    public AutoSoundLogic(SoundRole role) => Role = role;

    /// <summary>O papel.</summary>
    public SoundRole Role { get; }

    /// <summary>Avalia o estado. Disparos não tocam no primeiro quadro (ao entrar no ônibus).</summary>
    public SoundCommand Update(in SoundSignals s)
    {
        bool first = !_initialized;
        _initialized = true;
        SoundSignals previous = first ? s : _last;
        _last = s;

        if (Continuous(s) is { } on)
        {
            if (on == _playing) return default;
            _playing = on;
            return new SoundCommand(on, !on, false);
        }

        if (s.Brake >= BrakePressed) _brakeArmed = true;
        return new SoundCommand(false, false, !first && Fires(previous, s));
    }

    bool? Continuous(in SoundSignals s) => Role switch
    {
        SoundRole.Engine => s.EngineRunning,
        SoundRole.Retarder => s.Retarder > 0 && Math.Abs(s.SpeedKmh) > RetarderMinKmh,
        SoundRole.Fan => s.Fan,
        SoundRole.Compressor => s.Compressor,
        SoundRole.Rolling => Math.Abs(s.SpeedKmh) > MovingKmh,
        SoundRole.Horn => s.Horn,
        SoundRole.Reverse => s.Gear < 0,
        _ => null,
    };

    bool Fires(in SoundSignals before, in SoundSignals now)
    {
        switch (Role)
        {
            case SoundRole.Start: return !before.EngineRunning && now.EngineRunning;
            case SoundRole.Stop: return before.EngineRunning && !now.EngineRunning;
            case SoundRole.DoorOpen: return !before.DoorsOpen && now.DoorsOpen;
            case SoundRole.DoorClose: return before.DoorsOpen && !now.DoorsOpen;
            case SoundRole.Indicator: return !before.Indicator && now.Indicator;
            case SoundRole.IndicatorOff: return before.Indicator && !now.Indicator;
            case SoundRole.HandbrakeApply: return !before.Handbrake && now.Handbrake;
            case SoundRole.HandbrakeRelease: return before.Handbrake && !now.Handbrake;
            case SoundRole.AirCutoff: return before.Compressor && !now.Compressor;
            case SoundRole.Handbrake: return before.Handbrake != now.Handbrake;
            case SoundRole.GearShift: return before.Gear != now.Gear;
            default:
                if (!_brakeArmed || now.Brake > BrakeReleased) return false;
                _brakeArmed = false;
                return true;
        }
    }
}
