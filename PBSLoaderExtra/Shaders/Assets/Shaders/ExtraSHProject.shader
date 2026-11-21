// Projeção do cubemap da sonda em harmônicos esféricos L2, na GPU (contrato-materiais, 2026-11-20 b). O Extra chama
// Graphics.Blit(cubemap, RT 7x1 RGBAFloat, material): cada texel sai com um vetor no layout do ShadeSH9 (0..6 =
// unity_SHAr, SHAg, SHAb, SHBr, SHBg, SHBb, SHC), já convolvido com o cosseno. O jogo não tem AsyncGPUReadback, e ler
// o cubemap na CPU custava 7 a 11 ms por sonda.
// A conta é a do ShProjection.cs do runtime (mesma grade, pesos e normalização), para os dois caminhos darem o mesmo SH.
Shader "Extra/SHProject"
{
    Properties
    {
        _MainTex ("Cubemap da sonda", Cube) = "" {}
    }

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            UNITY_DECLARE_TEXCUBE(_MainTex);
            float4 _MainTex_TexelSize;

            // 16x16 amostras por face, lidas no mip de 16 px: a mesma resolução do caminho da CPU.
            #define GRID 16

            float3 FaceDirection(int face, float u, float v)
            {
                if (face == 0) return float3(1, -v, -u);
                if (face == 1) return float3(-1, -v, u);
                if (face == 2) return float3(u, 1, v);
                if (face == 3) return float3(u, -1, -v);
                if (face == 4) return float3(u, -v, 1);
                return float3(-u, -v, -1);
            }

            float SourceMip()
            {
                // Sem o tamanho do cubemap, vale o da sonda do ônibus (128 px).
                float size = _MainTex_TexelSize.z > 0 ? _MainTex_TexelSize.z : 128.0;
                return max(0.0, log2(size / GRID));
            }

            float4 frag(v2f_img i) : SV_Target
            {
                int index = clamp((int)(i.uv.x * 7.0), 0, 6);
                float mip = SourceMip();
                float3 sh[9];
                [unroll] for (int k = 0; k < 9; k++) sh[k] = 0;
                float weightSum = 0;

                [loop] for (int face = 0; face < 6; face++)
                [loop] for (int y = 0; y < GRID; y++)
                [loop] for (int x = 0; x < GRID; x++)
                {
                    float u = (x + 0.5) / GRID * 2.0 - 1.0, v = (y + 0.5) / GRID * 2.0 - 1.0;
                    float3 d = FaceDirection(face, u, v);
                    float len = length(d);
                    d /= len;
                    // Ângulo sólido do texel projetado na esfera.
                    float w = 4.0 / (GRID * GRID) / (len * len * len);
                    weightSum += w;
                    // clamp tira NaN e infinito (no D3D, max/min devolvem o operando válido).
                    float3 l = clamp(UNITY_SAMPLE_TEXCUBE_LOD(_MainTex, d, mip).rgb, 0.0, 65504.0) * w;
                    sh[0] += l * 0.282095;
                    sh[1] += l * (0.488603 * d.y);
                    sh[2] += l * (0.488603 * d.z);
                    sh[3] += l * (0.488603 * d.x);
                    sh[4] += l * (1.092548 * d.x * d.y);
                    sh[5] += l * (1.092548 * d.y * d.z);
                    sh[6] += l * (0.315392 * (3.0 * d.z * d.z - 1.0));
                    sh[7] += l * (1.092548 * d.x * d.z);
                    sh[8] += l * (0.546274 * (d.x * d.x - d.y * d.y));
                }

                // Normaliza pela soma real dos ângulos (4π na teoria) e convolve com o cosseno dividido por π
                // (A0 = 1, A1 = 2/3, A2 = 1/4), como o ShadeSH9 espera: ambiente branco uniforme dá 1.
                float norm = 4.0 * UNITY_PI / weightSum;
                float3 c0 = sh[0] * norm;
                float3 c1 = sh[1] * norm * (2.0 / 3.0), c2 = sh[2] * norm * (2.0 / 3.0), c3 = sh[3] * norm * (2.0 / 3.0);
                float3 c4 = sh[4] * norm * 0.25, c5 = sh[5] * norm * 0.25, c6 = sh[6] * norm * 0.25;
                float3 c7 = sh[7] * norm * 0.25, c8 = sh[8] * norm * 0.25;

                if (index < 3)
                {
                    // SHA = (x, y, z, constante) do canal index.
                    return float4(c3[index] * 0.488603, c1[index] * 0.488603, c2[index] * 0.488603,
                                  c0[index] * 0.282095 - c6[index] * 0.315392);
                }
                if (index < 6)
                {
                    // SHB = (xy, yz, zz, xz) do canal index - 3.
                    int c = index - 3;
                    return float4(c4[c] * 1.092548, c5[c] * 1.092548, c6[c] * 0.315392 * 3.0, c7[c] * 1.092548);
                }
                return float4(c8 * 0.546274, 1.0);
            }
            ENDCG
        }
    }
    FallBack Off
}
