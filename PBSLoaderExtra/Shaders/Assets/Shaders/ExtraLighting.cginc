// Luz dos passes forward próprios (verniz do Paint e vidro): Fresnel, GGX do sol e reflexo da sonda. O deferred da
// Unity não desenha camadas por cima da base, por isso estes passes calculam a parte especular eles mesmos.
#ifndef EXTRA_LIGHTING_INCLUDED
#define EXTRA_LIGHTING_INCLUDED

#include "UnityCG.cginc"
#include "UnityStandardUtils.cginc"

float ExtraFresnel(float f0, float noV)
{
    return f0 + (1.0 - f0) * pow(1.0 - noV, 5.0);
}

// Brilho do sol numa camada lisa (GGX com visibilidade aproximada), já multiplicado por N·L.
float ExtraSunSpecular(float3 n, float3 v, float3 l, float roughness)
{
    float3 h = normalize(l + v);
    float noH = saturate(dot(n, h)), noL = saturate(dot(n, l));
    float a = max(roughness * roughness, 0.002);
    float a2 = a * a;
    float d = noH * noH * (a2 - 1.0) + 1.0;
    return a2 / (UNITY_PI * d * d) * 0.25 * noL;
}

// Reflexo da sonda que o renderer usa (a do Extra chega por anchorOverride), com projeção em caixa quando ela tem
// caixa e o borrado pela rugosidade.
float3 ExtraEnvironment(float3 r, float3 worldPos, float roughness)
{
    float3 dir = r;
#if UNITY_SPECCUBE_BOX_PROJECTION
    dir = BoxProjectedCubemapDirection(r, worldPos, unity_SpecCube0_ProbePosition, unity_SpecCube0_BoxMin, unity_SpecCube0_BoxMax);
#endif
    float mip = roughness * (1.7 - 0.7 * roughness) * UNITY_SPECCUBE_LOD_STEPS;
    return DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, dir, mip), unity_SpecCube0_HDR);
}

// Hash 2D -> 3D para os flocos e as gotas (sem textura de ruído no bundle).
float3 ExtraHash3(float2 p)
{
    float3 q = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yxz + 33.33);
    return frac((q.xxy + q.yxx) * q.zyx);
}

#endif
