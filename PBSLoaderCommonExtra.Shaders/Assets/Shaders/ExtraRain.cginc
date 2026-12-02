#ifndef EXTRA_RAIN_INCLUDED
#define EXTRA_RAIN_INCLUDED

// Chuva dinâmica e 100% automática para Extra/Glass: usa posição e normal no espaço local do ônibus
// (_ExtraBusWorldToLocal), então funciona sem o criador configurar UV nem marcar para-brisa.

float4x4 _ExtraBusWorldToLocal;
// x = molhado acumulado (0..1), y = intensidade atual da chuva (0..1), z = velocidade normalizada, w = limpador ativo (0..1)
float4 _ExtraRainParams;
// x = relógio contínuo da chuva (s), y = fase de varredura do limpador (0..1)
float4 _ExtraRainTime;

float ExtraRainHash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

// Camada de gotas escorrendo com rastro (retorna xy = gradiente de normal da gota, z = máscara da gota + rastro).
float3 ExtraRainDrops(float2 uv, float t, float density)
{
    float2 aspect = float2(2.2, 1.0);
    float2 st = uv * aspect;
    st.y += t * 0.25;

    float2 id = floor(st);
    float2 gv = frac(st) - 0.5;

    float n = ExtraRainHash21(id);
    if (n > density) return float3(0, 0, 0);

    float localT = t + n * 6.2831853;
    float w = uv.y * 10.0;
    float x = (n - 0.5) * 0.65;
    x += (0.35 - abs(x)) * sin(3.0 * w + n * 6.0) * pow(sin(w), 4.0) * 0.45;
    float y = -sin(localT + sin(localT + sin(localT) * 0.5)) * 0.42;
    y -= (gv.x - x) * (gv.x - x);

    float2 dropPos = (gv - float2(x, y)) / aspect;
    float drop = smoothstep(0.055, 0.018, length(dropPos));

    float2 trailPos = (gv - float2(x, t * 0.25)) / aspect;
    trailPos.y = (frac(trailPos.y * 8.0) - 0.5) / 8.0;
    float trail = smoothstep(0.028, 0.008, length(trailPos));
    float fogTrail = smoothstep(-0.05, 0.05, dropPos.y);
    fogTrail *= smoothstep(0.5, y, gv.y);
    trail *= fogTrail;
    fogTrail *= smoothstep(0.05, 0.025, abs(dropPos.x));

    float2 grad = dropPos * drop * 18.0 + trailPos * trail * 10.0;
    float mask = saturate(drop + trail * 0.65 + fogTrail * 0.35);
    return float3(grad, mask);
}

// Micro-gotículas estáticas que surgem e evaporam no vidro molhado.
float3 ExtraStaticDrops(float2 uv, float t, float density)
{
    uv *= 16.0;
    float2 id = floor(uv);
    float2 gv = frac(uv) - 0.5;
    float n = ExtraRainHash21(id);
    if (n > density) return float3(0, 0, 0);

    float2 offset = (float2(frac(n * 34.5), frac(n * 71.2)) - 0.5) * 0.65;
    float2 d = gv - offset;
    float life = frac(t * 0.12 + n);
    float fade = smoothstep(0.0, 0.15, life) * smoothstep(1.0, 0.55, life);
    float radius = lerp(0.10, 0.22, frac(n * 19.3));
    float mask = smoothstep(radius, radius * 0.35, length(d)) * fade;
    return float3(d * mask * 7.0, mask);
}

void ApplyExtraGlassRain(float3 worldPos, float3 worldNormal, inout SurfaceOutputStandard o)
{
    float wetness = _ExtraRainParams.x;
    if (wetness <= 0.001) return;

    float rain = _ExtraRainParams.y;
    float speed = _ExtraRainParams.z;
    float wiper = _ExtraRainParams.w;
    float t = _ExtraRainTime.x;

    float3 busPos = mul(_ExtraBusWorldToLocal, float4(worldPos, 1.0)).xyz;
    float3 busNorm = normalize(mul((float3x3)_ExtraBusWorldToLocal, worldNormal));
    float3 absN = abs(busNorm);

    float2 rainUv;
    float flowScale = 1.0;
    float exposure = 1.0;
    float wiperMask = 0.0;

    if (absN.y >= 0.72)
    {
        // Teto / claraboias: apenas face externa (+Y) recebe gotículas estáticas (visível de fora e de dentro).
        if (busNorm.y <= 0.0) return;
        rainUv = busPos.xz;
        flowScale = 0.0;
        exposure = 1.0;
    }
    else if (absN.z >= absN.x)
    {
        // Para-brisa (face externa +Z) ou vigia traseiro (face externa -Z na traseira; ignora vidro de painel voltado ao motorista).
        rainUv = float2(busPos.x, busPos.y);
        if (busNorm.z > 0.35)
        {
            // Vento no para-brisa: parado escorre para baixo; em alta velocidade tende a subir/abrir para os lados.
            flowScale = lerp(1.0, -0.45, saturate(speed));
            exposure = 1.0 + saturate(speed) * 0.35;

            // Limpador automático no para-brisa: varre em arco quando o jogador liga os limpadores.
            if (wiper > 0.01)
            {
                float sweep = _ExtraRainTime.y;
                float u = saturate((busPos.x + 1.25) / 2.5);
                float distBehind = frac(u - sweep);
                float verticalBand = smoothstep(0.7, 1.15, busPos.y) * smoothstep(2.75, 2.25, busPos.y);
                wiperMask = wiper * verticalBand * lerp(0.92, 0.35, distBehind);
            }
        }
        else if (busNorm.z < -0.35 && busPos.z < -0.5)
        {
            exposure = 0.55;
            flowScale = 0.75;
        }
        else
        {
            return;
        }
    }
    else
    {
        // Vidros laterais: só faces voltadas para fora do ônibus; gotas escorrem inclinadas para trás (-Z) conforme a velocidade.
        if (busNorm.x * busPos.x < -0.15) return;
        float sideOffset = busNorm.x < 0.0 ? 7.3 : 0.0;
        rainUv = float2(busPos.z - busPos.y * speed * 0.45 + sideOffset, busPos.y);
        exposure = 0.9;
        flowScale = 1.0 + abs(speed) * 0.35;
    }

    float effectiveWet = saturate(wetness * exposure * (1.0 - wiperMask));
    if (effectiveWet <= 0.001) return;

    float density = saturate(0.25 + rain * 0.75) * effectiveWet;
    float3 drops = float3(0, 0, 0);
    if (abs(flowScale) > 0.05)
    {
        drops += ExtraRainDrops(rainUv * 2.1, t * flowScale, density);
        drops += ExtraRainDrops(rainUv * 3.7 + float2(3.1, 1.7), t * flowScale * 0.78, density * 0.75) * 0.65;
    }
    drops += ExtraStaticDrops(rainUv, t, saturate(effectiveWet * (0.4 + rain * 0.6))) * 0.75;

    float dropMask = saturate(drops.z);
    o.Normal = normalize(o.Normal + float3(drops.x, drops.y, 0.0) * (0.45 * effectiveWet));
    o.Smoothness = max(o.Smoothness, lerp(o.Smoothness, 0.98h, dropMask));
    float mist = effectiveWet * (1.0 - dropMask) * 0.14;
    o.Alpha = saturate(o.Alpha + mist + dropMask * 0.08);
    o.Albedo = saturate(o.Albedo + mist * 0.35);
}

#endif
