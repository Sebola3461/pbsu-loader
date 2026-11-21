using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Extra.Cli.Build;
using Extra.Format;
using StbImageSharp;

namespace Extra.Cli
{
    /// <summary>Rodam sobre o modelo já convertido para o jogo; o build roda todas antes de gravar.</summary>
    internal static class Doctor
    {
        const string Model = "modelo";
        const float WheelOriginToleranceM = 0.02f;

        // Trechos que o jogo interpreta no nome (E0 3.1: sufixos de tile, _gps_ e _det1 dos detalhes).
        static readonly Regex GameSuffixRx = new("_det1|_rand_\\d+_|_gps_|_transparent_|_cutout_|_emissive_|_additive_|_invisible_|_gencol_|_dirtroad_|_low_speed_zone_|_force_exit_", RegexOptions.Compiled);
        static readonly string[] Unsupported = { "KHR_draco_mesh_compression", "KHR_texture_basisu", "EXT_meshopt_compression", "KHR_mesh_quantization" };

        internal static void Analyze(PackageFile pkg, GlbFile glb, GltfGeometry geo, GameParts parts, DiagnosticList d)
        {
            var file = pkg.ModelFile ?? Model;
            foreach (var ext in (glb.Json["extensionsRequired"] as JsonArray ?? new JsonArray()).Select(e => e.GetValue<string>()))
                if (Unsupported.Contains(ext) || ext is not ("KHR_materials_unlit" or "KHR_materials_pbrSpecularGlossiness" or "KHR_texture_transform"))
                    d.Error(file, 0, $"o GLB exige a extensão {ext}, que o Piglet do jogo não tem", "Exporte sem compressão Draco/meshopt e sem KTX2.");

            Wheels(parts, d, file);
            if (parts.Steering == null)
                d.Warning(file, 0, "o modelo não tem o nó _steering_wheel_", "Sem ele, o volante não gira.");
            else if (!parts.Steering.TreeBounds.Valid)
                d.Warning(file, 0, $"o nó {parts.Steering.Name} não tem malha", "O jogo gira o nó, mas não há o que ver.");

            var declared = pkg.Document.Children("portas")
                .Select(s => (pkg.Document.Text(s, "lado") == "direito", (int)(pkg.Document.Integer(s, "numero") ?? 0))).ToHashSet();
            foreach (var g in parts.Doors.GroupBy(l => (l.Right, l.Number)))
                if (!declared.Contains(g.Key))
                    d.Warning(file, 0, $"o modelo tem a porta {(g.Key.Right ? "direita" : "esquerda")} {g.Key.Number} ({g.First().Node}) sem seção [portas.*]",
                        $"Acrescente [portas.p{g.Key.Number}] com lado = \"{(g.Key.Right ? "direito" : "esquerdo")}\" e numero = {g.Key.Number}.");

            foreach (var n in geo.Nodes.Where(n => GameSuffixRx.IsMatch(n.Name)))
                d.Warning(file, 0, $"o nó \"{n.Name}\" tem \"{GameSuffixRx.Match(n.Name).Value}\" no nome, que o jogo interpreta (tile, GPS ou detalhe)",
                    "Renomeie para não mudar o comportamento da peça.");

            var size = geo.Bounds.Size;
            if (!geo.Bounds.Valid) d.Error(file, 0, "o modelo não tem nenhuma malha");
            else if (size.Z < 4 || size.Z > 30)
                d.Warning(file, 0, $"o modelo mede {F(size.Z)} m de comprimento", "Confira a escala (1 unidade = 1 metro) e a frente.");

            int prims = glb.Items("meshes").OfType<JsonObject>().Sum(m => (m["primitives"] as JsonArray)?.Count ?? 0);
            if (prims > 400) d.Hint(file, 0, $"{prims} primitivas (cada uma é pelo menos uma chamada de desenho)", "Junte peças que usam o mesmo material.");

            Textures(pkg, glb, d, file);
        }

