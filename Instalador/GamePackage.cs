using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PbsuLoader
{
    /// <summary>
    /// O zip oficial do jogo, em "jogo.pacote" do catálogo. Os endereços são tentados em ordem; tamanho e SHA-256
    /// dizem se o que chegou é o arquivo certo, venha de onde vier.
    /// </summary>
    sealed class GamePackage
    {
        public IReadOnlyList<string> Urls { get; private set; }
        public long Size { get; private set; }
        public long ExtractedSize { get; private set; }
        public string Sha256 { get; private set; }
        /// <summary>Pasta do zip que tem o executável do jogo.</summary>
        public string GameFolder { get; private set; }

        public GamePackage(IEnumerable<string> urls, long size, long extractedSize, string sha256, string gameFolder)
        {
            Urls = urls.ToList();
            Size = size;
            ExtractedSize = extractedSize;
            Sha256 = sha256;
            GameFolder = gameFolder;
        }

        /// <summary>Folga para o MelonLoader, os mods e o que o MelonLoader gera na primeira abertura.</summary>
        internal const long ExtraSpace = 500L * 1024 * 1024;
        internal const string PartialExtension = ".parcial";

        /// <summary>Espaço que uma instalação do zero ocupa no pior momento: o zip e o jogo extraído ao mesmo tempo.</summary>
        public long TotalSpace => Size + ExtractedSize + ExtraSpace;

        // O nome leva o SHA-256: se o catálogo trocar de versão, o parcial antigo não é emendado com o zip novo.
        internal string PartialPathIn(string work) => Path.Combine(work, "jogo-" + Sha256.Substring(0, 12).ToLowerInvariant() + PartialExtension);

        /// <summary>Bytes já baixados de uma instalação interrompida em <paramref name="folder"/>.</summary>
        public long DownloadedAt(string folder)
        {
            var partial = new FileInfo(PartialPathIn(GameInstaller.WorkFolderOf(folder)));
            return partial.Exists ? Math.Min(partial.Length, Size) : 0;
        }

        /// <summary>Null quando o catálogo não tem o pacote ou ele está incompleto: o launcher só não oferece o download.</summary>
        public static GamePackage From(object json)
        {
            var urls = Json.Lista(json, "urls").OfType<string>().Where(IsHttps).ToList();
            long size = Json.LongValue(json, "tamanho"), extractedSize = Json.LongValue(json, "tamanho_extraido");
            string sha256 = Json.Texto(json, "sha256", ""), gameFolder = Json.Texto(json, "pasta", "");
            bool complete = urls.Count > 0 && size > 0 && extractedSize > 0
                && sha256.Length == 64 && sha256.All(Uri.IsHexDigit) && IsFolderName(gameFolder);
            return complete ? new GamePackage(urls, size, extractedSize, sha256, gameFolder) : null;
        }

        static bool IsHttps(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

        static bool IsFolderName(string name)
            => name.Length > 0 && !name.StartsWith(".") && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }
}
