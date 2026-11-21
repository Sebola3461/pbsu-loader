using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Extra.Format;

namespace Extra.Cli.Build
{
    /// <summary>ORM que o build monta: oclusão no R, rugosidade no G, metal no B (contrato-materiais).</summary>
    internal sealed class OrmJob
    {
        internal int Occlusion = -1, MetalRough = -1;
        internal string File;
    }

    internal sealed class ExtraTextureJob
    {
        internal string SourcePath, File;
        internal ImageRole Role;
    }

    /// <summary>
    /// Materiais do GLB vistos pelos shaders do Extra: fatores do glTF, encaixes de textura e o que o materiais.toml pede
    /// de imagem. O que é só número (cor, metal, verniz, nits...) o jogo lê direto do materiais.toml, sem novo build.
    /// </summary>
    internal sealed class MaterialPlan
    {
        internal readonly List<(BuiltMaterial Material, int Base, int MetalRough, int Occlusion, int Normal, int Emissive)> Materials = new();
        internal readonly Dictionary<int, bool> NormalDirectX = new();
        internal readonly List<OrmJob> Orm = new();
        internal readonly List<ExtraTextureJob> Extras = new();
        internal readonly Dictionary<string, (List<string> Layers, string Dirt, string Detail)> ExtraByMaterial = new(StringComparer.Ordinal);

        internal static MaterialPlan Build(PreparedModel m, TomlDocument mats, DiagnosticList d)
        {
            var plan = new MaterialPlan();
            var pkg = m.Package;
            bool defaultDx = pkg.Document.Bool("texturas", "normalDirectX");
            var names = new HashSet<string>(StringComparer.Ordinal);

            foreach (var mat in m.Glb.Items("materials").OfType<JsonObject>())
            {
                var name = mat["name"]?.GetValue<string>() ?? "";
                names.Add(name);
                var pbr = mat["pbrMetallicRoughness"] as JsonObject;
                var bm = new BuiltMaterial
                {
                    Name = name,
                    BaseColor = Floats(pbr?["baseColorFactor"], new float[] { 1, 1, 1, 1 }),
                    Metallic = Float(pbr?["metallicFactor"], 1),
                    Roughness = Float(pbr?["roughnessFactor"], 1),
                    Emissive = Floats(mat["emissiveFactor"], new float[] { 0, 0, 0 }),
                    AlphaMode = (mat["alphaMode"]?.GetValue<string>() ?? "OPAQUE") switch { "MASK" => "mascara", "BLEND" => "mistura", _ => "opaco" },
                    AlphaCutoff = Float(mat["alphaCutoff"], 0.5f),
                    NormalScale = Float(mat["normalTexture"]?["scale"], 1),
                    OcclusionStrength = Float(mat["occlusionTexture"]?["strength"], 1),
                    DoubleSided = mat["doubleSided"]?.GetValue<bool>() ?? false,
                };
                // O Blender grava a força de emissão nesta extensão (o emissiveFactor do glTF vai só até 1).
                float strength = Float(mat["extensions"]?["KHR_materials_emissive_strength"]?["emissiveStrength"], 1);
                for (int i = 0; i < 3; i++) bm.Emissive[i] *= strength;
                int baseImg = GlbTools.SlotImage(m.Glb, pbr?["baseColorTexture"]);
                int mrImg = GlbTools.SlotImage(m.Glb, pbr?["metallicRoughnessTexture"]);
                int occImg = GlbTools.SlotImage(m.Glb, mat["occlusionTexture"]);
                int nrmImg = GlbTools.SlotImage(m.Glb, mat["normalTexture"]);
                int emiImg = GlbTools.SlotImage(m.Glb, mat["emissiveTexture"]);
                plan.Materials.Add((bm, baseImg, mrImg, occImg, nrmImg, emiImg));

                bool dx = mats.Has(name, "normalDirectX") ? mats.Bool(name, "normalDirectX") : defaultDx;
                if (nrmImg >= 0)
                {
                    if (plan.NormalDirectX.TryGetValue(nrmImg, out var prev) && prev != dx)
                        d.Warning(MaterialSchema.FileName, mats.LineOf(name, "normalDirectX"),
                            $"o mapa normal do material \"{name}\" é usado por outro material com normalDirectX diferente",
                            "Vale o primeiro; use imagens separadas.");
                    else plan.NormalDirectX[nrmImg] = dx;
                }
                // Mesma imagem nos dois encaixes = já é um ORM (o que o Blender exporta); senão o build junta.
                if ((mrImg >= 0 || occImg >= 0) && !(mrImg >= 0 && mrImg == occImg)
                    && !plan.Orm.Any(o => o.Occlusion == occImg && o.MetalRough == mrImg))
                    plan.Orm.Add(new OrmJob { Occlusion = occImg, MetalRough = mrImg, File = $"texturas/orm_{plan.Orm.Count:00}.dds" });

                PlanExtras(plan, pkg, mats, name, d);
            }

            foreach (var section in mats.Sections.Keys.Where(k => k.Length > 0 && !names.Contains(k)))
                d.Warning(MaterialSchema.FileName, mats.Sections[section].Line, $"o GLB não tem o material \"{section}\" e a seção foi ignorada",
                    TolerantToml.Suggest(section, names));
            return plan;
        }

