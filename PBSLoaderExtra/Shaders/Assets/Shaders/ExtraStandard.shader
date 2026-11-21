// Material PBR base da Fase Extra (contrato-materiais). Metallic-roughness do glTF: ORM lido direto (R oclusão,
// G rugosidade, B metal), sem reempacotar para o layout do Standard. Shader de superfície com o modelo Standard da
// Unity: o passe deferred escreve o G-buffer no layout padrão e a luz vem do deferred do jogo; o difuso usa o
// SH da sonda do Extra (_ExtraSH, ver ExtraAmbient.cginc) ou, sem ela, o caminho padrão (unity_SHAr..unity_SHC).
// Variantes com multi_compile_local: o bundle não leva materiais, e com shader_feature o build cortaria as variantes
// que o runtime liga por keyword.
Shader "Extra/Standard"
{
    Properties
    {
        _BaseColor ("Cor base", Color) = (1, 1, 1, 1)
        _BaseMap ("Cor base (sRGB)", 2D) = "white" {}
        _OrmMap ("ORM (linear: R oclusão, G rugosidade, B metal)", 2D) = "white" {}
        _Metallic ("Metal (fator)", Range(0, 1)) = 1
        _Roughness ("Rugosidade (fator)", Range(0, 1)) = 1
        _OcclusionStrength ("Força da oclusão", Range(0, 1)) = 1
        _NormalMap ("Normal (linear)", 2D) = "bump" {}
        _NormalScale ("Força do normal", Float) = 1
        _DetailNormalMap ("Normal de detalhe", 2D) = "bump" {}
        _DetailNormalScale ("Força do detalhe", Float) = 1
        _DetailTiling ("Repetição do detalhe", Float) = 8
        [HDR] _EmissionColor ("Emissivo (unidade do jogo)", Color) = (0, 0, 0, 1)
        _EmissionMap ("Emissivo (sRGB)", 2D) = "white" {}
        _AlphaMode ("Alfa: 0 opaco, 1 máscara, 2 mistura", Float) = 0
        _Cutoff ("Corte da máscara", Range(0, 1)) = 0.5
        _SpecularAA ("Antisserrilhado especular (0/1)", Float) = 1
        [HideInInspector] _SrcBlend ("", Float) = 1
        [HideInInspector] _DstBlend ("", Float) = 0
        [HideInInspector] _ZWrite ("", Float) = 1
        [HideInInspector] _ExtraSH ("SH da sonda (7x1, por renderer)", 2D) = "black" {}
        [HideInInspector] _ExtraUseSHTex ("Usar _ExtraSH (0/1)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "PerformanceChecks" = "False" }
        Blend [_SrcBlend] [_DstBlend]
        ZWrite [_ZWrite]

        CGPROGRAM
        #pragma surface surf ExtraStandard fullforwardshadows addshadow keepalpha
        #pragma target 3.5
        #pragma multi_compile_local __ _NORMALMAP
        #pragma multi_compile_local __ _NORMAL_DX
        #pragma multi_compile_local __ _DETAIL
        #pragma multi_compile_local __ _EMISSION
        #pragma multi_compile_local __ _ALPHATEST_ON _ALPHABLEND_ON

        #include "ExtraCommon.cginc"
        #include "ExtraAmbient.cginc"

        struct Input
        {
            float2 uv_BaseMap;
            float3 worldNormal;
            INTERNAL_DATA
        };

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float2 uv = IN.uv_BaseMap;
            float4 base = tex2D(_BaseMap, uv) * _BaseColor;
            float3 orm = tex2D(_OrmMap, uv).rgb;

            o.Alpha = base.a;
        #if defined(_ALPHATEST_ON)
            clip(o.Alpha - _Cutoff);
        #endif

            o.Normal = ExtraSurfaceNormal(uv);
            float3 worldNormal = WorldNormalVector(IN, o.Normal);

            float materialRoughness = orm.g * _Roughness;
            float roughness = ExtraSpecularAA(materialRoughness, worldNormal);
            o.Albedo = base.rgb;
            o.Metallic = orm.b * _Metallic;
            o.Smoothness = 1.0 - roughness;
            o.Occlusion = lerp(1.0, orm.r, _OcclusionStrength);
        #if defined(_EMISSION)
            o.Emission = tex2D(_EmissionMap, uv).rgb * _EmissionColor.rgb;
        #endif

            ExtraDebugView(o, materialRoughness, worldNormal);
        }
        ENDCG
    }
    FallBack Off
}
