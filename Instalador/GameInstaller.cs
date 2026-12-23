using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace PbsuLoader
{
    enum GameInstallPhase { Downloading, Verifying, Extracting }

    struct GameInstallProgress
    {
        public GameInstallPhase Phase;
        public long Done, Total;
    }

    /// <summary>
    /// Põe o jogo na pasta escolhida: baixa (ou recebe o zip pronto), confere o SHA-256, extrai numa pasta de trabalho
    /// ao lado e só então a renomeia para a final. Interrompida, a instalação continua do download já feito.
    /// </summary>
    sealed class GameInstaller
    {
        /// <summary>Folga para o MelonLoader, os mods e o que o MelonLoader gera na primeira abertura.</summary>
        internal const long ExtraSpace = 500L * 1024 * 1024;
        internal const string WorkFolderSuffix = ".instalando";
        const string PartialExtension = ".parcial";
        const string StagingFolderName = "extraido";
        const string LockFileName = "em-uso";
        // O jogo e o MelonLoader param no limite de 260 caracteres do Windows; o maior caminho do zip tem 95.
        const int MaxFolderLength = 120;
        const int BufferSize = 1 << 20;
        const int MoveAttempts = 5;

        readonly GamePackage _package;
        readonly Catalogo _catalog;
        readonly Action<string> _log;
        readonly Action<GameInstallProgress> _onProgress;
        readonly CancellationToken _cancel;

        internal Func<string, long> AvailableSpace = DiskSpace.AvailableAt;
        internal Func<string, string> DriveFormat = DiskSpace.FormatAt;
        internal Func<int, TimeSpan> RetryDelay;
        internal Func<TimeSpan> MoveRetryDelay = () => TimeSpan.FromSeconds(1);
        internal TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);
        readonly Stopwatch _sinceLastReport = Stopwatch.StartNew();
        GameInstallPhase? _reportedPhase;

        public GameInstaller(Catalogo catalog, Action<string> log, Action<GameInstallProgress> onProgress, CancellationToken cancel)
        {
            _catalog = catalog;
            _package = catalog.Package ?? throw new ArgumentException("catálogo sem o pacote do jogo", nameof(catalog));
            _log = log;
            _onProgress = onProgress;
            _cancel = cancel;
        }

        /// <summary>Baixa e instala. O zip baixado é apagado no fim.</summary>
        /// <exception cref="GameInstallException">Falha prevista; o motivo está em Error.</exception>
        /// <exception cref="OperationCanceledException">Cancelado; o que já baixou fica para a próxima vez.</exception>
        public void InstallFromDownload(string folder) => Install(folder, null);

        /// <summary>Instala a partir de um zip que o jogador já tem. O arquivo dele nunca é alterado nem apagado.</summary>
        /// <exception cref="GameInstallException">Falha prevista; o motivo está em Error.</exception>
        /// <exception cref="OperationCanceledException">Cancelado.</exception>
        public void InstallFromZip(string folder, string zipPath) => Install(folder, zipPath);

        /// <summary>Bytes que ainda precisam caber no disco, já descontado o que foi baixado antes.</summary>
        public long RequiredSpace(string folder)
        {
            var partial = new FileInfo(PartialPathIn(WorkFolderOf(folder)));
            long received = partial.Exists ? Math.Min(partial.Length, _package.Size) : 0;
            return _package.Size - received + _package.ExtractedSize + ExtraSpace;
        }

        static string WorkFolderOf(string folder) => folder.TrimEnd('\\') + WorkFolderSuffix;

        // O nome leva o SHA-256: se o catálogo trocar de versão, o parcial antigo não é emendado com o zip novo.
        string PartialPathIn(string work) => Path.Combine(work, "jogo-" + _package.Sha256.Substring(0, 12).ToLowerInvariant() + PartialExtension);

        void Install(string chosenFolder, string playerZip)
        {
            string folder = CheckFolder(chosenFolder);
            CheckDisk(folder);
            string work = CreateWorkFolder(folder);
            try
            {
                using (LockFolder(work)) InstallLocked(folder, work, playerZip);
            }
            catch (IOException e)
            {
                throw DiskSpace.IsDiskFull(e)
                    ? new GameInstallException(GameInstallError.NotEnoughSpace, "o disco encheu durante a instalação", e)
                    : new GameInstallException(GameInstallError.FileUnavailable, "um arquivo está em uso ou não pode ser lido (" + e.Message + ")", e);
            }
            catch (UnauthorizedAccessException e)
            {
                throw new GameInstallException(GameInstallError.FileUnavailable, "o Windows não deixou usar um arquivo (" + e.Message + ")", e);
            }
            finally { TryCleanUp(() => DeleteIfEmpty(work)); }
            _log("Jogo instalado em " + folder + ".");
        }

        void InstallLocked(string folder, string work, string playerZip)
        {
            string staging = Path.Combine(work, StagingFolderName), partial = PartialPathIn(work);
            DeleteFolder(staging);
            DeletePartialsExcept(partial, work);
            CheckSpace(folder, playerZip == null ? RequiredSpace(folder) : _package.ExtractedSize + ExtraSpace);
            if (playerZip == null) DownloadVerified(partial);
            else if (!IsExpectedPackage(playerZip))
                throw new GameInstallException(GameInstallError.CorruptPackage, "este zip não é o da versão do jogo que o loader usa");
            try
            {
                Extract(playerZip ?? partial, staging);
                MoveToFinalFolder(staging, folder);
            }
            finally { TryCleanUp(() => DeleteFolder(staging)); }
            TryCleanUp(() => File.Delete(partial));
        }

        static void DeleteFolder(string folder)
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        static void DeletePartialsExcept(string current, string work)
        {
            foreach (string other in Directory.GetFiles(work, "*" + PartialExtension))
                if (!string.Equals(other, current, StringComparison.OrdinalIgnoreCase)) File.Delete(other);
        }

        /// <summary>Sobra de arquivo temporário não transforma em erro uma instalação que terminou, nem esconde o erro de outra.</summary>
        void TryCleanUp(Action cleanUp)
        {
            try { cleanUp(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { _log("  Sobrou um arquivo temporário: " + e.Message); }
        }

        static string CheckFolder(string chosen)
        {
            string folder;
            try { folder = Path.GetFullPath(chosen).TrimEnd('\\'); }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
            {
                throw new GameInstallException(GameInstallError.InvalidFolder, "caminho de pasta inválido", e);
            }
            bool isLocalSubfolder = Path.GetDirectoryName(folder) != null && !folder.StartsWith(@"\\", StringComparison.Ordinal);
            if (!isLocalSubfolder || folder.Length > MaxFolderLength)
                throw new GameInstallException(GameInstallError.InvalidFolder, "escolha uma pasta deste computador, com caminho de até " + MaxFolderLength + " caracteres");
            if (File.Exists(folder) || Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                throw new GameInstallException(GameInstallError.FolderNotEmpty, "a pasta já tem arquivos: " + folder);
            return folder;
        }

        void CheckDisk(string folder)
        {
            string format;
            try { format = DriveFormat(folder); }
            catch (IOException e) { throw new GameInstallException(GameInstallError.InvalidFolder, "não consegui ler o disco de " + folder, e); }
            if (!DiskSpace.FitsInFormat(format, _package.Size))
                throw new GameInstallException(GameInstallError.UnsupportedDisk, "o disco está em " + format + ", que não aceita arquivos de 4 GB; escolha outro disco");
        }

        void CheckSpace(string folder, long required)
        {
            long available = AvailableSpace(folder);
            if (available < required)
                throw new GameInstallException(GameInstallError.NotEnoughSpace, "faltam " + (required - available) / (1024 * 1024) + " MB livres no disco");
        }

        static string CreateWorkFolder(string folder)
        {
            try { return Directory.CreateDirectory(WorkFolderOf(folder)).FullName; }
            catch (UnauthorizedAccessException e)
            {
                throw new GameInstallException(GameInstallError.NoWritePermission, "sem permissão para gravar em " + Path.GetDirectoryName(folder), e);
            }
            catch (IOException e) { throw new GameInstallException(GameInstallError.InvalidFolder, "não consegui criar a pasta (" + e.Message + ")", e); }
        }

        static FileStream LockFolder(string work)
        {
            try
            {
                return new FileStream(Path.Combine(work, LockFileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (UnauthorizedAccessException e)
            {
                throw new GameInstallException(GameInstallError.NoWritePermission, "sem permissão para gravar em " + work, e);
            }
            catch (IOException e) when (!DiskSpace.IsDiskFull(e))
            {
                throw new GameInstallException(GameInstallError.AlreadyRunning, "outra instalação já está usando esta pasta", e);
            }
        }

        /// <summary>Tenta os endereços em ordem; o primeiro que entregar arquivo corrompido ganha mais uma chance no fim da fila.</summary>
        void DownloadVerified(string partial)
        {
            var downloader = new GameDownloader(_package, _log, received => Report(GameInstallPhase.Downloading, received, _package.Size), _cancel);
            if (RetryDelay != null) downloader.RetryDelay = RetryDelay;
            var sources = new Queue<string>(_package.Urls);
            GameInstallException lastFailure = null;
            bool retriedCorrupt = false;
            while (sources.Count > 0)
            {
                string url = sources.Dequeue(), host = new Uri(url).Host;
                _log("Baixando o jogo de " + host + "...");
                try
                {
                    downloader.Download(url, partial);
                    if (IsExpectedPackage(partial)) return;
                    File.Delete(partial);
                    if (!retriedCorrupt) sources.Enqueue(url);
                    retriedCorrupt = true;
                    lastFailure = new GameInstallException(GameInstallError.CorruptPackage, "o arquivo baixado veio corrompido");
                }
                catch (GameInstallException e) when (IsSourceFailure(e.Error)) { lastFailure = e; }
                _log("  " + host + ": " + lastFailure.Message);
            }
            throw lastFailure;
        }

        static bool IsSourceFailure(GameInstallError error)
            => error == GameInstallError.SourceBlocked || error == GameInstallError.SourceChanged || error == GameInstallError.NetworkFailure;

        bool IsExpectedPackage(string zip)
        {
            _log("Conferindo o arquivo do jogo...");
            using (var file = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.SequentialScan))
            using (var sha256 = SHA256.Create())
            {
                if (file.Length != _package.Size) return false;
                var buffer = new byte[BufferSize];
                int read;
                while ((read = file.Read(buffer, 0, buffer.Length)) > 0)
                {
                    _cancel.ThrowIfCancellationRequested();
                    sha256.TransformBlock(buffer, 0, read, null, 0);
                    Report(GameInstallPhase.Verifying, file.Position, file.Length);
                }
                sha256.TransformFinalBlock(buffer, 0, 0);
                string obtained = BitConverter.ToString(sha256.Hash).Replace("-", "");
                return string.Equals(obtained, _package.Sha256, StringComparison.OrdinalIgnoreCase);
            }
        }

        void Extract(string zip, string staging)
        {
            _log("Extraindo o jogo...");
            Directory.CreateDirectory(staging);
            using (var archive = ZipFile.OpenRead(zip))
            {
                long total = archive.Entries.Sum(e => e.Length), done = 0;
                foreach (var entry in archive.Entries)
                {
                    if (!Instalacao.TentarAbsoluto(staging, entry.FullName, out var target))
                        throw new GameInstallException(GameInstallError.CorruptPackage, "o zip tem um caminho inválido: " + entry.FullName);
                    if (entry.FullName.EndsWith("/")) { Directory.CreateDirectory(target); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    done = ExtractEntry(entry, target, done, total);
                }
            }
        }

        long ExtractEntry(ZipArchiveEntry entry, string target, long done, long total)
        {
            using (var source = entry.Open())
            using (var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    _cancel.ThrowIfCancellationRequested();
                    file.Write(buffer, 0, read);
                    done += read;
                    Report(GameInstallPhase.Extracting, done, total);
                }
            }
            return done;
        }

        void MoveToFinalFolder(string staging, string folder)
        {
            string game = Path.Combine(staging, _package.GameFolder);
            if (!Jogo.Valida(game, _catalog))
                throw new GameInstallException(GameInstallError.CorruptPackage, "o zip não tem o jogo na pasta " + _package.GameFolder);
            foreach (string companion in Directory.GetDirectories(staging).Where(d => !string.Equals(d, game, StringComparison.OrdinalIgnoreCase)))
                MoveWithRetry(companion, Path.Combine(game, Path.GetFileName(companion)));
            // Sem recursivo: se alguém pôs um arquivo na pasta enquanto baixava, isto falha em vez de apagar.
            if (Directory.Exists(folder)) Directory.Delete(folder);
            MoveWithRetry(game, folder);
        }

        // O antivírus costuma segurar por instantes os arquivos recém-extraídos, e o Windows recusa renomear a pasta.
        void MoveWithRetry(string source, string target)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    Directory.Move(source, target);
                    return;
                }
                catch (Exception e) when (attempt < MoveAttempts && (e is IOException || e is UnauthorizedAccessException))
                {
                    _cancel.WaitHandle.WaitOne(MoveRetryDelay());
                    _cancel.ThrowIfCancellationRequested();
                }
            }
        }

        static void DeleteIfEmpty(string folder)
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }

        // A rede entrega milhares de pedaços por segundo; a tela não precisa redesenhar em cada um.
        void Report(GameInstallPhase phase, long done, long total)
        {
            if (phase == _reportedPhase && done < total && _sinceLastReport.Elapsed < ProgressInterval) return;
            _reportedPhase = phase;
            _sinceLastReport.Restart();
            _onProgress(new GameInstallProgress { Phase = phase, Done = done, Total = total });
        }
    }
}
