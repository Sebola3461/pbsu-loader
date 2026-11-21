// Verniz da pintura da Fase Extra: segundo lobo especular liso (F0 0,04) por cima da base já iluminada, que atenua a
// base pelo Fresnel. cor = verniz + fundo × (1 − F). Material a mais sobre a malha do Extra/Paint: no deferred, o passe
// forward dentro do próprio Paint não seria desenhado. Shader só forward, então a Unity o desenha depois da luz deferred.
Shader "Extra/PaintCoat"
{
    Properties
    {
        _CoatStrength ("Força do verniz", Range(0, 1)) = 1
        _CoatRoughness ("Rugosidade do verniz", Range(0, 1)) = 0.05
    }

    SubShader
    {
        Tags { "Queue" = "Geometry+10" "RenderType" = "Opaque" "IgnoreProjector" = "True" }

        Pass
        {
            Name "COAT"
            Tags { "LightMode" = "ForwardBase" }
            Blend One SrcAlpha
            ZWrite Off
            ZTest LEqual

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile_fwdbase
            #include "UnityCG.cginc"
            #include "AutoLight.cginc"
            #include "Lighting.cginc"
            #include "ExtraLighting.cginc"

            float _CoatStrength, _CoatRoughness, _ExtraDebugView;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                SHADOW_COORDS(2)
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                TRANSFER_SHADOW(o);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                // Sem verniz ou na vista de depuração, o passe deixa o fundo como está.
                if (_CoatStrength <= 0.0 || _ExtraDebugView > 0.5) return float4(0, 0, 0, 1);
                float3 n = normalize(i.normal);
                float3 v = normalize(_WorldSpaceCameraPos - i.world);
                float noV = saturate(dot(n, v));
                float f = ExtraFresnel(0.04, noV) * _CoatStrength;
                float3 r = reflect(-v, n);
                float3 env = ExtraEnvironment(r, i.world, _CoatRoughness);
                float3 l = normalize(_WorldSpaceLightPos0.xyz);
                float3 sun = _LightColor0.rgb * ExtraSunSpecular(n, v, l, _CoatRoughness) * SHADOW_ATTENUATION(i);
                return float4((env + sun) * f, 1.0 - f);
            }
            ENDCG
        }
    }
    FallBack Off
}