        static void Wheels(GameParts parts, DiagnosticList d, string file)
        {
            foreach (var tag in new[] { "fl", "fr", "rl", "rr" })
                if (!parts.Wheels.Any(w => w.Tag == tag))
                    d.Error(file, 0, $"falta o nó _wheel_{tag}_", "O jogo liga as rodas pelo nome; sem ele a roda some.");
            foreach (var n in parts.UnknownWheels)
                d.Warning(file, 0, $"o jogo não conhece a roda \"{n}\" e ela fica parada no modelo",
                    "Na frente só _wheel_fl_ e _wheel_fr_; atrás _wheel_rl_/_wheel_rr_ e _wheel_rl2_.._wheel_rl5_ (e rr).");
            var fl = parts.Wheels.FirstOrDefault(w => w.Tag == "fl");
            var fr = parts.Wheels.FirstOrDefault(w => w.Tag == "fr");
            var rl = parts.Wheels.FirstOrDefault(w => w.Tag == "rl");
            if (fl != null && rl != null && fl.Center.Z < rl.Center.Z)
                d.Error(file, 0, "as rodas dianteiras estão atrás das traseiras: o ônibus está de ré", "Troque [modelo] frente (+z ↔ -z).");
            if (fl != null && fr != null)
            {
                if (fl.Center.X > fr.Center.X)
                    d.Error(file, 0, "a roda esquerda está à direita: o modelo está espelhado", "Confira a exportação (eixos) e [modelo] frente.");
                if (Math.Abs(fl.Center.X + fr.Center.X) > 0.05f)
                    d.Warning(file, 0, $"as rodas dianteiras não são simétricas em X ({F(fl.Center.X)} e {F(fr.Center.X)})", "O ônibus vai puxar para um lado.");
            }
            // O build põe o pivô no centro da malha e o jogo gira o pivô, então a roda não balança; a
            // origem fora do centro só confunde quem edita o modelo.
            foreach (var w in parts.Wheels.Where(w => Vector3.Distance(w.Origin, w.Center) > WheelOriginToleranceM))
                d.Hint(file, 0, $"a origem da roda {w.Node} está a {F(Vector3.Distance(w.Origin, w.Center) * 100)} cm do centro da malha",
                    "No jogo a roda gira pelo centro mesmo assim; para editar no Blender, use Centralizar origens do plugin.");
            foreach (var w in parts.Wheels.Where(w => w.Radius < 0.2f || w.Radius > 0.8f))
                d.Warning(file, 0, $"a roda {w.Node} tem raio {F(w.Radius)} m", "Confira a escala.");
            if (parts.Wheels.Count > 0)
            {
                float ground = parts.Wheels.Min(w => w.Center.Y - w.Radius);
                if (Math.Abs(ground) > 0.1f)
                    d.Warning(file, 0, $"o chão (base das rodas) está em y = {F(ground)} m", "O jogo espera o chão em y = 0.");
            }
        }

        static void Textures(PackageFile pkg, GlbFile glb, DiagnosticList d, string file)
        {
            int max = (int)(pkg.Document.Integer("texturas", "tamanhoMaximo") ?? 2048);
            var images = glb.Items("images");
            for (int i = 0; i < images.Count; i++)
            {
                byte[] bytes;
                try { bytes = GlbTools.ImageBytes(glb, i); }
                catch (Exception e) { d.Error(file, 0, e.Message); continue; }
                ImageInfo? info;
                using (var ms = new MemoryStream(bytes)) info = ImageInfo.FromStream(ms);
                var name = ((JsonObject)images[i])["name"]?.GetValue<string>() ?? $"imagem {i}";
                if (info == null) { d.Error(file, 0, $"{name}: formato de imagem não reconhecido", "Use PNG ou JPG."); continue; }
                int w = info.Value.Width, h = info.Value.Height;
                if (Math.Max(w, h) > 4096) d.Warning(file, 0, $"{name} tem {w}×{h}", $"Texturas acima de 4096 pesam na memória de vídeo; o build reduz para {max}.");
                else if (Math.Max(w, h) > max) d.Hint(file, 0, $"{name} tem {w}×{h}", $"O build reduz para {max} ([texturas] tamanhoMaximo).");
                if ((w & (w - 1)) != 0 || (h & (h - 1)) != 0) d.Hint(file, 0, $"{name} tem {w}×{h}, fora de potência de 2", "Mipmaps de potência de 2 filtram melhor.");
            }
        }

