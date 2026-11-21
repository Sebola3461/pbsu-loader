using System;
using System.IO;

namespace Extra.Format
{
    internal static class MaterialFile
    {
        /// <summary>materiais.toml do pacote; ausente é um documento vazio (todo material fica no PBR do GLB).</summary>
        internal static TomlDocument Load(string packageFolder)
        {
            var path = Path.Combine(packageFolder, MaterialSchema.FileName);
            if (!File.Exists(path)) return new TomlDocument { File = MaterialSchema.FileName, Schema = MaterialSchema.Materials };
            try { return TolerantToml.Load(File.ReadAllText(path), MaterialSchema.FileName, MaterialSchema.Materials); }
            catch (IOException e)
            {
                var d = new TomlDocument { File = MaterialSchema.FileName, Schema = MaterialSchema.Materials };
                d.Diagnostics.Error(MaterialSchema.FileName, 0, "não foi possível abrir: " + e.Message);
                return d;
            }
        }
    }
}
