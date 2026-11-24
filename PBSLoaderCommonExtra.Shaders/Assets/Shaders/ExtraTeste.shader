// Shader de prova do pipeline (E1b, passo 1): sai quando o shader padrão do Extra entrar.
Shader "Extra/Teste"
{
    Properties
    {
        _Color ("Cor", Color) = (0.6, 0.1, 0.8, 1)
        _Glossiness ("Lisura", Range(0, 1)) = 0.7
        _Metallic ("Metal", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows exclude_path:deferred
        #pragma target 3.0

        fixed4 _Color;
        half _Glossiness;
        half _Metallic;

        struct Input { float2 uv_MainTex; };

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            o.Albedo = _Color.rgb;
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
