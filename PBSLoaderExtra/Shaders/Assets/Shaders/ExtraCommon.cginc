// Partes comuns dos shaders da Fase Extra (Standard e Paint): propriedades do material base, normal com detalhe,
// antisserrilhado especular e vista de depuração.
#ifndef EXTRA_COMMON_INCLUDED
#define EXTRA_COMMON_INCLUDED

#include "UnityCG.cginc"
#include "UnityPBSLighting.cginc"

sampler2D _BaseMap;
sampler2D _OrmMap;
sampler2D _NormalMap;
sampler2D _DetailNormalMap;
sampler2D _EmissionMap;
float4 _BaseColor;
float4 _EmissionColor;
float _Metallic;
float _Roughness;
float _OcclusionStrength;
float _NormalScale;
float _DetailNormalScale;
float _DetailTiling;
float _Cutoff;
float _SpecularAA;
// Global gravado pelo runtime com SetGlobalInt/SetGlobalFloat: no built-in os dois viram float.
float _ExtraDebugView;

// Normal em espaço tangente. glTF e Unity usam o verde para cima; mapa assado em DirectX (_NORMAL_DX) vem invertido.
float3 ExtraSurfaceNormal(float2 uv)
{
    float3 n = float3(0, 0, 1);
#if defined(_NORMALMAP)
    n = UnpackNormalWithScale(tex2D(_NormalMap, uv), _NormalScale);
    #if defined(_NORMAL_DX)
    n.y = -n.y;
    #endif
#endif
#if defined(_DETAIL)
    float3 detail = UnpackNormalWithScale(tex2D(_DetailNormalMap, uv * _DetailTiling), _DetailNormalScale);
    n = BlendNormals(n, detail);
#endif
    return n;
}

// Serrilhado especular: a rugosidade sobe com a variação do normal na tela (Tokuyoshi e Kaplanyan 2019), que faz o
// papel do Toksvig sem precisar ler o comprimento do normal nos mips. Normal fino e brilhante deixava faíscas.
float ExtraSpecularAA(float perceptualRoughness, float3 worldNormal)
{
    float3 dx = ddx(worldNormal), dy = ddy(worldNormal);
    float variance = 0.25 * (dot(dx, dx) + dot(dy, dy));
    float alpha = perceptualRoughness * perceptualRoughness;
    float alpha2 = saturate(alpha * alpha + min(2.0 * variance, 0.18));
    float filtered = sqrt(sqrt(alpha2));
    return lerp(perceptualRoughness, filtered, saturate(_SpecularAA));
}

// Vista de depuração (_ExtraDebugView): 1 albedo, 2 rugosidade, 3 metal, 4 normal, 5 fora da faixa. O valor sai pelo
// emissivo com a luz zerada, então a vista não depende da hora nem das luzes. A rugosidade é a do material (G do ORM
// × _Roughness), antes do antisserrilhado, e rugosidade e metal saem como cinza que lê o valor na tela (0,5 = 128):
// a rugosidade filtrada e escrita como linear deixava a lataria toda branca na vista 2 (E1b).
void ExtraDebugView(inout SurfaceOutputStandard o, float roughness, float3 worldNormal)
{
    int view = (int)round(_ExtraDebugView);
    if (view <= 0) return;
    float3 shown;
    if (view == 1) shown = o.Albedo;
    else if (view == 2) shown = GammaToLinearSpace(saturate(roughness).xxx);
    else if (view == 3) shown = GammaToLinearSpace(saturate(o.Metallic).xxx);
    else if (view == 4) shown = GammaToLinearSpace(normalize(worldNormal) * 0.5 + 0.5);
    else
    {
        // Faixas da DESENHO 7.9: dielétrico com albedo fora de ~30–240 sRGB, metal com albedo escuro, rugosidade 0.
        float lum = Luminance(LinearToGammaSpace(o.Albedo)) * 255.0;
        shown = o.Albedo * 0.25;
        if (o.Metallic < 0.5 && (lum < 30.0 || lum > 240.0)) shown = float3(1, 0, 1);
        else if (o.Metallic >= 0.5 && lum < 128.0) shown = float3(1, 0, 0);
        else if (roughness < 0.02) shown = float3(1, 1, 0);
    }
    o.Albedo = 0;
    o.Metallic = 0;
    o.Smoothness = 0;
    o.Occlusion = 1;
    o.Emission = shown;
}

#endif
