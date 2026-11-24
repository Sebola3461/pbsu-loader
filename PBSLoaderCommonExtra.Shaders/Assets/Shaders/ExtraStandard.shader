// Material padrão do ônibus Extra: metal e rugosidade do glTF. Usa os nomes de propriedade do Piglet, então trocar o
// shader de um material importado mantém cores, fatores e texturas. Só forward: o reflexo vem do mapa do próprio
// ônibus (_ExtraReflection), não das sondas do deferred, que mudariam o cenário em volta.
Shader "Extra/Standard"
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
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Faces", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Cull [_Cull]
        CGPROGRAM
        #pragma surface ExtraSurface ExtraStandard fullforwardshadows addshadow exclude_path:deferred exclude_path:prepass
        #pragma target 3.5
        #include "ExtraLighting.cginc"
        #include "ExtraSurface.cginc"
        ENDCG
    }
    FallBack "Diffuse"
}
