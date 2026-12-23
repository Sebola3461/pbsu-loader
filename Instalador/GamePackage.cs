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
