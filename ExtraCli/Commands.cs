using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Extra.Cli.Build;
using Extra.Format;

namespace Extra.Cli
{
    /// <summary>Modelo carregado e já convertido para a convenção do jogo.</summary>
    internal sealed class PreparedModel
    {
        internal PackageFile Package;
        internal string SourcePath, SourceSha;
        internal GlbFile Glb;
        internal GltfGeometry Geometry;
        internal GameParts Parts;
        internal List<ImageUse> Images;

        internal static PreparedModel Load(PackageFile pkg, DiagnosticList d)
        {
            var rel = pkg.ModelFile ?? "modelo.glb";
            var line = pkg.Document.LineOf("modelo", "arquivo");
            var path = pkg.Resolve(rel);
            if (path == null) { d.Error(PackageFile.FileName, line, $"[modelo] arquivo \"{rel}\" sai da pasta do pacote", "Use um caminho dentro da pasta."); return null; }
            if (!File.Exists(path)) { d.Error(PackageFile.FileName, line, $"o modelo \"{rel}\" não existe", "Exporte o GLB para a pasta do pacote."); return null; }
            if (!rel.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)) { d.Error(PackageFile.FileName, line, $"\"{rel}\" não é .glb", "Exporte como glTF binário (.glb)."); return null; }

            var bytes = File.ReadAllBytes(path);
            var m = new PreparedModel { Package = pkg, SourcePath = path, SourceSha = Hash.Sha256(bytes) };
            try
            {
                m.Glb = GlbFile.Read(bytes);
                foreach (var c in GlbTools.UniqueMaterialNames(m.Glb)) d.Warning(rel, 0, "nome de material repetido ou vazio: " + c, "O Extra acha o material pelo nome.");
                if ((pkg.Front ?? "+z") == "+z") FrontConversion.Rotate180(m.Glb);
                GlbTools.Compact(m.Glb);
                m.Geometry = GltfGeometry.From(m.Glb);
                m.Parts = GameParts.From(m.Geometry);
                m.Images = GlbTools.ImageUses(m.Glb, d, rel);
                Doctor.Analyze(pkg, m.Glb, m.Geometry, m.Parts, d);
            }
            catch (Exception e) when (IsBadInput(e))
            {
                d.Error(rel, 0, "o modelo não segue o formato glTF: " + Reason(e), "Exporte de novo; se persistir, abra o arquivo no validador glTF (github.com/KhronosGroup/glTF-Validator).");
                return null;
            }
            return m;
        }

        // Um GLB ou JSON malformado aparece como qualquer uma destas; nenhuma deve sair como pilha crua para o criador.
        internal static bool IsBadInput(Exception e) =>
            e is InvalidDataException or KeyNotFoundException or InvalidOperationException or FormatException or NullReferenceException
              or InvalidCastException or ArgumentException or IndexOutOfRangeException or System.Text.Json.JsonException or OverflowException;

