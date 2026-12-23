using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PbsuLoader
{
    /// <summary>JSON do launcher na pasta do jogo: uma queda de energia deixa o arquivo antigo ou o novo, nunca metade.</summary>
    static class SafeFile
    {
        public static void WriteJson(string file, IDictionary<string, object> content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string partial = file + ".novo";
            using (var stream = new FileStream(partial, FileMode.Create, FileAccess.Write))
            {
                var bytes = new UTF8Encoding(false).GetBytes(Json.Escrever(new SortedDictionary<string, object>(content, StringComparer.OrdinalIgnoreCase)) + "\n");
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            if (File.Exists(file)) File.Replace(partial, file, null);
            else File.Move(partial, file);
        }

        /// <summary>Null se o arquivo não existir ou não der para entender: nenhum deles vale impedir o jogo de abrir.</summary>
        public static Dictionary<string, object> ReadJson(string file)
        {
            if (!File.Exists(file)) return null;
            try { return Json.Ler(File.ReadAllText(file, Encoding.UTF8)) as Dictionary<string, object>; }
            catch (FormatException) { return null; }
        }
    }
}
