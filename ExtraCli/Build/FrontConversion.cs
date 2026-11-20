using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Extra.Format;

namespace Extra.Cli.Build
{
    /// <summary>
    /// Gira o modelo 180° em torno do Y. O Piglet leva o +Z do glTF para o −Z da Unity (E0c), e o jogo põe a frente do
    /// ônibus no +Z: um GLB no padrão glTF (frente em +Z) chegaria de ré. A correção é rotação e não espelho, então a
    /// esquerda do ônibus continua à esquerda e as faces não viram do avesso.
    /// Como: a transformação local de cada nó é conjugada por R (t → (−x, y, −z), q → (−x, y, −z, w), matriz com os
    /// sinais trocados) e os dados das malhas, animações e skins são girados por R. Mundo novo = R · mundo antigo.
    /// </summary>
    internal static class FrontConversion
    {
        static readonly float[] Sign = { -1, 1, -1, 1 };

        internal static void Rotate180(GlbFile glb)
        {
            foreach (var n in glb.Items("nodes").OfType<JsonObject>())
            {
                if (n["matrix"] is JsonArray m && m.Count == 16)
                {
                    for (int col = 0; col < 4; col++)
                        for (int row = 0; row < 4; row++)
                            m[col * 4 + row] = m[col * 4 + row].GetValue<float>() * Sign[row] * Sign[col];
                    continue;
                }
                if (n["translation"] is JsonArray t) { t[0] = -t[0].GetValue<float>(); t[2] = -t[2].GetValue<float>(); }
                if (n["rotation"] is JsonArray q) { q[0] = -q[0].GetValue<float>(); q[2] = -q[2].GetValue<float>(); }
            }

            // Cada accessor uma vez só: malhas costumam compartilhar posições entre primitivas e nós.
            var vectors = new HashSet<int>();
            foreach (var mesh in glb.Items("meshes").OfType<JsonObject>())
                foreach (var p in (mesh["primitives"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                {
                    AddAttr(vectors, p["attributes"]);
                    foreach (var target in (p["targets"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()) AddAttr(vectors, target);
                }
            foreach (var anim in glb.Items("animations").OfType<JsonObject>())
            {
                var samplers = anim["samplers"] as JsonArray ?? new JsonArray();
                foreach (var ch in (anim["channels"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                {
                    var path = ch["target"]?["path"]?.GetValue<string>();
                    if (path != "translation" && path != "rotation") continue;
                    var s = (JsonObject)samplers[ch["sampler"].GetValue<int>()];
                    vectors.Add(s["output"].GetValue<int>());
                }
            }
            var matrices = new HashSet<int>();
            foreach (var skin in glb.Items("skins").OfType<JsonObject>())
                if (skin["inverseBindMatrices"] is JsonNode ibm) matrices.Add(ibm.GetValue<int>());

            var writes = new List<(int, float[])>();
            foreach (var index in vectors.OrderBy(i => i))
            {
                var v = Accessors.ReadFloats(glb, index, out int comps);
                if (comps < 3) continue;
                // VEC3 (posição, normal, delta) e VEC4 (tangente, quatérnio): x e z trocam de sinal; w fica.
                for (int i = 0; i < v.Length; i += comps) { v[i] = -v[i]; v[i + 2] = -v[i + 2]; }
                writes.Add((index, v));
                FlipMinMax((JsonObject)glb.Items("accessors")[index]);
            }
            foreach (var index in matrices.OrderBy(i => i))
            {
                var v = Accessors.ReadFloats(glb, index, out int comps);
                if (comps != 16) throw new InvalidDataException($"inverseBindMatrices {index} não é MAT4");
                for (int k = 0; k < v.Length; k += 16)
                    for (int col = 0; col < 4; col++)
                        for (int row = 0; row < 4; row++)
                            v[k + col * 4 + row] *= Sign[row] * Sign[col];
                writes.Add((index, v));
            }
            Accessors.WriteFloats(glb, writes);
        }

        static void AddAttr(HashSet<int> set, JsonNode attributes)
        {
            if (attributes is not JsonObject a) return;
            foreach (var key in new[] { "POSITION", "NORMAL", "TANGENT" })
                if (a[key] is JsonNode n) set.Add(n.GetValue<int>());
        }

        static void FlipMinMax(JsonObject a)
        {
            if (a["min"] is not JsonArray mn || a["max"] is not JsonArray mx || mn.Count < 3) return;
            foreach (var i in new[] { 0, 2 })
            {
                float lo = mn[i].GetValue<float>(), hi = mx[i].GetValue<float>();
                mn[i] = -hi; mx[i] = -lo;
            }
        }
    }
}
