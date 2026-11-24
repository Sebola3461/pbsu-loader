using System.Collections.Generic;
using MelonLoader;
using PBSLoaderCommonExtra.Core.Rendering;
using PBSLoaderCommonUtils.Veiculos;
using UnityEngine;

namespace PBSLoaderCommonExtra.Rendering;

/// <summary>
/// Quando o veículo do jogador é um ônibus Extra, troca os materiais do Piglet pelos shaders do Extra e mantém o
/// reflexo do ônibus. O modelo glTF termina de carregar alguns quadros depois de o veículo existir, e partes podem
/// chegar aos poucos, então a troca espera e continua varrendo por um tempo.
/// </summary>
internal sealed class ExtraBusRenderer
{
    const float SettleSeconds = 0.5f;
    const float SweepSeconds = 15f;

    readonly ShaderLibrary _shaders;
    readonly MelonLogger.Instance _log;
    string? _busId;
    float _changedAt;
    int _swappedTotal;
    IReadOnlyDictionary<string, MaterialPlan> _plans = new Dictionary<string, MaterialPlan>();
    BusReflection? _reflection;

    public ExtraBusRenderer(ShaderLibrary shaders, MelonLogger.Instance log)
    {
        _shaders = shaders;
        _log = log;
    }

    public void OnVehicleChanged()
    {
        _reflection?.Dispose();
        _reflection = null;
        _swappedTotal = 0;
        _busId = Veiculo.Existe ? ExtraShaders.ExtraBusId(Veiculo.Pasta) : null;
        _plans = _busId is null ? new Dictionary<string, MaterialPlan>() : MaterialPlanner.Load(Veiculo.Pasta);
        _changedAt = Time.unscaledTime;
    }

    public void Tick()
    {
        if (_busId is null) return;
        float elapsed = Time.unscaledTime - _changedAt;
        if (elapsed >= SettleSeconds && elapsed < SweepSeconds) Sweep();
        else if (elapsed >= SweepSeconds && _swappedTotal == 0) GiveUp();
        _reflection?.Tick();
    }

    void Sweep()
    {
        if (Veiculo.Raiz == null) return;

        // Os shaders do Extra dependem do mapa de reflexo; sem ele, o material fica como o jogo carregou.
        if (_reflection is null)
        {
            if (Camera.main is not { } main) return;
            _reflection = new BusReflection(Veiculo.Raiz, Veiculo.Caixa.center, main);
        }

        int swapped = SwapMaterials(Veiculo.Raiz);
        if (swapped == 0) return;
        _swappedTotal += swapped;
        _log.Msg($"{_busId}: {swapped} material(is) com shader do Extra (total {_swappedTotal})");
    }

    void GiveUp()
    {
        _log.Warning($"{_busId}: nenhum material do Piglet encontrado em {SweepSeconds} s; o ônibus fica com os materiais do jogo");
        _reflection?.Dispose();
        _reflection = null;
        _busId = null;
    }

    int SwapMaterials(Transform root)
    {
        int swapped = 0;
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            foreach (Material material in renderer.sharedMaterials)
            {
                if (material == null || ExtraShaders.ReplacementFor(material.shader.name) is not { } fallback) continue;
                MaterialPlan? plan = PlanFor(material, fallback);
                Shader? shader = (plan is null ? null : _shaders.Find(plan.Shader)) ?? _shaders.Find(fallback);
                if (shader is null) continue;
                bool planned = plan is not null && shader.name == plan.Shader;
                material.shader = shader;
                if (planned) ApplyFloats(material, plan!);
                DisablePlaceholderNormal(material);
                swapped++;
            }
        }

        return swapped;
    }

    // O plano só vale se for do mesmo tipo que o Piglet importou: vidro para material transparente, opaco para opaco.
    MaterialPlan? PlanFor(Material material, string fallback)
    {
        if (!_plans.TryGetValue(material.name, out MaterialPlan? plan)) return null;
        bool planIsGlass = plan.Shader == ExtraShaders.Glass;
        return planIsGlass == (fallback == ExtraShaders.Glass) ? plan : null;
    }

    // Sem mapa de normal no glTF, o Piglet põe a RuntimeDefaultNormalTexture da Unity, que é sRGB e codificada para o
    // UnpackNormal; lida como normal RGB do glTF ela entorta a superfície uns 45°.
    static void DisablePlaceholderNormal(Material material)
    {
        if (!material.HasProperty("_normalTexture")) return;
        Texture normal = material.GetTexture("_normalTexture");
        if (normal == null || normal.name.StartsWith("RuntimeDefault", System.StringComparison.Ordinal))
            material.SetFloat("_normalScale", 0f);
    }

    static void ApplyFloats(Material material, MaterialPlan plan)
    {
        foreach ((string property, float value) in plan.Floats)
            if (material.HasProperty(property)) material.SetFloat(property, value);
    }
}
