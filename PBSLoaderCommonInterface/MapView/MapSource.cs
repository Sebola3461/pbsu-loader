using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PBSLoaderCommonInterface.MapView
{
    /// <summary>
    /// Arquivos de um mapa de mod que entram no desenho: os modelos de cada tile e a pasta de texturas. RouteMarkers são os
    /// nomes, sem o número final, dos objetos que só marcam rotas de carros, pedestres e trens e pontos de ônibus.
    /// </summary>
    internal sealed record MapSource(string Name, IReadOnlyList<string> Models, string TexturesFolder, IReadOnlySet<string> RouteMarkers)
    {
        static readonly string[] RouteFolders = { "aivehicles", "aipeople", "aitrains", "busstops" };

        const string DescriptorSuffix = ".map.txt";

        /// <summary>Lê <c>&lt;nome&gt;.map.txt</c>; null quando o mapa não é de mod ou não tem modelos.</summary>
        internal static MapSource Find(string mapsFolder, string mapName)
        {
            string name = mapName.EndsWith(DescriptorSuffix, StringComparison.OrdinalIgnoreCase) ? mapName[..^DescriptorSuffix.Length] : mapName;
            string descriptor = ResolveInside(mapsFolder, name + DescriptorSuffix);
            if (descriptor == null || !File.Exists(descriptor)) return null;
            Dictionary<string, string> settings = ReadSettings(descriptor);
            string baseFolder = ResolveInside(mapsFolder, settings.GetValueOrDefault("baseDir", name));
            if (baseFolder == null) return null;
            string tiles = Path.Combine(baseFolder, "tiles");
            if (!Directory.Exists(tiles)) return null;
            string[] tileFolders = Directory.GetDirectories(tiles);
            string[] models = tileFolders
                .SelectMany(tile => Directory.GetFiles(tile, "*.3ds"))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            string textures = ResolveInside(baseFolder, settings.GetValueOrDefault("textures", "textures"));
            return models.Length == 0 ? null : new MapSource(name, models, textures, ReadRouteMarkers(tileFolders));
        }

        static HashSet<string> ReadRouteMarkers(IEnumerable<string> tileFolders)
        {
            var markers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in tileFolders.SelectMany(tile => RouteFolders.Select(route => Path.Combine(tile, route))).Where(Directory.Exists))
                foreach (string route in Directory.GetFiles(folder, "*.txt"))
                    if (ReadSettings(route).TryGetValue("prefix", out string prefix)) markers.Add(prefix);
            return markers;
        }

        /// <summary>O objeto é um marcador (<c>&lt;prefixo&gt;</c> ou <c>&lt;prefixo&gt;.NNN</c>), que o jogo esconde.</summary>
        internal bool IsRouteMarker(string objectName)
        {
            int dot = objectName.LastIndexOf('.');
            bool numbered = dot > 0 && dot < objectName.Length - 1 && objectName.AsSpan(dot + 1).Trim("0123456789").IsEmpty;
            return RouteMarkers.Contains(numbered ? objectName[..dot] : objectName);
        }

        static Dictionary<string, string> ReadSettings(string descriptor)
        {
            var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadLines(descriptor))
            {
                int equals = line.IndexOf('=');
                if (equals <= 0) continue;
                string value = line[(equals + 1)..].Trim();
                if (value.Length > 0) settings.TryAdd(line[..equals].Trim(), value);
            }
            return settings;
        }

        // O mapa pode ter vindo de outro jogador: o caminho do arquivo não pode sair da pasta de mods.
        static string ResolveInside(string root, string relative)
        {
            string fullRoot = Path.GetFullPath(root);
            string full;
            try { full = Path.GetFullPath(Path.Combine(fullRoot, relative)); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
            return full.StartsWith(Path.TrimEndingDirectorySeparator(fullRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? full : null;
        }
    }
}
