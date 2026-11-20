using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Extra.Format
{
    internal sealed class PackageFile
    {
        internal const string FileName = "pacote.toml";

        internal string Folder;
        internal TomlDocument Document;
        internal string Id, Name, Version, Type, SdkMin, ExtraMin;
        internal string ModelFile, Front;

        internal DiagnosticList Diagnostics => Document.Diagnostics;

        internal static PackageFile Load(string folder)
        {
            var path = Path.Combine(folder, FileName);
            string text;
            try { text = File.ReadAllText(path); }
            catch (Exception e)
            {
                var d = new TomlDocument { File = FileName, Schema = PackageSchema.Package };
                d.Diagnostics.Error(FileName, 0, "não foi possível abrir: " + e.Message);
                return From(folder, d);
            }
            return From(folder, TolerantToml.Load(text, FileName, PackageSchema.Package));
        }

        static readonly Regex IdRx = new("^[a-z0-9][a-z0-9.\\-]*[a-z0-9]$", RegexOptions.Compiled);

        static PackageFile From(string folder, TomlDocument d)
        {
            var p = new PackageFile { Folder = folder, Document = d };
            // Raiz com erro: o pacote ainda carrega, identificado pela pasta, para o ônibus nunca cair por causa dele.
            p.Id = d.Text("", "id") ?? Path.GetFileName(folder.TrimEnd('\\', '/')).ToLowerInvariant();
            if (d.Has("", "id") && !IdRx.IsMatch(p.Id))
                d.Diagnostics.Warning(PackageFile.FileName, d.LineOf("", "id"), $"o id \"{p.Id}\" tem caracteres fora do padrão",
                    "Use só letras minúsculas, números, ponto e hífen, como fulano.torino2014.");
            p.Name = d.Text("", "nome") ?? p.Id;
            p.Version = d.Text("", "versao");
            p.Type = d.Text("", "tipo");
            p.SdkMin = d.Text("", "sdkMinimo");
            p.ExtraMin = d.Text("", "extraMinimo");
            p.ModelFile = d.Text("modelo", "arquivo");
            p.Front = d.Text("modelo", "frente");
            return p;
        }

        /// <summary>Caminho de um arquivo do pacote, ou null se ele sair da pasta (DESENHO 12).</summary>
        internal string Resolve(string relative)
        {
            if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) return null;
            var root = Path.GetFullPath(Folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(Path.Combine(root, relative));
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
        }
    }
}
