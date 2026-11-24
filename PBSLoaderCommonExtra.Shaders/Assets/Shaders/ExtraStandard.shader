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
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        CGPROGRAM
        #pragma surface surf ExtraStandard fullforwardshadows addshadow exclude_path:deferred exclude_path:prepass
        #pragma target 3.5
        #include "ExtraLighting.cginc"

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

        struct Input { float2 uv_baseColorTexture; };

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float2 uv = IN.uv_baseColorTexture;
            fixed4 color = ExtraSampleSrgb(_baseColorTexture, uv) * _baseColorFactor;
            half4 metalRough = tex2D(_metallicRoughnessTexture, uv);
            o.Albedo = color.rgb;
            o.Metallic = metalRough.b * _metallicFactor;
            o.Smoothness = 1 - metalRough.g * _roughnessFactor;
            o.Occlusion = lerp(1, tex2D(_occlusionTexture, uv).r, _occlusionStrength);
            o.Normal = ExtraUnpackGltfNormal(tex2D(_normalTexture, uv), _normalScale);
            o.Emission = ExtraSampleSrgb(_emissiveTexture, uv).rgb * _emissiveFactor.rgb * _emissiveStrength;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
