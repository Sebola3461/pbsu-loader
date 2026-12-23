using System;
using System.Collections.Generic;
using System.Threading;

namespace PbsuLoader.Testes
{
    sealed class FakeLauncherServices : ILauncherServices
    {
        public readonly List<string> Calls = new List<string>();
        public readonly List<string> LogLines = new List<string>();
        public string InstalledGame;
        public readonly HashSet<string> GameFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public bool GameRunning;
        public FolderSpace Space = new FolderSpace { Required = 10L << 30, PackageSize = 5L << 30, Available = 100L << 30 };
        public Queue<SetupStatus> Statuses = new Queue<SetupStatus>();
        public Action<Action<GameInstallProgress>, CancellationToken> OnInstall = (progress, cancel) => { };
        public Action OnApply = () => { };
        public Func<Catalogo> OnLoadCatalog = () => new Catalogo();

        public static SetupStatus Complete() => new SetupStatus { GameVersion = "307", MelonInstalled = true };
        public static SetupStatus MissingMelon() => new SetupStatus { GameVersion = "307", NeedsMelon = true, FirstLaunchPending = true };

        public void Log(string line) => LogLines.Add(line);
        public Catalogo LoadCatalog() => OnLoadCatalog();
        public string FindGame(Catalogo catalog) => InstalledGame;
        public bool IsGameFolder(Catalogo catalog, string folder) => GameFolders.Contains(folder);
        public bool IsGameRunning(Catalogo catalog, string folder) => GameRunning;
        public string SuggestFolder(Catalogo catalog) => @"C:\Proton Bus Simulator";
        public FolderSpace SpaceFor(Catalogo catalog, string folder) => Space;

        public void InstallGame(Catalogo catalog, string folder, string playerZip, Action<GameInstallProgress> onProgress, CancellationToken cancel)
        {
            Calls.Add("install " + folder + (playerZip == null ? "" : " from " + playerZip));
            OnInstall(onProgress, cancel);
        }

        public SetupStatus CheckSetup(Catalogo catalog, string folder)
        {
            Calls.Add("check " + folder);
            return Statuses.Count > 0 ? Statuses.Dequeue() : Complete();
        }

        public void ApplySetup(Catalogo catalog, SetupStatus status, Action<int, int> onStep)
        {
            Calls.Add("apply");
            onStep(1, 2);
            OnApply();
        }

        public void Launch(Catalogo catalog, string folder) => Calls.Add("launch " + folder);
    }
}
