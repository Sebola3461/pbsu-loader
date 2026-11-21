// Difuso de ambiente dos shaders Extra/Standard e Extra/Paint (contrato-materiais, 2026-11-20 b). Com
// _ExtraUseSHTex = 1, os harmônicos esféricos vêm da textura 7x1 que o Extra/SHProject grava na GPU (_ExtraSH, por
// MaterialPropertyBlock). Com 0, fica o caminho padrão da Unity (unity_SHAr..unity_SHC).
// Uso: #pragma surface surf ExtraStandard. O modelo é o Standard; só o difuso indireto muda.
#ifndef EXTRA_AMBIENT_INCLUDED
#define EXTRA_AMBIENT_INCLUDED

#include "UnityPBSLighting.cginc"

sampler2D _ExtraSH;
float _ExtraUseSHTex;

float4 ExtraShTexel(int index)
{
    return tex2Dlod(_ExtraSH, float4((index + 0.5) / 7.0, 0.5, 0, 0));
}

// Mesma conta do ShadeSH9, com os vetores lidos da textura (texels 0..6 = SHAr, SHAg, SHAb, SHBr, SHBg, SHBb, SHC).
float3 ExtraShadeShTexture(float3 normal)
{
    float4 n = float4(normal, 1.0);
    float3 l01 = float3(dot(ExtraShTexel(0), n), dot(ExtraShTexel(1), n), dot(ExtraShTexel(2), n));
    float4 b = n.xyzz * n.yzzx;
    float3 l2 = float3(dot(ExtraShTexel(3), b), dot(ExtraShTexel(4), b), dot(ExtraShTexel(5), b));
    l2 += ExtraShTexel(6).rgb * (n.x * n.x - n.y * n.y);
    float3 sh = max(0.0, l01 + l2);
#ifdef UNITY_COLORSPACE_GAMMA
    sh = LinearToGammaSpace(sh);
#endif
    return sh;
}

inline half4 LightingExtraStandard(SurfaceOutputStandard s, float3 viewDir, UnityGI gi)
{
    return LightingStandard(s, viewDir, gi);
}

inline half4 LightingExtraStandard_Deferred(SurfaceOutputStandard s, float3 viewDir, UnityGI gi,
                                             out half4 outGBuffer0, out half4 outGBuffer1, out half4 outGBuffer2)
{
    return LightingStandard_Deferred(s, viewDir, gi, outGBuffer0, outGBuffer1, outGBuffer2);
}

// Aqui o s.Normal já está no mundo. Os renderers do Extra são dinâmicos (sem lightmap), então o difuso padrão é só
// SH; trocar pelo da textura não perde nada.
inline void LightingExtraStandard_GI(SurfaceOutputStandard s, UnityGIInput data, inout UnityGI gi)
{
    LightingStandard_GI(s, data, gi);
    if (_ExtraUseSHTex > 0.5)
        gi.indirect.diffuse = ExtraShadeShTexture(normalize(s.Normal)) * s.Occlusion;
}

#endif
