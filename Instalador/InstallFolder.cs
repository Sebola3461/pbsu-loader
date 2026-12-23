using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PbsuLoader
{
    struct DriveOption
    {
        public string Root, Format;
        public long Free;
    }

    /// <summary>Onde instalar o jogo: a sugestão inicial e o que fazer com a pasta que o jogador apontou.</summary>
    static class InstallFolder
    {
        internal const string DefaultName = "PBSLoader";

        /// <summary>O disco do Windows, se o jogo couber nele; senão, o disco interno com mais espaço.</summary>
        public static string Suggest(IEnumerable<DriveOption> drives, string systemRoot, long required, long largestFile)
        {
            var usable = drives.Where(d => DiskSpace.FitsInFormat(d.Format, largestFile)).OrderByDescending(d => d.Free).ToList();
            var fitting = usable.Where(d => d.Free >= required).ToList();
            string root = fitting.Any(d => IsSame(d.Root, systemRoot)) ? systemRoot
                : (fitting.Count > 0 ? fitting : usable).Select(d => d.Root).FirstOrDefault() ?? systemRoot;
            return Path.Combine(root, DefaultName);
        }

        static bool IsSame(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        public static List<DriveOption> FixedDrives()
        {
            var found = new List<DriveOption>();
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
            {
                try { found.Add(new DriveOption { Root = drive.Name, Format = drive.DriveFormat, Free = drive.AvailableFreeSpace }); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // disco bloqueado ou sem mídia: não é opção
            }
            return found;
        }

        /// <summary>
        /// Pasta vazia ou nova vale como está. Raiz de disco ou pasta com arquivos ganha uma subpasta: a que já tiver o
        /// jogo, se <paramref name="isGame"/> a reconhecer, ou a primeira livre.
        /// </summary>
        public static string From(string picked, Func<string, bool> isGame)
        {
            bool isRoot = Path.GetDirectoryName(Path.GetFullPath(picked)) == null;
            return isRoot || HasContent(picked) ? FirstUsable(Path.Combine(picked, DefaultName), isGame) : picked;
        }

        /// <summary><paramref name="folder"/> ou, se ela tiver outros arquivos, o mesmo nome com um número.</summary>
        public static string FirstUsable(string folder, Func<string, bool> isGame)
        {
            string candidate = folder;
            for (int number = 2; HasContent(candidate) && !isGame(candidate); number++) candidate = folder + " " + number;
            return candidate;
        }

        static bool HasContent(string folder) => Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();
    }
}