        internal static string Reason(Exception e) => e is InvalidDataException ? e.Message : $"{e.GetType().Name}: {e.Message}";
    }

    internal static class Commands
    {
        internal static string Version => typeof(Commands).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

        internal static int Print(DiagnosticList d)
        {
            foreach (var x in d.Sorted()) Console.WriteLine(x);
            int e = d.Count(x => x.Level == DiagnosticLevel.Error), w = d.Count(x => x.Level == DiagnosticLevel.Warning), h = d.Count(x => x.Level == DiagnosticLevel.Hint);
            Console.WriteLine($"{e} erro(s), {w} aviso(s), {h} dica(s).");
            return e > 0 ? 1 : 0;
        }

        internal static int Doctor(string folder)
        {
            var pkg = PackageFile.Load(folder);
            var d = new DiagnosticList();
            d.AddRange(pkg.Diagnostics);
            var m = PreparedModel.Load(pkg, d);
            if (m != null) Cli.Doctor.CheckGenerated(pkg, m.SourceSha, m.Parts, d);
            return Print(d);
        }

        internal static int Build(string folder, bool force)
        {
            var sw = Stopwatch.StartNew();
            var pkg = PackageFile.Load(folder);
            var d = new DiagnosticList();
            d.AddRange(pkg.Diagnostics);
            var m = PreparedModel.Load(pkg, d);
            if (m == null || (d.HasErrors && !force))
            {
                Print(d);
                Console.WriteLine(m == null ? "Nada gerado." : "Nada gerado: corrija os erros (ou use --forcar para gerar mesmo assim).");
                return 1;
            }

            var outDir = Path.Combine(pkg.Folder, BuildManifest.OutputFolder);
            var texDir = Path.Combine(outDir, "texturas");
            Directory.CreateDirectory(texDir);
            Directory.CreateDirectory(Path.Combine(outDir, "skins"));
            foreach (var old in Directory.GetFiles(texDir, "*.dds")) File.Delete(old);

            int max = (int)(pkg.Document.Integer("texturas", "tamanhoMaximo") ?? 2048);
            bool dx = pkg.Document.Bool("texturas", "normalDirectX");
            var built = new ConcurrentBag<BuiltTexture>();
            var failures = new ConcurrentBag<string>();
            Parallel.ForEach(m.Images, use =>
            {
                try
                {
                    var t = TextureCompressor.Compress(GlbTools.ImageBytes(m.Glb, use.Image), use.Role, max, dx);
                    var name = $"{use.Image:00}_{GlbTools.Name(use.Role).Replace(' ', '_')}.dds";
                    File.WriteAllBytes(Path.Combine(texDir, name), t.Dds);
                    var b = new BuiltTexture
                    {
                        Image = use.Image, File = "texturas/" + name, Sha256 = Hash.Sha256(t.Dds), Format = t.Format, Srgb = t.Srgb,
                        Width = t.Width, Height = t.Height, Mips = t.Mips,
                    };
                    b.Uses.AddRange(use.Uses.Select(u => new TextureUse { Material = u.Material, Property = u.Property }));
                    built.Add(b);
                }
                catch (Exception e) { failures.Add($"imagem {use.Image}: {e.Message}"); }
            });
            foreach (var f in failures) d.Error(pkg.ModelFile, 0, "textura não comprimida: " + f, "Ela fica sem textura no jogo com o Extra.");

            var gameGlb = m.Glb.Write();
            File.WriteAllBytes(Path.Combine(outDir, "modelo.glb"), gameGlb);
            GlbTools.ReplaceImagesWithPlaceholders(m.Glb, m.Images);
            var stripped = m.Glb.Write();
            File.WriteAllBytes(Path.Combine(outDir, "sem_imagens.glb"), stripped);

            var folderName = Path.GetFileName(Path.GetFullPath(pkg.Folder).TrimEnd('\\', '/'));
            var files = new GameFiles(pkg, m.Parts, d).Generate(folderName, BuildManifest.OutputFolder + "/modelo.glb");
            foreach (var (rel, text) in files)
            {
                var full = Path.GetFullPath(Path.Combine(pkg.Folder, rel));
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                File.WriteAllText(full, text, new UTF8Encoding(false));
            }

            var manifest = new BuildManifest
            {
                ExtraVersion = Version, PackageId = pkg.Id, PackageVersion = pkg.Version, GeneratedAt = DateTime.UtcNow.ToString("o"),
                SourceGlb = pkg.ModelFile, SourceGlbSha256 = m.SourceSha, PackageTomlSha256 = Hash.Sha256File(Path.Combine(pkg.Folder, PackageFile.FileName)),
                GameGlb = "modelo.glb", GameGlbSha256 = Hash.Sha256(gameGlb),
                StrippedGlb = "sem_imagens.glb", StrippedGlbSha256 = Hash.Sha256(stripped),
                Textures = built.OrderBy(t => t.Image).ToList(),
            };
            File.WriteAllText(Path.Combine(outDir, BuildManifest.FileName), manifest.ToJson(), new UTF8Encoding(false));

            int code = Print(d);
            Console.WriteLine($"Gerado em {sw.Elapsed.TotalSeconds:0.0} s: ../{folderName}.ini, {files.Count - 1} arquivos do jogo, modelo.glb ({gameGlb.Length / 1024} KB), " +
                              $"sem_imagens.glb ({stripped.Length / 1024} KB), {built.Count} textura(s) ({built.Sum(t => new FileInfo(Path.Combine(outDir, t.File)).Length) / 1024} KB).");
            Console.WriteLine($"Rodas {m.Parts.Wheels.Count}, portas {m.Parts.Doors.Select(x => (x.Right, x.Number)).Distinct().Count()}, volante {(m.Parts.Steering != null ? "sim" : "não")}.");
            return code;
        }

        internal static int New(string kind, string folder)
        {
            if (kind != "onibus") { Console.WriteLine($"\"{kind}\" ainda não tem esqueleto; só onibus (mapa, prefabs e veiculos chegam nas próximas etapas)."); return 1; }
            if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()) { Console.WriteLine($"A pasta {folder} já existe e não está vazia."); return 1; }
            Directory.CreateDirectory(folder);
            var name = Path.GetFileName(Path.GetFullPath(folder).TrimEnd('\\', '/'));
            var id = "autor." + new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
            File.WriteAllText(Path.Combine(folder, PackageFile.FileName), Templates.Bus(id, name), new UTF8Encoding(false));
            Console.WriteLine($"Criado {Path.Combine(folder, PackageFile.FileName)}.");
            Console.WriteLine("Próximo passo: exporte o modelo como modelo.glb nesta pasta (nós com os nomes do jogo: _wheel_fl_, _wheel_fr_, _wheel_rl_, _wheel_rr_, _steering_wheel_, _rdoor_1x1_...) e rode extra build.");
            return 0;
        }
    }

    internal static class Templates
    {
        internal static string Bus(string id, string name) => $@"# Pacote do PBSLoaderExtra. Esquema: docs/schemas/pacote.schema.json (autocompletar no VS Code com o Taplo).
# Coordenadas do jogo: x para a direita do ônibus, y para cima, z para a frente; o chão é y = 0.

id = ""{id}""
nome = ""{name}""
autor = ""autor""
versao = ""1.0.0""
tipo = ""onibus""
sdkMinimo = ""2.2""
extraMinimo = ""0.1""

[modelo]
arquivo = ""modelo.glb""
frente = ""+z""          # +z: padrão do glTF (Blender com a frente no -Y)

[chassi]
template = ""4x2""
massaKg = 11000
motor = ""padrao""

[rodas]
massaKg = 90
suspensaoM = 0.8

[volante]
inclinacaoGraus = -20
voltasTotais = 2.5

[portas.dianteira]
lado = ""direito""
numero = 1
entrada = true
saida = false

[texturas]
tamanhoMaximo = 2048
anisotropia = 8
";
    }
}
