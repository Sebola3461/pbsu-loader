// Luz atmosférica / volumétrica automática do Extra (feixe cônico para Spot e halo/névoa esférica para Ponto).
// Aditivo suave com Fresnel por face (Cull Off + ZTest LEqual): funciona de fora ou de dentro do volume,
// respeita oclusão de paredes/bancos pelo Z-buffer e não depende de _CameraDepthTexture.
Shader "Extra/VolumetricLight"
{
    Properties
    {
        _Color ("Cor", Color) = (1, 0.92, 0.78, 1)
        _Intensity ("Intensidade atmosférica", Float) = 0.25
        _Mode ("Modo (0 = Halo ponto, 1 = Feixe spot)", Float) = 0
        _Fresnel ("Suavidade da borda", Float) = 2.2
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+50" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha One
        ZWrite Off
        ZTest LEqual
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            float4 _Color;
            float _Intensity;
            float _Mode;
            float _Fresnel;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float2 uv : TEXCOORD2;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 toCam = _WorldSpaceCameraPos.xyz - i.worldPos;
                float camDist = length(toCam);
                float3 viewDir = camDist > 1e-4 ? toCam / camDist : float3(0, 0, 1);
                float3 n = normalize(i.worldNormal);
                float ndotv = abs(dot(n, viewDir));

                // Suavidade perto da câmera para não estourar a visão quando o jogador atravessa o feixe.
                float nearFade = saturate((camDist - 0.10) / 0.45);

                float atten;
                if (_Mode > 0.5)
                {
                    // Feixe cônico (Spot): uv.y vai de 0 (lente) até 1 (ponta do alcance).
                    float z = saturate(i.uv.y);
                    float startFade = smoothstep(0.0, 0.04, z);
                    float endFade = pow(1.0 - z, 2.0);
                    float edge = pow(ndotv, max(1.0, _Fresnel));
                    atten = 0.5 * startFade * endFade * edge * nearFade;
                }
                else
                {
                    // Halo/névoa esférica (Ponto ou brilho na lente do Spot).
                    float core = pow(ndotv, max(2.0, _Fresnel * 2.4));
                    float mist = pow(ndotv, max(1.0, _Fresnel)) * 0.35;
                    atten = 0.5 * (core + mist) * nearFade;
                }

                float alpha = saturate(atten * _Intensity);
                return float4(_Color.rgb, alpha);
            }
            ENDCG
        }
    }
}
