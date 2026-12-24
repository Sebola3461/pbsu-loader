using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PBSLoaderCommonInterface.Garagem;

namespace PBSLoaderCommonInterface.MapView
{
    /// <summary>
    /// Textura de cada material do mapa. O exportador costuma emendar o nome do arquivo no nome do material
    /// (<c>grama.001grama.png.001</c>), então a procura é pelo arquivo da pasta que aparece dentro do nome.
    /// </summary>
    internal sealed class MapTextures
    {
        const int SmallestSide = 128;
        const int LargestSide = 2048;
        const long DefaultMemoryBudget = 128L << 20;

        readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
        readonly string[] _namesByLength;
        readonly Dictionary<Material3DS, SurfacePaint> _paints = new();

        readonly long _memoryBudget;

        /// <summary>Com o limite de memória atingido, as texturas seguintes entram no menor tamanho.</summary>
        internal MapTextures(string folder, long memoryBudget = DefaultMemoryBudget)
        {
            _memoryBudget = memoryBudget;
            if (folder != null && Directory.Exists(folder))
                foreach (string file in Directory.GetFiles(folder))
                    if (IsImage(file)) _files.TryAdd(Path.GetFileName(file), file);
            _namesByLength = _files.Keys.OrderByDescending(name => name.Length).ToArray();
        }

        static bool IsImage(string file) => Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".tga";

        internal string FindFile(string materialName, string textureName)
        {
            if (textureName != null && _files.TryGetValue(Path.GetFileName(textureName), out string exact)) return exact;
            string found = _namesByLength.FirstOrDefault(name => materialName.Contains(name, StringComparison.OrdinalIgnoreCase))
                ?? _namesByLength.FirstOrDefault(name => materialName.Equals(Path.GetFileNameWithoutExtension(name), StringComparison.OrdinalIgnoreCase));
            return found == null ? null : _files[found];
        }

        /// <summary>Arquivos que o leitor não abre (JPEG e PNG entrelaçado); a superfície fica com a cor do material.</summary>
        internal IReadOnlyCollection<string> Unreadable { get; private set; } = Array.Empty<string>();

        /// <summary>Lê a textura de cada material no tamanho pedido pelos pixels do mapa que uma repetição dela ocupa.</summary>
        internal void Load(IEnumerable<(Material3DS Material, float Pixels)> materials, int workers, CancellationToken cancellation)
        {
            var requests = materials.Select(m => (m.Material, m.Pixels, File: FindFile(m.Material.nome, m.Material.textura))).ToArray();
            var images = new Dictionary<string, ImagemRgba>(StringComparer.OrdinalIgnoreCase);
            var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation };
            var files = requests.Where(r => r.File != null).GroupBy(r => r.File, r => r.Pixels, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(file => file.Max()).ToArray();
            long used = 0;
            Parallel.ForEach(files, options, file =>
            {
                int side = Interlocked.Read(ref used) < _memoryBudget ? SideFor(file.Max()) : SmallestSide;
                ImagemRgba image = Imagem.Carregar(file.Key, side, useDiskCache: false);
                if (image?.dados == null) return;
                Interlocked.Add(ref used, image.dados.Length);
                lock (images) images[file.Key] = image;
            });
            Unreadable = files.Where(file => !images.ContainsKey(file.Key)).Select(file => Path.GetFileName(file.Key)).ToArray();
            foreach ((Material3DS material, _, string file) in requests)
                _paints[material] = new SurfacePaint(file != null ? images.GetValueOrDefault(file) : null, ToByte(material.r), ToByte(material.g), ToByte(material.b));
        }

        static int SideFor(float pixels)
        {
            int side = SmallestSide;
            while (side < pixels && side < LargestSide) side *= 2;
            return side;
        }

        internal SurfacePaint PaintOf(Material3DS material) =>
            material != null && _paints.TryGetValue(material, out SurfacePaint paint) ? paint : new SurfacePaint(null, 128, 128, 128);

        static byte ToByte(float channel) => (byte)(Math.Clamp(channel, 0f, 1f) * 255f);
    }
}
