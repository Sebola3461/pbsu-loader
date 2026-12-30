using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;

namespace PbsuLoader
{
    /// <summary>O que a tela inicial pede ao resto do launcher.</summary>
    interface ILauncherServices
    {
        void Log(string line);
        /// <summary>Uma ação nova do jogador: o que falhou por falta de rede pode ser tentado outra vez.</summary>
        void ForgetNetworkFailures();
        Catalogo LoadCatalog();
        /// <summary>Pasta do jogo já instalado, ou null.</summary>
        string FindGame(Catalogo catalog);
        bool IsGameFolder(Catalogo catalog, string folder);
        bool IsGameRunning(Catalogo catalog, string folder);
        string SuggestFolder(Catalogo catalog);
        FolderSpace SpaceFor(Catalogo catalog, string folder);
        /// <param name="playerZip">Zip que o jogador já tem, ou null para baixar.</param>
        void InstallGame(Catalogo catalog, string folder, string playerZip, Action<GameInstallProgress> onProgress, CancellationToken cancel);
        /// <summary>Troca o launcher por uma versão nova e a abre. Falso quando não há o que trocar ou não deu.</summary>
        bool UpdateLauncher(Catalogo catalog);
        /// <param name="includeHeld">Atualizar também os mods que estavam ficando como estão, a pedido do jogador.</param>
        SetupStatus CheckSetup(Catalogo catalog, string folder, bool includeHeld);
        void ApplySetup(Catalogo catalog, SetupStatus status, Action<int, int> onStep);
        void RollBack(string folder);
        void CreateShortcut(Catalogo catalog, string folder);
        IReadOnlyList<OptionalMod> ListMods(Catalogo catalog, string folder);
        void ApplyMods(string folder, ModSelection selection);
        void Launch(Catalogo catalog, string folder);
    }

    sealed class LauncherServices : ILauncherServices
    {
        const string InstallFolderSetting = "pasta_instalacao";
        const string GameFolderSetting = "jogo";

        readonly string[] _args;
        readonly LauncherLog _log;

        // Um teste não pode trocar o próprio executável nem escrever na área de trabalho de verdade.
        internal string LauncherFile = Programa.Executavel, LauncherVersion = Programa.Versao;
        internal string Desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        internal Action<IEnumerable<string>> Restart = AutoAtualizacao.Restart;
        internal Func<Lancamento, string> DownloadLauncher = AutoAtualizacao.Baixar;

        public LauncherServices(string[] args, LauncherLog log)
        {
            _args = args;
            _log = log;
        }

        public void Log(string line) => _log.Write(line);
        public void ForgetNetworkFailures() => Rede.ForgetFailures();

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

        public bool UpdateLauncher(Catalogo catalog)
        {
            if (catalog.IsEmbedded || _args.Contains(AutoAtualizacao.UpdatedArgument)) return false;
            try
            {
                var newer = AutoAtualizacao.FindNewer(catalog, false, LauncherVersion);
                if (newer?.Sha256 == null) return false;
                Log("Atualizando o launcher para " + newer.Versao + ".");
                AutoAtualizacao.Replace(LauncherFile, DownloadLauncher(newer));
                Restart(_args);
                return true;
            }
            catch (Exception e)
            {
                Log("Não consegui atualizar o launcher: " + e.Message);
                return false;
            }
        }

        public SetupStatus CheckSetup(Catalogo catalog, string folder, bool includeHeld)
        {
            Config.Gravar(GameFolderSetting, folder);
            if (!IsGameRunning(catalog, folder)) UpdateBackup.UndoInterrupted(folder, Log);
            var status = new RequiredSetup(catalog, Log).Check(folder, includeHeld);
            status.HasShortcut = GameShortcut.OpensGame(Desktop, folder);
            return status;
        }

        public void RollBack(string folder) => UpdateBackup.RollBack(folder, Log);

        public void CreateShortcut(Catalogo catalog, string folder)
            => GameShortcut.Create(LauncherForShortcut(catalog, GameShortcut.LauncherIn(folder)), folder, Desktop);

        /// <summary>
        /// O launcher publicado, baixado para a pasta do jogo: o atalho continua valendo quando o jogador apaga o arquivo
        /// que baixou. Sem um release que sirva, vale o mais novo entre o que já está na pasta e o que está aberto.
        /// </summary>
        string LauncherForShortcut(Catalogo catalog, string installed)
        {
            var installedVersion = AutoAtualizacao.VersionOf(installed);
            var currentVersion = Versoes.Ler(LauncherVersion);
            string available = installedVersion >= currentVersion ? installed : LauncherFile;
            try
            {
                var published = catalog.IsEmbedded ? null : AutoAtualizacao.FindPublished(catalog, false);
                var version = Versoes.Ler(published?.Versao);
                bool isUsable = published?.Sha256 != null && version >= currentVersion;
                if (!isUsable || installedVersion >= version) return available;
                Log("Baixando o launcher " + published.Versao + " para a pasta do jogo.");
                AutoAtualizacao.Install(DownloadLauncher(published), installed);
                return installed;
            }
            catch (Exception e) when (e is WebException || e is IOException || e is InvalidDataException || e is FormatException || e is UnauthorizedAccessException)
            {
                Log("O atalho vai abrir " + available + ", porque não consegui baixar o launcher: " + e.Message);
                return available;
            }
        }

        public IReadOnlyList<OptionalMod> ListMods(Catalogo catalog, string folder) => ModActivation.List(catalog, folder);

        public void ApplyMods(string folder, ModSelection selection) => ModActivation.Apply(folder, selection.Mods, selection.EnabledIds, Log);

        public void ApplySetup(Catalogo catalog, SetupStatus status, Action<int, int> onStep)
            => new RequiredSetup(catalog, Log).Apply(status, onStep);

        public void Launch(Catalogo catalog, string folder)
        {
            string executable = Path.Combine(folder, catalog.Executavel);
            Process.Start(new ProcessStartInfo(executable) { WorkingDirectory = folder, UseShellExecute = true })?.Dispose();
        }
    }
}