        // Faixas do DESENHO 7.9: albedo de dielétrico entre ~30 e ~240 em sRGB; metal com albedo claro (o albedo do metal
        // é a cor do reflexo); rugosidade 0 é espelho perfeito, que serrilha.
        const int DielectricMin = 30, DielectricMax = 240, MetalMinSrgb = 140;
        const double MetalThreshold = 0.5, GlossyThreshold = 0.02, Share = 0.10;
        const int SampleTarget = 65536;

        internal static void TextureRanges(PreparedModel m, DiagnosticList d)
        {
            var file = m.Package.ModelFile ?? Model;
            var decoded = new Dictionary<int, ImageResult>();
            ImageResult Img(int i)
            {
                if (i < 0) return null;
                if (decoded.TryGetValue(i, out var r)) return r;
                try { r = Cli.Build.TextureCompressor.Decode(GlbTools.ImageBytes(m.Glb, i)); } catch (Exception) { r = null; }
                return decoded[i] = r;
            }

            // Material só de fator (sem imagem) tem a mesma cor inteira: vão juntos num aviso só, não um por material.
            var flatOut = new List<string>();
            foreach (var (mat, baseImg, mrImg, occImg, nrmImg, _) in m.Materials.Materials)
            {
                // No vidro e na mistura a cor é tinta, não albedo: a faixa não vale.
                bool tinted = m.MaterialsToml.Text(mat.Name, "tipo") == "vidro" || (m.MaterialsToml.Text(mat.Name, "alfa") ?? mat.AlphaMode) == "mistura";
                if (tinted) continue;
                var baseI = Img(baseImg);
                var mrI = Img(mrImg);
                int n = 0, outDielectric = 0, metalPx = 0, darkMetal = 0, glossy = 0;
                int w = baseI?.Width ?? mrI?.Width ?? 1, h = baseI?.Height ?? mrI?.Height ?? 1;
                int step = Math.Max(1, (int)Math.Sqrt((double)w * h / SampleTarget));
                for (int y = 0; y < h; y += step)
                    for (int x = 0; x < w; x += step)
                    {
                        n++;
                        double metal = mat.Metallic * (mrI == null ? 1 : At(mrI, x, y, w, h, 2) / 255.0);
                        double rough = mat.Roughness * (mrI == null ? 1 : At(mrI, x, y, w, h, 1) / 255.0);
                        int srgb = baseI == null ? 255 : Lum(baseI, x, y, w, h);
                        srgb = (int)(srgb * Math.Pow(Max3(mat.BaseColor), 1 / 2.2));
                        if (metal >= MetalThreshold) { metalPx++; if (srgb < MetalMinSrgb) darkMetal++; }
                        else if (srgb < DielectricMin || srgb > DielectricMax) outDielectric++;
                        if (rough < GlossyThreshold) glossy++;
                    }
                if (n == 0) continue;
                string Pct(int k) => $"{100.0 * k / n:0}%";
                if (outDielectric > n * Share && baseI == null && mrI == null) flatOut.Add(mat.Name);
                else if (outDielectric > n * Share)
                    d.Warning(file, 0, $"material \"{mat.Name}\": {Pct(outDielectric)} do albedo fora de 30–240 sRGB", "Preto ou branco puro não existe em material real; use 30–240.");
                if (metalPx > 0 && darkMetal > metalPx * Share)
                    d.Warning(file, 0, $"material \"{mat.Name}\": metal com albedo escuro em {100.0 * darkMetal / metalPx:0}% da área metálica", "O albedo do metal é a cor do reflexo: fica acima de ~140 sRGB.");
                if (glossy > n * Share)
                    d.Hint(file, 0, $"material \"{mat.Name}\": rugosidade quase 0 em {Pct(glossy)}", "Espelho perfeito serrilha; 0,05 já parece polido.");

                var nI = Img(nrmImg);
                if (nI != null && AverageChannel(nI, 2) < 160)
                    d.Warning(file, 0, $"material \"{mat.Name}\": o mapa normal não parece um mapa normal (azul médio baixo)", "Confira se a imagem certa está no encaixe de normal.");
            }
            if (flatOut.Count > 0)
                d.Warning(file, 0, $"{flatOut.Count} material(is) sem textura com cor fora de 30–240 sRGB: {string.Join(", ", flatOut.Take(8))}{(flatOut.Count > 8 ? ", ..." : "")}",
                    "Cor base 1,0 é branco perfeito (255); um branco real fica em ~0,85 (240 sRGB).");
        }

