using System;

namespace PBSLoaderCommonExtra.Core.State.Simulation;

/// <summary>
/// Temperatura do motor, modelo simples da E2: com o motor ligado aproxima-se da temperatura de trabalho (mais
/// rápido acelerando); desligado, esfria até a do ambiente. A E5 troca este modelo pelo arrefecimento completo.
/// </summary>
public sealed record TemperatureModel
{
    /// <summary>Cria o modelo.</summary>
    /// <param name="ambientC">Temperatura do ambiente, em °C.</param>
    /// <param name="workingC">Temperatura de trabalho do motor, em °C.</param>
    /// <param name="heatingTimeConstantS">Constante de tempo do aquecimento em marcha lenta, em segundos (&gt; 0).</param>
    /// <param name="coolingTimeConstantS">Constante de tempo do resfriamento com o motor desligado, em segundos (&gt; 0).</param>
    /// <exception cref="ArgumentOutOfRangeException">Temperatura não finita ou constante de tempo não positiva.</exception>
    public TemperatureModel(double ambientC, double workingC, double heatingTimeConstantS, double coolingTimeConstantS)
    {
        if (!double.IsFinite(ambientC)) throw new ArgumentOutOfRangeException(nameof(ambientC));
        if (!double.IsFinite(workingC)) throw new ArgumentOutOfRangeException(nameof(workingC));
        if (!(heatingTimeConstantS > 0) || !double.IsFinite(heatingTimeConstantS)) throw new ArgumentOutOfRangeException(nameof(heatingTimeConstantS));
        if (!(coolingTimeConstantS > 0) || !double.IsFinite(coolingTimeConstantS)) throw new ArgumentOutOfRangeException(nameof(coolingTimeConstantS));
        AmbientC = ambientC;
        WorkingC = workingC;
        HeatingTimeConstantS = heatingTimeConstantS;
        CoolingTimeConstantS = coolingTimeConstantS;
    }

    /// <summary>Valores padrão: ambiente 20 °C, trabalho 88 °C, aquece em poucos minutos e esfria em horas.</summary>
    public static TemperatureModel Default { get; } = new(20, 88, 420, 3600);

    /// <summary>Temperatura do ambiente, em °C.</summary>
    public double AmbientC { get; }

    /// <summary>Temperatura de trabalho do motor, em °C.</summary>
    public double WorkingC { get; }

    /// <summary>Constante de tempo do aquecimento em marcha lenta, em segundos.</summary>
    public double HeatingTimeConstantS { get; }

    /// <summary>Constante de tempo do resfriamento com o motor desligado, em segundos.</summary>
    public double CoolingTimeConstantS { get; }

    /// <summary>
    /// Devolve a temperatura depois de <paramref name="deltaSeconds"/>. A solução é exata para qualquer passo, então
    /// serve também para o tempo em que o jogo ficou fechado. <paramref name="throttle"/> vai de 0 a 1 e acelera o
    /// aquecimento até o dobro.
    /// </summary>
    public double Advance(double temperatureC, bool engineRunning, double throttle, double deltaSeconds)
    {
        if (!(deltaSeconds > 0) || !double.IsFinite(deltaSeconds) || !double.IsFinite(temperatureC)) return temperatureC;

        double target = engineRunning ? WorkingC : AmbientC;
        double load = double.IsFinite(throttle) ? Math.Clamp(throttle, 0, 1) : 0;
        double timeConstant = engineRunning ? HeatingTimeConstantS / (1 + load) : CoolingTimeConstantS;
        return target + (temperatureC - target) * Math.Exp(-deltaSeconds / timeConstant);
    }
}
