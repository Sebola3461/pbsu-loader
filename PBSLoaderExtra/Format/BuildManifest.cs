using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Extra.Format
{
    /// <summary>
    /// gerado/build.json: o que o extra build produziu e os hashes. O runtime só usa o GLB sem imagens e as texturas
    /// comprimidas quando o hash do GLB do jogo bate com <see cref="GameGlbSha256"/>; senão o jogo carrega o GLB
    /// completo pelo Piglet (texturas sem compressão). As chaves do arquivo ficam em português, como as do pacote.
    /// </summary>
    internal sealed class BuildManifest
    {
        internal const string FileName = "build.json";
        internal const string OutputFolder = "gerado";
        internal const int CurrentFormat = 1;

        [JsonPropertyName("formato")] public int Format { get; set; } = CurrentFormat;
        [JsonPropertyName("extraVersao")] public string ExtraVersion { get; set; }
        [JsonPropertyName("pacoteId")] public string PackageId { get; set; }
        [JsonPropertyName("pacoteVersao")] public string PackageVersion { get; set; }
        [JsonPropertyName("geradoEm")] public string GeneratedAt { get; set; }
        [JsonPropertyName("fonteGlb")] public string SourceGlb { get; set; }
        [JsonPropertyName("fonteGlbSha256")] public string SourceGlbSha256 { get; set; }
        [JsonPropertyName("pacoteTomlSha256")] public string PackageTomlSha256 { get; set; }
        [JsonPropertyName("glbDoJogo")] public string GameGlb { get; set; }
        [JsonPropertyName("glbDoJogoSha256")] public string GameGlbSha256 { get; set; }
        [JsonPropertyName("semImagensGlb")] public string StrippedGlb { get; set; }
        [JsonPropertyName("semImagensSha256")] public string StrippedGlbSha256 { get; set; }
        [JsonPropertyName("texturas")] public List<BuiltTexture> Textures { get; set; } = new();

        static readonly JsonSerializerOptions Options = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

        internal string ToJson() => JsonSerializer.Serialize(this, Options);
        internal static BuildManifest Read(string path) => JsonSerializer.Deserialize<BuildManifest>(File.ReadAllText(path), Options);
    }

    internal sealed class BuiltTexture
    {
        [JsonPropertyName("imagem")] public int Image { get; set; }
        [JsonPropertyName("arquivo")] public string File { get; set; }      // relativo à pasta gerado/
        [JsonPropertyName("sha256")] public string Sha256 { get; set; }
        [JsonPropertyName("formato")] public string Format { get; set; }    // BC7 ou BC5
        [JsonPropertyName("srgb")] public bool Srgb { get; set; }
        [JsonPropertyName("largura")] public int Width { get; set; }
        [JsonPropertyName("altura")] public int Height { get; set; }
        [JsonPropertyName("mips")] public int Mips { get; set; }
        [JsonPropertyName("usos")] public List<TextureUse> Uses { get; set; } = new();
    }

    internal sealed class TextureUse
    {
        [JsonPropertyName("material")] public string Material { get; set; }
        [JsonPropertyName("propriedade")] public string Property { get; set; }  // propriedade do shader do Piglet (_baseColorTexture...)
    }
}
