using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace PbsuLoader
{
    /// <summary>O launcher na pasta do jogo e o atalho que atualiza os mods e abre o jogo.</summary>
    static class GameShortcut
    {
        internal const string PlayArgument = "--jogar";
        const int MaxText = 1024;
        const string LauncherFile = "PbsuLoader.exe", ShortcutFile = "PBSLoader.lnk";

        public static string PathIn(string desktop) => Path.Combine(desktop, ShortcutFile);

        /// <summary>Copia o launcher para a pasta do jogo e aponta o atalho para a cópia, que pode ficar lá quando o download for apagado.</summary>
        public static void Create(string launcher, string game, string desktop)
        {
            string installed = InstallLauncher(launcher, game);
            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(installed);
                link.SetArguments(ArgumentsFor(game));
                link.SetWorkingDirectory(game);
                link.SetDescription("PBSLoader");
                ((IPersistFile)link).Save(PathIn(desktop), true);
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }

        /// <summary>Há um atalho que abre o jogo desta pasta? Um que ficou apontando para outra não conta.</summary>
        public static bool OpensGame(string desktop, string game)
        {
            if (!File.Exists(PathIn(desktop))) return false;
            var link = (IShellLinkW)new ShellLink();
            try
            {
                ((IPersistFile)link).Load(PathIn(desktop), 0);
                StringBuilder target = new StringBuilder(MaxText), arguments = new StringBuilder(MaxText);
                link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
                link.GetArguments(arguments, arguments.Capacity);
                string installed = Path.Combine(game, LauncherFile);
                return File.Exists(installed) && string.Equals(target.ToString(), installed, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(arguments.ToString(), ArgumentsFor(game), StringComparison.OrdinalIgnoreCase);
            }
            catch (COMException) { return false; }
            finally { Marshal.FinalReleaseComObject(link); }
        }

        static string ArgumentsFor(string game) => AutoAtualizacao.CommandLine(new[] { PlayArgument, game });

        internal static string InstallLauncher(string launcher, string game)
        {
            string target = Path.Combine(game, LauncherFile);
            if (string.Equals(Path.GetFullPath(launcher), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase) || !IsOlder(target, launcher)) return target;
            // Só o conteúdo: o Copy levaria junto a marca de "baixado da internet", e o Windows pediria confirmação a cada
            // clique no atalho de um programa que o jogador já autorizou.
            File.WriteAllBytes(target, File.ReadAllBytes(launcher));
            return target;
        }

        static bool IsOlder(string installed, string launcher)
        {
            if (!File.Exists(installed)) return true;
            var version = Versoes.Ler(FileVersionInfo.GetVersionInfo(installed).FileVersion);
            return version == null || version < Versoes.Ler(FileVersionInfo.GetVersionInfo(launcher).FileVersion);
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink { }

        // A ordem dos métodos é a da interface do Windows; os que o launcher não usa só ocupam o lugar.
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr findData, uint flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder folder, int size);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int size);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int command);
            void SetShowCmd(int command);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr window, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }
    }
}
