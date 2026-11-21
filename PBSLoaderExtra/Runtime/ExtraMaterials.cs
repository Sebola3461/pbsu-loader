using System;
using System.Collections.Generic;
using System.Linq;
using Extra.Format;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Extra.Runtime
{
    /// <summary>
    /// Troca, nos renderers do ônibus, o material do Piglet pelo material do Extra (shaders do bundle), montado do PBR
    /// do build.json e do materiais.toml. Só conteúdo (D12): nenhum nó muda. Sem o bundle, fica o material do Piglet.
    /// Propriedades, keywords e filas: nota contrato-materiais.
    /// </summary>
    internal static class ExtraMaterials
    {
        /// <summary>Prefixo dos materiais criados pelo Extra (D12: o nome do GLB continua achável).</summary>
        internal const string Prefix = "extra/";

        /// <summary>
        /// Unidade de emissivo do jogo por nit (cd/m²), medida com a carta de referência (DESENHO 7.7): esfera branca ao
        /// sol do meio-dia, céu limpo, comparada com ρ·E/π para E = 100 klux.
        /// </summary>
        internal static float GameUnitsPerNit = 7.03e-5f;

        sealed class Slot
        {
            internal Renderer Renderer;
            internal Material[] Original;
        }

        static readonly List<Slot> _slots = new();
        static readonly Dictionary<string, Material> _made = new(StringComparer.Ordinal);
        static readonly Dictionary<string, Material> _coats = new(StringComparer.Ordinal);
        static readonly HashSet<string> _interiorMaterials = new(StringComparer.Ordinal);
        // Verniz em renderer filho (peça de vários submeshes): o nó é nosso, o jogo não o conhece.
        static readonly List<(Renderer Renderer, bool Interior)> _coatChildren = new();
        static readonly List<Mesh> _coatMeshes = new();

        /// <summary>Renderers que estão com material do Extra, e se a peça é do salão (sonda interior).</summary>
        internal static IEnumerable<(Renderer Renderer, bool Interior)> Renderers
        {
            get
            {
                foreach (var s in _slots)
                {
                    if (s.Renderer == null || s.Renderer.WasCollected) continue;
                    bool interior = s.Original.Any(m => m != null && _interiorMaterials.Contains(BaseName(m.name)));
                    yield return (s.Renderer, interior);
                }
                foreach (var c in _coatChildren)
                    if (c.Renderer != null && !c.Renderer.WasCollected) yield return c;
            }
        }

        internal static int Count => _made.Count;

        /// <summary>Volta os materiais do Piglet.</summary>
        internal static void Restore()
        {
            foreach (var s in _slots)
                if (s.Renderer != null && !s.Renderer.WasCollected) s.Renderer.sharedMaterials = s.Original;
            _slots.Clear();
            foreach (var (r, _) in _coatChildren) if (r != null && !r.WasCollected) Object.Destroy(r.gameObject);
            _coatChildren.Clear();
            foreach (var m in _coatMeshes) if (m != null) Object.Destroy(m);
            _coatMeshes.Clear();
            foreach (var m in _made.Values.Concat(_coats.Values)) if (m != null) Object.Destroy(m);
            _made.Clear();
            _coats.Clear();
            _interiorMaterials.Clear();
        }

        /// <summary>Monta e aplica. <paramref name="texture"/> devolve a textura comprimida de um arquivo de gerado/, ou null.</summary>
        internal static int Apply(IEnumerable<Transform> roots, BuildManifest manifest, TomlDocument toml, Func<string, Texture2D> texture, int aniso)
        {
            Restore();
            if (manifest?.Materials == null || manifest.Materials.Count == 0) return 0;
            if (ShaderBundle.Find("Extra/Standard") == null) return 0;
            var byName = manifest.Materials.Where(m => m.Name != null).GroupBy(m => m.Name).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            foreach (var root in roots)
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                {
                    var original = r.sharedMaterials.ToArray();
                    Material[] replaced = null;
                    var coats = new List<(int Submesh, Material Coat, bool Interior)>();
                    for (int i = 0; i < original.Length; i++)
                    {
                        var m = original[i];
                        if (m == null || !byName.TryGetValue(BaseName(m.name), out var built)) continue;
                        var extra = Make(built, m, toml, texture, aniso);
                        if (extra == null) continue;
                        replaced ??= (Material[])original.Clone();
                        replaced[i] = extra;
                        if (_coats.TryGetValue(built.Name, out var coat)) coats.Add((i, coat, _interiorMaterials.Contains(built.Name)));
                    }
                    if (replaced == null) continue;
                    _slots.Add(new Slot { Renderer = r, Original = original });
                    r.sharedMaterials = AddCoats(r, replaced, coats);
                }
            return _made.Count;
        }

        /// <summary>
        /// Verniz (Extra/PaintCoat, contrato-materiais): no deferred o passe forward do Extra/Paint não roda, então o
        /// verniz é um material a mais. Material além do número de submeshes redesenha o último submesh; por isso só a
        /// peça de um submesh o recebe direto, e as outras ganham um renderer filho com uma malha só do submesh pintado.
        /// </summary>
        static Material[] AddCoats(Renderer r, Material[] materials, List<(int Submesh, Material Coat, bool Interior)> coats)
        {
            if (coats.Count == 0) return materials;
            var filter = r.GetComponent<MeshFilter>();
            var mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null || r.TryCast<MeshRenderer>() == null)
            {
                ExtraMod.Log.Warning($"{r.name}: verniz só em MeshRenderer nesta etapa (peça sem verniz)");
                return materials;
            }
            if (mesh.subMeshCount == 1 && materials.Length == 1)
                return new[] { materials[0], coats[0].Coat };
            if (!mesh.isReadable)
            {
                ExtraMod.Log.Warning($"{r.name}: malha não legível, sem como separar o submesh do verniz");
                return materials;
            }
            foreach (var (submesh, coat, interior) in coats)
            {
                if (submesh >= mesh.subMeshCount) continue;
                var part = new Mesh { name = $"extra/verniz_{mesh.name}_{submesh}", hideFlags = HideFlags.DontSave };
                CopySubmesh(mesh, submesh, part);
                _coatMeshes.Add(part);
                var go = new GameObject($"extra/verniz_{submesh}");
                go.layer = r.gameObject.layer;
                go.transform.SetParent(r.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = part;
                var child = go.AddComponent<MeshRenderer>();
                child.sharedMaterial = coat;
                // Verniz é película: não projeta sombra própria.
                child.shadowCastingMode = ShadowCastingMode.Off;
                _coatChildren.Add((child, interior));
            }
            return materials;
        }

        // Só os vértices que o submesh usa: copiar o buffer inteiro por submesh pintado multiplicaria a memória.
        static void CopySubmesh(Mesh source, int submesh, Mesh target)
        {
            var tris = source.GetTriangles(submesh).ToArray();
            var map = new Dictionary<int, int>();
            var order = new List<int>();
            for (int i = 0; i < tris.Length; i++)
            {
                if (!map.TryGetValue(tris[i], out var n)) { n = order.Count; map[tris[i]] = n; order.Add(tris[i]); }
                tris[i] = n;
            }
            var v = source.vertices; var nr = source.normals; var tg = source.tangents; var uv = source.uv;
            target.vertices = order.Select(i => v[i]).ToArray();
            if (nr.Length == v.Length) target.normals = order.Select(i => nr[i]).ToArray();
            if (tg.Length == v.Length) target.tangents = order.Select(i => tg[i]).ToArray();
            if (uv.Length == v.Length) target.uv = order.Select(i => uv[i]).ToArray();
            target.triangles = tris;
            target.RecalculateBounds();
        }

        static Material Make(BuiltMaterial b, Material piglet, TomlDocument toml, Func<string, Texture2D> texture, int aniso)
        {
            if (_made.TryGetValue(b.Name, out var done)) return done;
            var n = b.Name;
            bool has = toml != null && toml.Sections.ContainsKey(n) && toml.SectionUsable(n);
            string type = has ? toml.Text(n, "tipo") : "padrao";
            var shader = ShaderBundle.Find(type switch { "pintura" => "Extra/Paint", "vidro" => "Extra/Glass", _ => "Extra/Standard" });
            if (shader == null || !shader.isSupported) return null;

            var m = new Material(shader) { name = Prefix + n };
            Texture Tex(string file, string pigletProperty)
            {
                var t = file != null ? texture(file) : null;
                if (t != null) return t;
                // Imagem que ficou em PNG no build (outro UV) ou falhou: usa a que o Piglet já carregou.
                return pigletProperty != null && piglet.HasProperty(pigletProperty) ? piglet.GetTexture(pigletProperty) : null;
            }

            // Cor: fator do glTF (linear) vezes o do materiais.toml (sRGB); SetColor espera sRGB num projeto Linear.
            var linear = new Color(b.BaseColor[0], b.BaseColor[1], b.BaseColor[2], b.BaseColor[3]);
            if (has && toml.Vector(n, "cor") is double[] c)
                linear = new Color(linear.r * Mathf.GammaToLinearSpace((float)c[0]), linear.g * Mathf.GammaToLinearSpace((float)c[1]), linear.b * Mathf.GammaToLinearSpace((float)c[2]), linear.a);
            if (has && toml.Number(n, "opacidade") is double op) linear.a = (float)op;
            m.SetColor("_BaseColor", new Color(Mathf.LinearToGammaSpace(linear.r), Mathf.LinearToGammaSpace(linear.g), Mathf.LinearToGammaSpace(linear.b), linear.a));

            float roughness = has && toml.Number(n, "rugosidade") is double rg ? (float)rg : b.Roughness;
            m.SetFloat("_Roughness", roughness);
            if (has && toml.Bool(n, "interior")) _interiorMaterials.Add(n);
            if (type == "vidro")
            {
                SetTex(m, "_DirtMap", Tex(b.DirtMap, null), aniso);
                m.SetFloat("_Transmission", (float)(toml?.Number(n, "transmissao") ?? 0.6));
                m.SetFloat("_DirtAmount", (float)(toml?.Number(n, "sujeira") ?? 0));
                m.SetFloat("_RainAmount", (float)(toml?.Number(n, "chuva") ?? 0));
                m.renderQueue = 3000;
                _made[n] = m;
                return m;
            }

            SetTex(m, "_BaseMap", Tex(b.BaseMap, "_baseColorTexture"), aniso);
            SetTex(m, "_OrmMap", Tex(b.OrmMap, null), aniso);
            var normal = Tex(b.NormalMap, "_normalTexture");
            SetTex(m, "_NormalMap", normal, aniso);
            Keyword(m, "_NORMALMAP", normal != null);
            m.SetFloat("_NormalScale", has && toml.Number(n, "normalEscala") is double ns ? (float)ns : b.NormalScale);
            m.SetFloat("_Metallic", has && toml.Number(n, "metal") is double mt ? (float)mt : b.Metallic);
            m.SetFloat("_OcclusionStrength", has && toml.Number(n, "oclusao") is double oc ? (float)oc : b.OcclusionStrength);
            m.SetFloat("_SpecularAA", 1f);

            // Emissivo: nits do materiais.toml pela constante da 7.7; sem nits, o fator do glTF como está.
            var emissionMap = Tex(b.EmissionMap, "_emissiveTexture");
            Color emission = new(b.Emissive[0], b.Emissive[1], b.Emissive[2], 1);
            double nits = has ? toml.Number(n, "nits") ?? 0 : 0;
            if (nits > 0)
            {
                var ec = has && toml.Vector(n, "corEmissiva") is double[] e ? new Color(Mathf.GammaToLinearSpace((float)e[0]), Mathf.GammaToLinearSpace((float)e[1]), Mathf.GammaToLinearSpace((float)e[2])) : Color.white;
                float k = (float)nits * GameUnitsPerNit;
                emission = new Color(ec.r * k, ec.g * k, ec.b * k, 1);
            }
            bool emits = emission.maxColorComponent > 0;
            SetTex(m, "_EmissionMap", emissionMap, aniso);
            // SetVector não passa por conversão de cor: o valor HDR chega linear, em unidade do jogo.
            m.SetVector("_EmissionColor", new Vector4(emission.r, emission.g, emission.b, 1));
            Keyword(m, "_EMISSION", emits);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;

            string alpha = has ? toml.Text(n, "alfa") ?? b.AlphaMode : b.AlphaMode;
            float cutoff = has && toml.Number(n, "corteAlfa") is double co ? (float)co : b.AlphaCutoff;
            SetAlpha(m, alpha, cutoff);

            if (type == "plastico")
            {
                var detail = Tex(b.DetailNormalMap, null);
                SetTex(m, "_DetailNormalMap", detail, aniso);
                m.SetFloat("_DetailNormalScale", (float)(toml?.Number(n, "detalheEscala") ?? 1));
                m.SetFloat("_DetailTiling", (float)(toml?.Number(n, "detalheRepeticao") ?? 8));
                Keyword(m, "_DETAIL", detail != null);
            }
            if (type == "pintura")
            {
                m.SetFloat("_CoatStrength", (float)(toml?.Number(n, "verniz") ?? 0));
                m.SetFloat("_CoatRoughness", (float)(toml?.Number(n, "vernizRugosidade") ?? 0.05));
                m.SetFloat("_FlakeAmount", (float)(toml?.Number(n, "flocos") ?? 0));
                m.SetFloat("_FlakeScale", (float)(toml?.Number(n, "flocosEscala") ?? 1));
                for (int i = 0; i < 4; i++) SetTex(m, "_LayerMap" + i, i < b.LayerMaps.Count ? Tex(b.LayerMaps[i], null) : null, aniso);
                float coat = m.GetFloat("_CoatStrength");
                var coatShader = ShaderBundle.Find("Extra/PaintCoat");
                if (coat > 0 && coatShader != null && coatShader.isSupported)
                {
                    var coatMat = new Material(coatShader) { name = Prefix + n + "_verniz" };
                    coatMat.SetFloat("_CoatStrength", coat);
                    coatMat.SetFloat("_CoatRoughness", m.GetFloat("_CoatRoughness"));
                    _coats[n] = coatMat;
                }
            }
            _made[n] = m;
            return m;
        }

        static void SetAlpha(Material m, string mode, float cutoff)
        {
            int code = mode switch { "mascara" => 1, "mistura" => 2, _ => 0 };
            m.SetFloat("_AlphaMode", code);
            m.SetFloat("_Cutoff", cutoff);
            Keyword(m, "_ALPHATEST_ON", code == 1);
            Keyword(m, "_ALPHABLEND_ON", code == 2);
            // Mistura não passa pelo deferred: vai pelo passe forward do shader, depois dos opacos.
            m.SetFloat("_SrcBlend", code == 2 ? (float)BlendMode.SrcAlpha : (float)BlendMode.One);
            m.SetFloat("_DstBlend", code == 2 ? (float)BlendMode.OneMinusSrcAlpha : (float)BlendMode.Zero);
            m.SetFloat("_ZWrite", code == 2 ? 0 : 1);
            m.renderQueue = code switch { 1 => 2450, 2 => 3000, _ => 2000 };
        }

        static void SetTex(Material m, string property, Texture t, int aniso)
        {
            if (!m.HasProperty(property)) return;
            m.SetTexture(property, t);
            if (t != null && t.anisoLevel < aniso) t.anisoLevel = aniso;
        }

        static void Keyword(Material m, string keyword, bool on)
        {
            if (on) m.EnableKeyword(keyword); else m.DisableKeyword(keyword);
        }

        static string BaseName(string n) => n.EndsWith(" (Instance)", StringComparison.Ordinal) ? n.Substring(0, n.Length - 11) : n;
    }
}
