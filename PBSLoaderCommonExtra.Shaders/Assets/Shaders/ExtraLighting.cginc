#ifndef EXTRA_LIGHTING_INCLUDED
#define EXTRA_LIGHTING_INCLUDED

#include "UnityPBSLighting.cginc"

// Mapa de reflexo do ônibus, renderizado pelo Extra em volta dele (HDR, com mipmaps).
UNITY_DECLARE_TEXCUBE(_ExtraReflection);
float _ExtraReflectionMips;
half _ExtraReflectionIntensity;

// O Piglet cria as texturas como lineares (B8G8R8A8_UNorm, visto no jogo) mesmo quando o glTF as declara sRGB; cor e
// emissão precisam da conversão aqui.
half4 ExtraSampleSrgb(sampler2D map, float2 uv)
{
    half4 value = tex2D(map, uv);
    return half4(GammaToLinearSpace(value.rgb), value.a);
}

// O glTF guarda a normal em RGB comum; o UnpackNormal da Unity espera o formato DXT5nm em algumas plataformas.
// Na face de trás de um material de dupla face, a normal é invertida para a luz cair do lado certo.
half3 ExtraUnpackGltfNormal(half4 packed, half scale, float facing)
{
    half3 normal = packed.rgb * 2 - 1;
    normal.xy *= scale;
    normal.z *= facing > 0 ? 1 : -1;
    return normalize(normal);
}

// Reflexo do ônibus na direção refletida, com a curva de rugosidade para mip que o Standard usa.
half3 ExtraEnvironment(float3 normal, float3 viewDir, half smoothness)
{
    half perceptualRoughness = SmoothnessToPerceptualRoughness(smoothness);
    half mip = perceptualRoughness * (1.7 - 0.7 * perceptualRoughness) * _ExtraReflectionMips;
    float3 reflected = reflect(-viewDir, normal);
    return UNITY_SAMPLE_TEXCUBE_LOD(_ExtraReflection, reflected, mip).rgb * _ExtraReflectionIntensity;
}

inline half4 LightingExtraStandard(SurfaceOutputStandard s, float3 viewDir, UnityGI gi)
{
    return LightingStandard(s, viewDir, gi);
}

// A luz difusa de ambiente continua a da cena; o especular indireto vem do mapa do ônibus, não das sondas da Unity.
inline void LightingExtraStandard_GI(SurfaceOutputStandard s, UnityGIInput data, inout UnityGI gi)
{
    gi = UnityGI_Base(data, s.Occlusion, s.Normal);
    gi.indirect.specular = ExtraEnvironment(s.Normal, data.worldViewDir, s.Smoothness) * s.Occlusion;
}

// Verniz (KHR_materials_clearcoat): camada dielétrica fina (F0 = 0,04) por cima da base. A base recebe só a energia
// que o verniz deixa passar.
half _clearcoat;
half _clearcoatRoughness;

// O mapa do ônibus tem resolução limitada e o GGX quase sem rugosidade vira um ponto de brilho que estoura o HDR; o
// verniz usa a mesma rugosidade mínima no brilho do sol e no reflexo.
half ExtraCoatRoughness()
{
    return max(_clearcoatRoughness, 0.05);
}

half3 ExtraCoatDirect(float3 normal, float3 viewDir, UnityLight light, half roughness)
{
    float3 halfDir = Unity_SafeNormalize(light.dir + viewDir);
    half nl = saturate(dot(normal, light.dir));
    half nv = saturate(dot(normal, viewDir));
    half nh = saturate(dot(normal, halfDir));
    half lh = saturate(dot(light.dir, halfDir));
    half alpha = max(roughness * roughness, 0.002);
    half specular = SmithJointGGXVisibilityTerm(nl, nv, alpha) * GGXTerm(nh, alpha) * UNITY_PI;
    return max(0, specular * nl) * light.color * FresnelTerm(0.04, lh);
}

inline half4 LightingExtraPaint(SurfaceOutputStandard s, float3 viewDir, UnityGI gi)
{
    half4 baseColor = LightingStandard(s, viewDir, gi);
    half nv = saturate(dot(s.Normal, viewDir));
    half coatFresnel = FresnelTerm(0.04, nv) * _clearcoat;
    half coatRoughness = ExtraCoatRoughness();
    half3 coat = ExtraCoatDirect(s.Normal, viewDir, gi.light, coatRoughness) * _clearcoat;
    // O reflexo do ambiente entra uma vez, na passada base; as passadas de luz extra somam só o brilho direto.
#ifdef UNITY_PASS_FORWARDBASE
    coat += ExtraEnvironment(s.Normal, viewDir, 1 - coatRoughness) * coatFresnel * s.Occlusion;
#endif
    baseColor.rgb = baseColor.rgb * (1 - coatFresnel) + coat;
    return baseColor;
}

inline void LightingExtraPaint_GI(SurfaceOutputStandard s, UnityGIInput data, inout UnityGI gi)
{
    LightingExtraStandard_GI(s, data, gi);
}

#endif