        static void PlanExtras(MaterialPlan plan, PackageFile pkg, TomlDocument mats, string name, DiagnosticList d)
        {
            if (!mats.SectionUsable(name) || !mats.Sections.ContainsKey(name)) return;
            var type = mats.Text(name, "tipo");
            var layers = new List<string>();
            var source = mats.TextList(name, "camadas");
            if (source.Length > 0 && type != "pintura")
                d.Warning(MaterialSchema.FileName, mats.LineOf(name, "camadas"), $"[{name}]: camadas só valem em tipo = \"pintura\"", "Foram ignoradas.");
            else
                for (int i = 0; i < source.Length; i++)
                {
                    if (i >= 4) { d.Warning(MaterialSchema.FileName, mats.LineOf(name, "camadas"), $"[{name}]: mais de 4 camadas", "As que passam de 4 foram ignoradas."); break; }
                    var f = Job(plan, pkg, mats, name, "camadas", source[i], ImageRole.Color, d);
                    if (f != null) layers.Add(f);
                }
            string dirt = type == "vidro" ? Job(plan, pkg, mats, name, "sujeiraMapa", mats.Text(name, "sujeiraMapa"), ImageRole.Color, d) : null;
            string detail = type == "plastico" ? Job(plan, pkg, mats, name, "detalhe", mats.Text(name, "detalhe"), ImageRole.Normal, d) : null;
            plan.ExtraByMaterial[name] = (layers, dirt, detail);
        }

        static string Job(MaterialPlan plan, PackageFile pkg, TomlDocument mats, string material, string key, string rel, ImageRole role, DiagnosticList d)
        {
            if (string.IsNullOrWhiteSpace(rel)) return null;
            var full = pkg.Resolve(rel);
            if (full == null || !File.Exists(full))
            {
                d.Error(MaterialSchema.FileName, mats.LineOf(material, key), $"[{material}] {key}: \"{rel}\" não existe na pasta do pacote", "A textura foi ignorada.");
                return null;
            }
            var existing = plan.Extras.FirstOrDefault(e => string.Equals(e.SourcePath, full, StringComparison.OrdinalIgnoreCase) && e.Role == role);
            if (existing != null) return existing.File;
            var job = new ExtraTextureJob { SourcePath = full, Role = role, File = $"texturas/extra_{plan.Extras.Count:00}_{GlbTools.Name(role).Replace(' ', '_')}.dds" };
            plan.Extras.Add(job);
            return job.File;
        }

        static float Float(JsonNode n, float def) => n is JsonValue v && v.TryGetValue<double>(out var x) ? (float)x : def;

        static float[] Floats(JsonNode n, float[] def)
        {
            if (n is not JsonArray a || a.Count != def.Length) return def;
            var r = new float[a.Count];
            for (int i = 0; i < a.Count; i++) r[i] = Float(a[i], def[i]);
            return r;
        }

        /// <summary>Junta oclusão (R) e metal/rugosidade (G, B) numa imagem RGBA; o que faltar vale 1 (os fatores multiplicam).</summary>
        internal static (byte[] Rgba, int Width, int Height) CombineOrm(GlbFile glb, OrmJob job)
        {
            var mr = job.MetalRough >= 0 ? TextureCompressor.Decode(GlbTools.ImageBytes(glb, job.MetalRough)) : null;
            var occ = job.Occlusion >= 0 ? TextureCompressor.Decode(GlbTools.ImageBytes(glb, job.Occlusion)) : null;
            var size = mr ?? occ;
            int w = size.Width, h = size.Height;
            var o = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    o[i] = occ == null ? (byte)255 : occ.Data[((y * occ.Height / h) * occ.Width + x * occ.Width / w) * 4];
                    o[i + 1] = mr == null ? (byte)255 : mr.Data[i + 1];
                    o[i + 2] = mr == null ? (byte)255 : mr.Data[i + 2];
                    o[i + 3] = 255;
                }
            return (o, w, h);
        }
    }
}