        static int At(ImageResult img, int x, int y, int w, int h, int channel) =>
            img.Data[((y * img.Height / h) * img.Width + x * img.Width / w) * 4 + channel];

        static int Lum(ImageResult img, int x, int y, int w, int h) =>
            Math.Max(At(img, x, y, w, h, 0), Math.Max(At(img, x, y, w, h, 1), At(img, x, y, w, h, 2)));

        static double Max3(float[] c) => c == null || c.Length < 3 ? 1 : Math.Max(c[0], Math.Max(c[1], c[2]));

        static double AverageChannel(ImageResult img, int channel)
        {
            long sum = 0; int n = 0;
            int step = Math.Max(1, (int)Math.Sqrt((double)img.Width * img.Height / SampleTarget));
            for (int y = 0; y < img.Height; y += step)
                for (int x = 0; x < img.Width; x += step) { sum += img.Data[(y * img.Width + x) * 4 + channel]; n++; }
            return n == 0 ? 255 : (double)sum / n;
        }

        /// <summary>Confere se os arquivos gerados ainda batem com o pacote e com o modelo (peça longe do pivô).</summary>
        internal static void CheckGenerated(PackageFile pkg, string sourceSha, GameParts parts, DiagnosticList d)
        {
            var dir = Path.Combine(pkg.Folder, BuildManifest.OutputFolder);
            var manifestPath = Path.Combine(dir, BuildManifest.FileName);
            if (!File.Exists(manifestPath)) { d.Hint("gerado", 0, "o pacote ainda não passou pelo extra build"); return; }
            BuildManifest m;
            try { m = BuildManifest.Read(manifestPath) ?? throw new InvalidDataException("vazio"); }
            catch (Exception e) when (PreparedModel.IsBadInput(e))
            {
                d.Error("gerado/build.json", 0, "build.json ilegível: " + PreparedModel.Reason(e), "Rode extra build de novo.");
                return;
            }
            if (m.SourceGlbSha256 != sourceSha) d.Warning("gerado", 0, "o modelo mudou depois do último extra build", "Rode extra build de novo; o jogo usa o que foi gerado.");
            var toml = Path.Combine(pkg.Folder, PackageFile.FileName);
            if (File.Exists(toml) && m.PackageTomlSha256 != Hash.Sha256File(toml)) d.Warning("gerado", 0, "o pacote.toml mudou depois do último extra build", "Rode extra build de novo.");

            var wheels = Path.Combine(dir, "wheels1.txt");
            if (!File.Exists(wheels)) return;
            foreach (var (section, pos) in ReadPositions(wheels))
            {
                var mm = Regex.Match(section, "^(left|right)wheel(\\d)$");
                if (!mm.Success) continue;
                bool left = mm.Groups[1].Value == "left"; int axle = int.Parse(mm.Groups[2].Value);
                var w = parts.Wheels.FirstOrDefault(x => x.Left == left && x.Axle == axle);
                if (w == null) continue;
                float dist = Vector3.Distance(w.Center, pos);
                if (dist > 0.05f)
                    d.Error("gerado/wheels1.txt", 0, $"[{section}] está a {F(dist)} m do centro de {w.Node}: a roda gira fora do pivô", "Rode extra build de novo.");
            }
        }

        static IEnumerable<(string, Vector3)> ReadPositions(string path)
        {
            string section = null; float? x = null, y = null, z = null;
            foreach (var raw in File.ReadAllLines(path).Append("[]"))
            {
                var line = raw.Trim();
                if (line.StartsWith("[", StringComparison.Ordinal))
                {
                    if (section != null && x.HasValue && y.HasValue && z.HasValue) yield return (section, new Vector3(x.Value, y.Value, z.Value));
                    section = line.Trim('[', ']'); x = y = z = null; continue;
                }
                var kv = line.Split('=', 2);
                if (kv.Length != 2 || !float.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) continue;
                if (kv[0] == "posX") x = v; else if (kv[0] == "posY") y = v; else if (kv[0] == "posZ") z = v;
            }
        }

        static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
