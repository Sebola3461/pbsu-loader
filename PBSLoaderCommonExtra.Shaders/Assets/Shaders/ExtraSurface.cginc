#ifndef EXTRA_SURFACE_INCLUDED
#define EXTRA_SURFACE_INCLUDED

// Leitura comum dos parâmetros de metal e rugosidade do glTF, com os nomes de propriedade do Piglet.

fixed4 _baseColorFactor;
sampler2D _baseColorTexture;
half _metallicFactor;
half _roughnessFactor;
sampler2D _metallicRoughnessTexture;
sampler2D _normalTexture;
half _normalScale;
sampler2D _occlusionTexture;
half _occlusionStrength;
half4 _emissiveFactor;
sampler2D _emissiveTexture;
half _emissiveStrength;

void ExtraSurfaceCore(float2 uv, float rawFacing, inout SurfaceOutputStandard o)
{
    fixed4 color = ExtraSampleSrgb(_baseColorTexture, uv) * _baseColorFactor;
    half4 metalRough = tex2D(_metallicRoughnessTexture, uv);
    o.Albedo = color.rgb;
    o.Metallic = metalRough.b * _metallicFactor;
    o.Smoothness = 1 - metalRough.g * _roughnessFactor;
    o.Occlusion = lerp(1, tex2D(_occlusionTexture, uv).r, _occlusionStrength);
    float facing = rawFacing;
#if UNITY_VFACE_AFFECTED_BY_PROJECTION
    // Renderizando para textura no Direct3D a projeção vem invertida, e o sinal do VFACE junto.
    facing *= _ProjectionParams.x;
#endif
    o.Normal = ExtraUnpackGltfNormal(tex2D(_normalTexture, uv), _normalScale, facing);
    half3 rawEmission = ExtraSampleSrgb(_emissiveTexture, uv).rgb * _emissiveFactor.rgb * _emissiveStrength;
    half maxEmission = max(rawEmission.r, max(rawEmission.g, rawEmission.b));
    o.Emission = rawEmission / max(1.0h, maxEmission);
    half emissiveMask = saturate(maxEmission);
    o.Albedo *= 1.0h - emissiveMask;
    o.Smoothness *= 1.0h - emissiveMask;
    o.Alpha = color.a;
}

#ifndef EXTRA_CUSTOM_INPUT
struct Input
{
    float2 uv_baseColorTexture;
    float facing : VFACE;
};

void ExtraSurface(Input IN, inout SurfaceOutputStandard o)
{
    ExtraSurfaceCore(IN.uv_baseColorTexture, IN.facing, o);
}
#endif

#endif
