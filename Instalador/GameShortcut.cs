using System;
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

        /// <summary>Onde fica o launcher instalado junto do jogo.</summary>
        public static string LauncherIn(string game) => Path.Combine(game, LauncherFile);

        public static string PathIn(string desktop) => Path.Combine(desktop, ShortcutFile);

        /// <summary>Cria o atalho que abre o jogo de <paramref name="game"/> por <paramref name="launcher"/>.</summary>
        public static void Create(string launcher, string game, string desktop)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(launcher);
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
                return File.Exists(target.ToString()) && string.Equals(arguments.ToString(), ArgumentsFor(game), StringComparison.OrdinalIgnoreCase);
            }
            catch (COMException) { return false; }
            finally { Marshal.FinalReleaseComObject(link); }
        }

        static string ArgumentsFor(string game) => AutoAtualizacao.CommandLine(new[] { PlayArgument, game });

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
