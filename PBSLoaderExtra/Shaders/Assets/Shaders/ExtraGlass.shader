// Vidro da Fase Extra (contrato-materiais): lâmina fina transparente, só forward.
//  - Passe TINT: o fundo é multiplicado pela transmissão tingida (_BaseColor × _Transmission), menos o que o Fresnel
//    reflete e o que a sujeira cobre. Tinta por canal e reflexo somado não cabem numa mistura só do built-in, por isso
//    são dois passes.
//  - Passe REFLECT: soma o reflexo da sonda (Fresnel de duas faces, F0 0,04), o brilho do sol, a sujeira iluminada e as
//    gotas da chuva (_RainAmount), que espalham o reflexo em pontos.
Shader "Extra/Glass"
{
    Properties
    {
        _BaseColor ("Tinta", Color) = (1, 1, 1, 1)
        _Transmission ("Transmissão", Range(0, 1)) = 0.85
        _Roughness ("Rugosidade", Range(0, 1)) = 0.02
        _DirtMap ("Sujeira (RGB cor, A máscara)", 2D) = "black" {}
        _DirtAmount ("Força da sujeira", Range(0, 1)) = 0
        _RainAmount ("Chuva", Range(0, 1)) = 0
    }

    CGINCLUDE
    #include "UnityCG.cginc"
    #include "AutoLight.cginc"
    #include "Lighting.cginc"
    #include "ExtraLighting.cginc"

    float4 _BaseColor;
    float _Transmission, _Roughness, _DirtAmount, _RainAmount, _ExtraDebugView;
    sampler2D _DirtMap;
    float4 _DirtMap_ST;

    struct v2f
    {
        float4 pos : SV_POSITION;
        float3 world : TEXCOORD0;
        float3 normal : TEXCOORD1;
        float2 uv : TEXCOORD2;
        SHADOW_COORDS(3)
    };

    v2f vert(appdata_base v)
    {
        v2f o;
        o.pos = UnityObjectToClipPos(v.vertex);
        o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
        o.normal = UnityObjectToWorldNormal(v.normal);
        o.uv = TRANSFORM_TEX(v.texcoord.xy, _DirtMap);
        TRANSFER_SHADOW(o);
        return o;
    }

    // Normal voltado para a câmera (vidro visto dos dois lados) e Fresnel das duas faces da lâmina.
    void GlassFrame(v2f i, float facing, out float3 n, out float3 v, out float reflectance)
    {
        n = normalize(i.normal) * (facing > 0 ? 1.0 : -1.0);
        v = normalize(_WorldSpaceCameraPos - i.world);
        if (dot(n, v) < 0.0) n = -n;
        float f = ExtraFresnel(0.04, saturate(dot(n, v)));
        reflectance = 2.0 * f / (1.0 + f);
    }

    float DirtMask(v2f i, out float3 dirtColor)
    {
        float4 dirt = tex2D(_DirtMap, i.uv);
        dirtColor = dirt.rgb;
        return saturate(dirt.a * _DirtAmount);
    }

    // Gotas: pontos de uma grade com raio aleatório; dentro da gota o normal entorta e o reflexo espalha.
    float RainDrop(float2 uv, out float2 tilt)
    {
        float2 cell = uv * 40.0;
        float3 rnd = ExtraHash3(floor(cell));
        float2 offset = frac(cell) - (0.25 + 0.5 * rnd.xy);
        float radius = 0.08 + 0.18 * rnd.z;
        float drop = saturate(1.0 - length(offset) / radius) * step(1.0 - _RainAmount, rnd.z);
        tilt = offset / max(radius, 1e-3) * drop;
        return drop;
    }
    ENDCG

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Cull Off
        ZWrite Off

        Pass
        {
            Name "TINT"
            Tags { "LightMode" = "ForwardBase" }
            Blend Zero SrcColor

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragTint
            #pragma target 3.5
            #pragma multi_compile_fwdbase

            float4 fragTint(v2f i, fixed facing : VFACE) : SV_Target
            {
                if (_ExtraDebugView > 0.5) return float4(0, 0, 0, 1);
                float3 n, v; float reflectance;
                GlassFrame(i, facing, n, v, reflectance);
                float3 dirtColor;
                float dirt = DirtMask(i, dirtColor);
                float3 transmit = _BaseColor.rgb * _Transmission * (1.0 - reflectance) * (1.0 - dirt);
                return float4(transmit, 1);
            }
            ENDCG
        }

        Pass
        {
            Name "REFLECT"
            Tags { "LightMode" = "ForwardBase" }
            Blend One One

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragReflect
            #pragma target 3.5
            #pragma multi_compile_fwdbase

            float4 fragReflect(v2f i, fixed facing : VFACE) : SV_Target
            {
                float3 n, v; float reflectance;
                GlassFrame(i, facing, n, v, reflectance);
                // Vista de depuração: o vidro mostra a rugosidade (2) ou fica preto nas outras.
                if (_ExtraDebugView > 0.5)
                    return float4((int)round(_ExtraDebugView) == 2 ? GammaToLinearSpace(_Roughness.xxx) : 0, 1);

                float2 tilt;
                float drop = _RainAmount > 0.0 ? RainDrop(i.uv, tilt) : 0.0;
                float3 rn = normalize(n + (_RainAmount > 0.0 ? float3(tilt.x, tilt.y, 0) * 0.6 : 0));
                float roughness = lerp(_Roughness, 0.35, drop);

                float3 r = reflect(-v, rn);
                float3 env = ExtraEnvironment(r, i.world, roughness);
                float3 l = normalize(_WorldSpaceLightPos0.xyz);
                float3 sun = _LightColor0.rgb * ExtraSunSpecular(rn, v, l, roughness) * SHADOW_ATTENUATION(i);

                float3 dirtColor;
                float dirt = DirtMask(i, dirtColor);
                float3 dirtLit = dirtColor * (_LightColor0.rgb * saturate(dot(n, l)) * SHADOW_ATTENUATION(i) + ShadeSH9(float4(n, 1)));
                float3 color = (env + sun) * reflectance * (1.0 - dirt) + dirtLit * dirt;
                return float4(color, 1);
            }
            ENDCG
        }
    }
    FallBack Off
}
