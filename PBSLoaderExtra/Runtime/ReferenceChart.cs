using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Extra.Runtime
{
    /// <summary>
    /// Carta de referência (DESENHO 7.9): esferas com os shaders do Extra para comparar o jogo com o Blender sob o mesmo
    /// HDRI, e a medida da constante "unidade do jogo por nit" (7.7). Só no modo desenvolvedor, pelo lab.
    /// </summary>
    internal static class ReferenceChart
    {
        // Escala de albedo em sRGB (de carvão a neve) e o ColorChecker 24 (X-Rite, valores sRGB D65 publicados).
        static readonly int[] AlbedoScale = { 30, 60, 100, 140, 190, 240 };
        static readonly float[] Roughness = { 0.05f, 0.25f, 0.5f, 0.75f, 1f };
        static readonly int[,] ColorChecker =
        {
            { 115, 82, 68 }, { 194, 150, 130 }, { 98, 122, 157 }, { 87, 108, 67 }, { 133, 128, 177 }, { 103, 189, 170 },
            { 214, 126, 44 }, { 80, 91, 166 }, { 193, 90, 99 }, { 94, 60, 108 }, { 157, 188, 64 }, { 224, 163, 46 },
            { 56, 61, 150 }, { 70, 148, 73 }, { 175, 54, 60 }, { 231, 199, 31 }, { 187, 86, 149 }, { 8, 133, 161 },
            { 243, 243, 242 }, { 200, 200, 200 }, { 160, 160, 160 }, { 122, 122, 121 }, { 85, 85, 85 }, { 52, 52, 52 },
        };
        static readonly float[] EmissiveNits = { 100f, 1000f };

        const float Radius = 0.12f, Spacing = 0.32f;
        // Iluminância de um céu limpo ao meio-dia (sol + céu), base da conta da 7.7. Valor típico de literatura, não
        // medido no jogo: o relatório traz a conta para trocar se outra referência for escolhida.
        internal const float ReferenceIlluminanceLux = 100000f;

        static GameObject _root;
        static Transform _white;
        static Mesh _sphere;
        static readonly List<Material> _materials = new();

        internal static string Create(Vector3 position, Quaternion rotation)
        {
            Remove();
            var standard = ShaderBundle.Find("Extra/Standard");
            if (standard == null) return "erro carta: sem o shader Extra/Standard (bundle não carregado)";
            _sphere ??= MakeSphere(24, 16);
            _root = new GameObject("extra/carta");
            _root.transform.SetPositionAndRotation(position, rotation);

            for (int i = 0; i < AlbedoScale.Length; i++)
            {
                var t = Ball($"albedo_{AlbedoScale[i]}", standard, Gray(AlbedoScale[i]), 0, 0.5f, 0, i, 4);
                if (AlbedoScale[i] == 240) _white = t;
            }
            for (int i = 0; i < Roughness.Length; i++) Ball($"dieletrico_r{Roughness[i]:0.00}", standard, Gray(180), 0, Roughness[i], 0, i, 3);
            for (int i = 0; i < Roughness.Length; i++) Ball($"metal_r{Roughness[i]:0.00}", standard, Gray(220), 1, Roughness[i], 0, i, 2);
            for (int i = 0; i < 24; i++)
                Ball($"checker_{i + 1:00}", standard, new Color32((byte)ColorChecker[i, 0], (byte)ColorChecker[i, 1], (byte)ColorChecker[i, 2], 255), 0, 0.6f, 0, 7 + i % 6, 4 - i / 6);
            for (int i = 0; i < EmissiveNits.Length; i++) Ball($"emissivo_{EmissiveNits[i]:0}nits", standard, Gray(30), 0, 0.5f, EmissiveNits[i], 7 + i, 0);
            return $"ok carta em {position} ({_materials.Count} esferas)";
        }

        internal static void Remove()
        {
            if (_root != null && !_root.WasCollected) Object.Destroy(_root);
            _root = null; _white = null;
            foreach (var m in _materials) if (m != null) Object.Destroy(m);
            _materials.Clear();
        }

        static Color Gray(int srgb) => new Color32((byte)srgb, (byte)srgb, (byte)srgb, 255);

        static Transform Ball(string name, Shader shader, Color srgb, float metal, float rough, float nits, int column, int row)
        {
            var go = new GameObject("extra/carta_" + name);
            go.transform.SetParent(_root.transform, false);
            go.transform.localPosition = new Vector3(column * Spacing, row * Spacing + 0.4f, 0);
            go.transform.localScale = Vector3.one * Radius * 2;
            go.AddComponent<MeshFilter>().sharedMesh = _sphere;
            var m = new Material(shader) { name = "extra/carta_" + name };
            m.SetColor("_BaseColor", srgb);
            m.SetFloat("_Metallic", metal);
            m.SetFloat("_Roughness", rough);
            m.SetFloat("_OcclusionStrength", 1);
            m.SetFloat("_SpecularAA", 1);
            if (nits > 0)
            {
                float k = nits * ExtraMaterials.GameUnitsPerNit;
                m.SetVector("_EmissionColor", new Vector4(k, k, k, 1));
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            go.AddComponent<MeshRenderer>().sharedMaterial = m;
            _materials.Add(m);
            return go.transform;
        }

        static Mesh MakeSphere(int segments, int rings)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<Vector4>(); var idx = new List<int>();
            for (int r = 0; r <= rings; r++)
            {
                float lat = Mathf.PI * r / rings;
                for (int s = 0; s <= segments; s++)
                {
                    float lon = 2 * Mathf.PI * s / segments;
                    var p = new Vector3(Mathf.Sin(lat) * Mathf.Cos(lon), Mathf.Cos(lat), Mathf.Sin(lat) * Mathf.Sin(lon)) * 0.5f;
                    v.Add(p); n.Add(p.normalized); uv.Add(new Vector2((float)s / segments, 1 - (float)r / rings));
                    t.Add(new Vector4(-Mathf.Sin(lon), 0, Mathf.Cos(lon), 1));
                }
            }
            for (int r = 0; r < rings; r++)
                for (int s = 0; s < segments; s++)
                {
                    int a = r * (segments + 1) + s, b = a + segments + 1;
                    idx.Add(a); idx.Add(a + 1); idx.Add(b);
                    idx.Add(b); idx.Add(a + 1); idx.Add(b + 1);
                }
            var mesh = new Mesh { name = "extra/carta_esfera" };
            mesh.vertices = v.ToArray();
            mesh.normals = n.ToArray();
            mesh.uv = uv.ToArray();
            mesh.tangents = t.ToArray();
            mesh.triangles = idx.ToArray();
            mesh.RecalculateBounds();
            mesh.hideFlags = HideFlags.DontSave;
            return mesh;
        }

        /// <summary>
        /// Luminância (unidade do jogo) do lado da esfera branca virado para o sol, por uma câmera HDR sem pós (o Beautify
        /// só está na MEPCAMERA). k = L_jogo / L_real, com L_real = ρ·E/π de um difusor branco sob E.
        /// </summary>
        internal static string Measure()
        {
            if (_white == null) return "erro medir: crie a carta antes (carta)";
            var sun = FindSun();
            if (sun == null) return "erro medir: sem luz direcional";
            var target = _white.position;
            var go = new GameObject("extra/carta_medida");
            var cam = go.AddComponent<Camera>();
            var rt = new RenderTexture(32, 32, 24, RenderTextureFormat.ARGBFloat);
            try
            {
                cam.enabled = false; cam.allowHDR = true; cam.allowMSAA = false;
                cam.fieldOfView = 6f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 50f;
                cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black;
                go.transform.position = target - sun.transform.forward * 1.5f;
                go.transform.LookAt(target);
                cam.targetTexture = rt;
                cam.Render();
                var read = new Texture2D(32, 32, TextureFormat.RGBAFloat, false, true);
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, 32, 32), 0, 0, false);
                RenderTexture.active = prev;
                // Média 4×4 do centro: o centro da esfera vista do lado do sol tem a normal apontando para o sol.
                double r = 0, g = 0, b = 0;
                for (int y = 14; y < 18; y++) for (int x = 14; x < 18; x++) { var c = read.GetPixel(x, y); r += c.r; g += c.g; b += c.b; }
                r /= 16; g /= 16; b /= 16;
                Object.Destroy(read);
                double lum = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                double rho = Mathf.GammaToLinearSpace(240 / 255f);
                double real = rho * ReferenceIlluminanceLux / Math.PI;
                double k = lum / real;
                float elevation = 90 - Vector3.Angle(-sun.transform.forward, Vector3.up);
                return $"medir L_jogo {lum:F4} (rgb {r:F4} {g:F4} {b:F4}) | sol {sun.name} intensidade {sun.intensity:F3} elevacao {elevation:F1} graus | " +
                       $"rho {rho:F3} E {ReferenceIlluminanceLux:F0} lux L_real {real:F0} nits | k = {k:E4} unidade do jogo por nit (1/k = {1 / k:F0} nits por unidade)";
            }
            finally
            {
                cam.targetTexture = null;
                Object.Destroy(rt);
                Object.Destroy(go);
            }
        }

        static Light FindSun()
        {
            Light best = null;
            foreach (var l in Object.FindObjectsOfType<Light>())
                if (l != null && l.type == LightType.Directional && l.isActiveAndEnabled && (best == null || l.intensity > best.intensity)) best = l;
            return best;
        }

        /// <summary>
        /// Cubemap HDR na posição dada, gravado como .hdr equiretangular na convenção do Blender (Z para cima; o eixo X
        /// do Blender é o X do jogo e o Y do Blender é o Z do jogo, a mesma troca do importador glTF do Blender).
        /// </summary>
        internal static IEnumerator<float> ExportHdri(Vector3 position, string path, int size, Action<string> reply)
        {
            // Câmera própria: a MEPCAMERA também deixa o zênite escuro e ainda tinge o cubemap com os efeitos dela.
            var go = new GameObject("extra/hdri_camera");
            var cam = go.AddComponent<Camera>();
            var cube = new RenderTexture(size, size, 24, RenderTextureFormat.ARGBFloat) { dimension = TextureDimension.Cube };
            var face = new RenderTexture(size, size, 0, RenderTextureFormat.ARGBFloat);
            var read = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
            var faces = new float[6][];
            try
            {
                cam.enabled = false; cam.allowHDR = true; cam.allowMSAA = false; cam.nearClipPlane = 0.1f; cam.farClipPlane = 2000f;
                go.transform.position = position;
                cam.RenderToCubemap(cube, 63);
                yield return 0f;
                for (int f = 0; f < 6; f++)
                {
                    Graphics.CopyTexture(cube, f, 0, face, 0, 0);
                    var prev = RenderTexture.active;
                    RenderTexture.active = face;
                    read.ReadPixels(new Rect(0, 0, size, size), 0, 0, false);
                    RenderTexture.active = prev;
                    var px = read.GetPixels();
                    var o = new float[size * size * 3];
                    for (int y = 0; y < size; y++)
                        for (int x = 0; x < size; x++)
                        {
                            var c = px[y * size + x];
                            int i = (y * size + x) * 3;
                            o[i] = c.r; o[i + 1] = c.g; o[i + 2] = c.b;
                        }
                    faces[f] = o;
                }
            }
            finally
            {
                Object.Destroy(read); Object.Destroy(face); Object.Destroy(cube); Object.Destroy(go);
            }
            var task = Task.Run(() => WriteHdr(path, faces, size));
            while (!task.IsCompleted) yield return 0f;
            reply(task.IsCompletedSuccessfully ? $"ok hdri {path} ({4 * size}x{2 * size}) em {position}" : "erro hdri: " + task.Exception?.GetBaseException().Message);
        }

        static void WriteHdr(string path, float[][] faces, int size)
        {
            int w = 4 * size, h = 2 * size;
            using var fs = File.Create(path);
            var header = Encoding.ASCII.GetBytes($"#?RADIANCE\nFORMAT=32-bit_rle_rgbe\nSOFTWARE=PBSLoaderExtra\n\n-Y {h} +X {w}\n");
            fs.Write(header, 0, header.Length);
            var line = new byte[w * 4];
            for (int row = 0; row < h; row++)
            {
                double el = (0.5 - (row + 0.5) / h) * Math.PI;
                for (int col = 0; col < w; col++)
                {
                    // Blender: u = 0,5 olha para +X; u cresce no sentido de −Y (direction_to_equirectangular).
                    double az = (0.5 - (col + 0.5) / w) * 2 * Math.PI;
                    double bx = Math.Cos(el) * Math.Cos(az), by = Math.Cos(el) * Math.Sin(az), bz = Math.Sin(el);
                    var (r, g, b) = SampleCube(faces, size, bx, bz, by);
                    Rgbe(line, col * 4, r, g, b);
                }
                fs.Write(line, 0, line.Length);
            }
        }

        // Inversa da tabela de direções do ShProjection (convenção de cubemap do D3D/Unity).
        static (float, float, float) SampleCube(float[][] faces, int size, double x, double y, double z)
        {
            double ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
            int f; double u, v;
            if (ax >= ay && ax >= az) { f = x > 0 ? 0 : 1; u = x > 0 ? -z / ax : z / ax; v = -y / ax; }
            else if (ay >= az) { f = y > 0 ? 2 : 3; u = x / ay; v = y > 0 ? z / ay : -z / ay; }
            else { f = z > 0 ? 4 : 5; u = z > 0 ? x / az : -x / az; v = -y / az; }
            int px = Math.Clamp((int)((u + 1) / 2 * size), 0, size - 1), py = Math.Clamp((int)((v + 1) / 2 * size), 0, size - 1);
            int i = (py * size + px) * 3;
            return (faces[f][i], faces[f][i + 1], faces[f][i + 2]);
        }

        static void Rgbe(byte[] dst, int o, float r, float g, float b)
        {
            float m = Math.Max(r, Math.Max(g, b));
            if (m < 1e-32f || float.IsNaN(m)) { dst[o] = dst[o + 1] = dst[o + 2] = dst[o + 3] = 0; return; }
            int e = (int)Math.Ceiling(Math.Log2(m));
            if (Math.Pow(2, e) == m) e++;
            float scale = (float)(256.0 / Math.Pow(2, e));
            dst[o] = (byte)Math.Min(255, (int)(r * scale)); dst[o + 1] = (byte)Math.Min(255, (int)(g * scale)); dst[o + 2] = (byte)Math.Min(255, (int)(b * scale));
            dst[o + 3] = (byte)(e + 128);
        }
    }
}
