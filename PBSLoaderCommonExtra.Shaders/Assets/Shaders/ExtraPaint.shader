// Pintura com verniz (KHR_materials_clearcoat do glTF): a base de metal e rugosidade do Extra/Standard com uma camada
// brilhante por cima, que reflete o mapa do ônibus com a rugosidade dela.
Shader "Extra/Paint"
{
    Properties
    {
        _baseColorFactor ("Cor base", Color) = (1, 1, 1, 1)
        _baseColorTexture ("Textura de cor", 2D) = "white" {}
        _metallicFactor ("Metal", Range(0, 1)) = 1
        _roughnessFactor ("Rugosidade", Range(0, 1)) = 1
        _metallicRoughnessTexture ("Metal (B) e rugosidade (G)", 2D) = "white" {}
        _normalTexture ("Normal", 2D) = "bump" {}
        _normalScale ("Força da normal", Float) = 1
        _occlusionTexture ("Oclusão (R)", 2D) = "white" {}
        _occlusionStrength ("Força da oclusão", Range(0, 1)) = 1
        [HDR] _emissiveFactor ("Emissão", Color) = (0, 0, 0, 1)
        _emissiveTexture ("Textura de emissão", 2D) = "white" {}
        _emissiveStrength ("Intensidade da emissão", Float) = 1
        _clearcoat ("Verniz", Range(0, 1)) = 1
        _clearcoatRoughness ("Rugosidade do verniz", Range(0, 1)) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Faces", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Cull [_Cull]
        CGPROGRAM
        #pragma surface ExtraSurface ExtraPaint fullforwardshadows addshadow exclude_path:deferred exclude_path:prepass
        #pragma target 3.5
        #include "ExtraLighting.cginc"
        #include "ExtraSurface.cginc"
        ENDCG
    }
    FallBack "Diffuse"
}
