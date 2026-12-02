// Vidro (alphaMode BLEND do glTF): alfa pré-multiplicado, então a cor do vidro some com o alfa mas o reflexo do mapa
// do ônibus aparece inteiro, como num vidro de verdade.
Shader "Extra/Glass"
{
    Properties
    {
        _baseColorFactor ("Cor base", Color) = (1, 1, 1, 0.3)
        _baseColorTexture ("Textura de cor", 2D) = "white" {}
        _metallicFactor ("Metal", Range(0, 1)) = 0
        _roughnessFactor ("Rugosidade", Range(0, 1)) = 0
        _metallicRoughnessTexture ("Metal (B) e rugosidade (G)", 2D) = "white" {}
        _normalTexture ("Normal", 2D) = "bump" {}
        _normalScale ("Força da normal", Float) = 1
        _occlusionTexture ("Oclusão (R)", 2D) = "white" {}
        _occlusionStrength ("Força da oclusão", Range(0, 1)) = 1
        [HDR] _emissiveFactor ("Emissão", Color) = (0, 0, 0, 1)
        _emissiveTexture ("Textura de emissão", 2D) = "white" {}
        _emissiveStrength ("Intensidade da emissão", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Faces", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "IgnoreProjector" = "True" }
        Cull [_Cull]
        ZWrite Off
        CGPROGRAM
        #pragma surface ExtraGlassSurface ExtraStandard alpha:premul exclude_path:deferred exclude_path:prepass
        #pragma target 3.5
        #define EXTRA_CUSTOM_INPUT
        #include "ExtraLighting.cginc"
        #include "ExtraSurface.cginc"
        #include "ExtraRain.cginc"

        struct Input
        {
            float2 uv_baseColorTexture;
            float facing : VFACE;
            float3 worldPos;
            float3 worldNormal;
            INTERNAL_DATA
        };

        void ExtraGlassSurface(Input IN, inout SurfaceOutputStandard o)
        {
            ExtraSurfaceCore(IN.uv_baseColorTexture, IN.facing, o);
            float3 wn = WorldNormalVector(IN, float3(0, 0, 1));
            ApplyExtraGlassRain(IN.worldPos, wn, o);
        }
        ENDCG
    }
    FallBack "Transparent/Diffuse"
}
