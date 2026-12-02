using System;
using System.IO;

namespace PBSLoaderCommonExtra.Tests.Manifest;

internal sealed class PackageFolder : IDisposable
{
    public const string ValidManifest = """
        formato = 1
        id = "onibus-teste"
        nome = "Ônibus Teste"
        autor = "Fulano"
        versao = "1.0.0"

        [modelo]
        arquivo = "modelo.glb"

        [chassi]
        tipo = "rigido"
        massa_kg = 11000

        [rodas]
        raio_m = 0.52
        dianteira_esquerda = "Roda.DE"
        dianteira_direita = "Roda.DD"
        traseira_esquerda = "Roda.TE"
        traseira_direita = "Roda.TD"

        [volante]
        no = "Volante"

        [[portas]]
        lado = "direito"
        folhas = ["Porta1.A", "Porta1.B"]
        uso = "entrada"

        [[portas]]
        lado = "direito"
        folhas = ["Porta2"]
        uso = "saida"

        [bancos]
        prefixo = "Banco"
        """;

    public PackageFolder(bool withModel = true)
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "extra-teste-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
        if (withModel) File.WriteAllBytes(System.IO.Path.Combine(Path, "modelo.glb"), new byte[] { 0x67, 0x6C, 0x54, 0x46 });
    }

    public string Path { get; }

    public void WriteManifest(string text) => File.WriteAllText(System.IO.Path.Combine(Path, "pacote.toml"), text);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); }
        catch (IOException) { }
    }
}
