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
half3 ExtraUnpackGltfNormal(half4 packed, half scale)
{
    half3 normal = packed.rgb * 2 - 1;
    normal.xy *= scale;
    return normalize(normal);
}

inline half4 LightingExtraStandard(SurfaceOutputStandard s, float3 viewDir, UnityGI gi)
{
    return LightingStandard(s, viewDir, gi);
}

// A luz difusa de ambiente continua a da cena; o especular indireto vem do mapa do ônibus, não das sondas da Unity, com
// a mesma curva de rugosidade para mip que o Standard usa.
inline void LightingExtraStandard_GI(SurfaceOutputStandard s, UnityGIInput data, inout UnityGI gi)
{
    gi = UnityGI_Base(data, s.Occlusion, s.Normal);
    half perceptualRoughness = SmoothnessToPerceptualRoughness(s.Smoothness);
    half mip = perceptualRoughness * (1.7 - 0.7 * perceptualRoughness) * _ExtraReflectionMips;
    float3 reflected = reflect(-data.worldViewDir, s.Normal);
    half3 environment = UNITY_SAMPLE_TEXCUBE_LOD(_ExtraReflection, reflected, mip).rgb;
    gi.indirect.specular = environment * _ExtraReflectionIntensity * s.Occlusion;
}

#endif
