// Pintura da Fase Extra (contrato-materiais): o material base do Extra/Standard com camadas de decal por máscara e
// flocos no lobo de base. O verniz não cabe no G-buffer (DESENHO 7.8) e, no deferred, um objeto com passe Deferred não
// desenha os passes forward do mesmo shader: ele fica no Extra/PaintCoat, um segundo material sobre a mesma malha.
// _CoatStrength e _CoatRoughness ficam aqui também, para o runtime ler o material da pintura e montar o do verniz.
Shader "Extra/Paint"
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
        _CoatStrength ("Força do verniz", Range(0, 1)) = 0
        _CoatRoughness ("Rugosidade do verniz", Range(0, 1)) = 0.05
        _FlakeAmount ("Flocos", Range(0, 1)) = 0
        _FlakeScale ("Flocos por unidade de UV", Float) = 2000
        _LayerMap0 ("Camada 0 (RGB cor, A máscara)", 2D) = "black" {}
        _LayerMap1 ("Camada 1 (RGB cor, A máscara)", 2D) = "black" {}
        _LayerMap2 ("Camada 2 (RGB cor, A máscara)", 2D) = "black" {}
        _LayerMap3 ("Camada 3 (RGB cor, A máscara)", 2D) = "black" {}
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
        #include "ExtraLighting.cginc"

        sampler2D _LayerMap0, _LayerMap1, _LayerMap2, _LayerMap3;
        float _FlakeAmount, _FlakeScale;

        struct Input
        {
            float2 uv_BaseMap;
            float3 worldNormal;
            INTERNAL_DATA
        };

        // Decal por máscara, na ordem 0 -> 3 (a última fica por cima). Textura ausente é preta com alfa 0: não muda nada.
        float3 ApplyLayers(float3 color, float2 uv)
        {
            float4 l0 = tex2D(_LayerMap0, uv), l1 = tex2D(_LayerMap1, uv), l2 = tex2D(_LayerMap2, uv), l3 = tex2D(_LayerMap3, uv);
            color = lerp(color, l0.rgb, l0.a);
            color = lerp(color, l1.rgb, l1.a);
            color = lerp(color, l2.rgb, l2.a);
            return lerp(color, l3.rgb, l3.a);
        }

        // Flocos metálicos: cada célula da grade de UV inclina o normal da base para um lado. Some quando a célula fica
        // menor que o pixel, senão a pintura vira chiado à distância.
        float3 ApplyFlakes(float3 n, float2 uv)
        {
            float2 cell = uv * _FlakeScale;
            float fade = saturate(1.0 - 2.0 * length(fwidth(cell)));
            float3 rnd = ExtraHash3(floor(cell)) * 2.0 - 1.0;
            return normalize(n + float3(rnd.xy, 0) * (_FlakeAmount * fade));
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float2 uv = IN.uv_BaseMap;
            float4 base = tex2D(_BaseMap, uv) * _BaseColor;
            float3 orm = tex2D(_OrmMap, uv).rgb;

            o.Alpha = base.a;
        #if defined(_ALPHATEST_ON)
            clip(o.Alpha - _Cutoff);
        #endif

            // O antisserrilhado lê o normal sem os flocos: o ruído proposital deles subia a rugosidade da lataria inteira.
            float3 baseNormal = ExtraSurfaceNormal(uv);
            o.Normal = ApplyFlakes(baseNormal, uv);
            float3 worldNormal = WorldNormalVector(IN, baseNormal);

            float materialRoughness = orm.g * _Roughness;
            float roughness = ExtraSpecularAA(materialRoughness, worldNormal);
            o.Albedo = ApplyLayers(base.rgb, uv);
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
