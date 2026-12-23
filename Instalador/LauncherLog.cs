using System;
using System.IO;
using System.Text;

namespace PbsuLoader
{
    /// <summary>Registro da sessão num arquivo que o jogador pode mandar para o suporte. Recomeça a cada abertura.</summary>
    sealed class LauncherLog
    {
        readonly object _lock = new object();
        bool _started;

        public string FilePath { get; }

        public LauncherLog(string filePath) { FilePath = filePath; }

        public static LauncherLog Default() => new LauncherLog(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "pbsu-loader", "launcher.log"));

        /// <summary>Falha ao gravar o registro não interrompe a instalação.</summary>
        public void Write(string line)
        {
            string text = DateTime.Now.ToString("HH:mm:ss") + " " + line + Environment.NewLine;
            lock (_lock)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    if (_started) File.AppendAllText(FilePath, text, Encoding.UTF8);
                    else File.WriteAllText(FilePath, text, Encoding.UTF8);
                    _started = true;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
        }
    }
}
