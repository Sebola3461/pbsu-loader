using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace PbsuLoader
{
    /// <summary>O que a tela inicial pede ao resto do launcher.</summary>
    interface ILauncherServices
    {
        void Log(string line);
        Catalogo LoadCatalog();
        /// <summary>Pasta do jogo já instalado, ou null.</summary>
        string FindGame(Catalogo catalog);
        bool IsGameFolder(Catalogo catalog, string folder);
        bool IsGameRunning(Catalogo catalog, string folder);
        string SuggestFolder(Catalogo catalog);
        FolderSpace SpaceFor(Catalogo catalog, string folder);
        /// <param name="playerZip">Zip que o jogador já tem, ou null para baixar.</param>
        void InstallGame(Catalogo catalog, string folder, string playerZip, Action<GameInstallProgress> onProgress, CancellationToken cancel);
        SetupStatus CheckSetup(Catalogo catalog, string folder);
        void ApplySetup(Catalogo catalog, SetupStatus status, Action<int, int> onStep);
        void Launch(Catalogo catalog, string folder);
    }

    sealed class LauncherServices : ILauncherServices
    {
        const string InstallFolderSetting = "pasta_instalacao";
        const string GameFolderSetting = "jogo";

        readonly string[] _args;
        readonly LauncherLog _log;

        public LauncherServices(string[] args, LauncherLog log)
        {
            _args = args;
            _log = log;
        }

        public void Log(string line) => _log.Write(line);

        public Catalogo LoadCatalog()
        {
            Rede.EsquecerReleases();
            var catalog = Catalogo.Carregar(Log);
            Log("Catálogo: " + catalog.Fonte);
            return catalog;
        }

        public string FindGame(Catalogo catalog) => Jogo.Procurar(catalog, _args);
        public bool IsGameFolder(Catalogo catalog, string folder) => Jogo.Valida(folder, catalog);
        public bool IsGameRunning(Catalogo catalog, string folder) => Jogo.Aberto(catalog, folder);

        public string SuggestFolder(Catalogo catalog)
        {
            string interrupted = Config.Ler(InstallFolderSetting);
            if (!string.IsNullOrEmpty(interrupted) && GameInstaller.WasInterrupted(interrupted)) return interrupted;
            string systemRoot = Path.GetPathRoot(Environment.SystemDirectory);
            var package = catalog.Package;
            string suggested = InstallFolder.Suggest(InstallFolder.FixedDrives(), systemRoot, package?.TotalSpace ?? 0, package?.Size ?? 0);
            return InstallFolder.FirstUsable(suggested, folder => IsGameFolder(catalog, folder));
        }

        public FolderSpace SpaceFor(Catalogo catalog, string folder)
        {
            var space = new FolderSpace();
            if (catalog.Package != null)
            {
                space.PackageSize = catalog.Package.Size;
                space.Downloaded = catalog.Package.DownloadedAt(folder);
                space.Required = catalog.Package.TotalSpace - space.Downloaded;
            }
            try { space.Available = DiskSpace.AvailableAt(folder); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                Log("Não consegui ler o espaço livre de " + folder + ": " + e.Message);
            }
            return space;
        }

        public void InstallGame(Catalogo catalog, string folder, string playerZip, Action<GameInstallProgress> onProgress, CancellationToken cancel)
        {
            Config.Gravar(InstallFolderSetting, folder);
            var installer = new GameInstaller(catalog, Log, onProgress, cancel);
            SystemSleep.KeepAwakeDuring(() =>
            {
                if (playerZip == null) installer.InstallFromDownload(folder);
                else installer.InstallFromZip(folder, playerZip);
            });
        }

        public SetupStatus CheckSetup(Catalogo catalog, string folder)
        {
            Config.Gravar(GameFolderSetting, folder);
            return new RequiredSetup(catalog, Log).Check(folder);
        }

        public void ApplySetup(Catalogo catalog, SetupStatus status, Action<int, int> onStep)
            => new RequiredSetup(catalog, Log).Apply(status, onStep);

        public void Launch(Catalogo catalog, string folder)
        {
            string executable = Path.Combine(folder, catalog.Executavel);
            Process.Start(new ProcessStartInfo(executable) { WorkingDirectory = folder, UseShellExecute = true })?.Dispose();
        }
    }
}
