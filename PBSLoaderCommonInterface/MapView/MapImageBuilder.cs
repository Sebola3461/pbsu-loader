using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using PBSLoaderCommonInterface.Garagem;

namespace PBSLoaderCommonInterface.MapView
{
    /// <summary>Monta a vista de cima de um mapa de mod direto dos arquivos, sem depender do que o jogo carregou.</summary>
    internal static class MapImageBuilder
    {
        const int MaximumPixels = 4096 * 4096;
        const int MaximumSide = 8192;
        const float FinestMetresPerPixel = 0.5f;
        const float MarginMetres = 50f;
        const float OpaqueEnough = 0.5f;
        internal static readonly (byte R, byte G, byte B) Background = (24, 28, 33);
        // Traçado das linhas, áreas invisíveis e objetos que o jogo sorteia a cada partida.
        static readonly string[] HiddenNames = { "gps", "trigger", "entrypoint", "_rand_" };

        internal static MapImage Build(MapSource source, int workers, Action<string> log, CancellationToken cancellation)
        {
            var extent = new DetailExtent();
            // O mesmo nome de material pode ter outra aparência em outro arquivo.
            var models = source.Models.Select(path => Survey(path, source, extent, cancellation)).ToArray();
            if (extent.Find() is not { } detailed) return null;

            MapBounds bounds = detailed.Expand(MarginMetres);
            float metresPerPixel = MetresPerPixel(bounds);
            var textures = new MapTextures(source.TexturesFolder);
            textures.Load(models.SelectMany(model => model.Materials.Values.Select(m => (m, model.Coverage.MetresPerTexture(m.nome) / metresPerPixel))), workers, cancellation);
            if (textures.Unreadable.Count > 0) log($"mapa \"{source.Name}\": texturas sem leitor, com a cor do material: {string.Join(", ", textures.Unreadable)}");

            var rasterizer = new TopViewRasterizer(bounds, metresPerPixel, Background);
            foreach ((string path, Dictionary<string, Material3DS> materials, _) in models)
                Modelo3DS.ReadSequentially(path, o => Draw(rasterizer, source, o, materials, textures), cancellation);
            return rasterizer.ToImage();
        }

        internal static float MetresPerPixel(MapBounds bounds) =>
            MathF.Max(FinestMetresPerPixel, MathF.Max(MathF.Sqrt(bounds.Width * bounds.Depth / MaximumPixels), MathF.Max(bounds.Width, bounds.Depth) / MaximumSide));

        static bool IsSeeThrough(Material3DS material) => material?.transparencia > OpaqueEnough;

        static bool IsHidden(MapSource source, string name) =>
            Array.Exists(HiddenNames, hidden => name.Contains(hidden, StringComparison.OrdinalIgnoreCase)) || source.IsRouteMarker(name);

        static (string Path, Dictionary<string, Material3DS> Materials, MaterialCoverage Coverage) Survey(string path, MapSource source, DetailExtent extent, CancellationToken cancellation)
        {
            var coverage = new MaterialCoverage();
            var extents = new Dictionary<string, DetailExtent>();
            Modelo3DS model = Modelo3DS.ReadSequentially(path, part =>
            {
                if (IsHidden(source, part.nome)) return;
                foreach ((string name, int[] triangles) in part.partes)
                {
                    if (!extents.TryGetValue(name ?? "", out DetailExtent surface)) extents[name ?? ""] = surface = new DetailExtent();
                    surface.Add(part.pos, triangles);
                }
                coverage.Add(part);
            }, cancellation);
            foreach ((string name, DetailExtent surface) in extents)
                if (!IsSeeThrough(model.materiais.GetValueOrDefault(name))) extent.Merge(surface);
            return (path, model.materiais, coverage);
        }

        static void Draw(TopViewRasterizer rasterizer, MapSource source, Objeto3DS part, Dictionary<string, Material3DS> materials, MapTextures textures)
        {
            if (IsHidden(source, part.nome)) return;
            foreach ((string name, int[] triangles) in part.partes)
            {
                Material3DS material = name == null ? null : materials.GetValueOrDefault(name);
                if (IsSeeThrough(material)) continue;
                rasterizer.Draw(part.pos, part.uv, triangles, textures.PaintOf(material));
            }
        }
    }
}
