using System;
using System.IO;
using System.Linq;
using Xunit;

namespace PbsuLoader.Testes
{
    public sealed class InstallFolderTests : IDisposable
    {
        readonly PastaDeTeste _folder = new PastaDeTeste();

        public void Dispose() => _folder.Dispose();

        static DriveOption Drive(string root, long free, string format = "NTFS") => new DriveOption { Root = root, Free = free, Format = format };

        static string Suggest(params DriveOption[] drives) => InstallFolder.Suggest(drives, @"C:\", 100, 5L << 30);

        [Fact]
        public void Sugere_ODiscoDoWindowsSeCouber_SenaoOMaisVazio()
        {
            Assert.Equal(@"C:\PBSLoader", Suggest(Drive(@"C:\", 100), Drive(@"D:\", 900)));
            Assert.Equal(@"E:\PBSLoader", Suggest(Drive(@"C:\", 99), Drive(@"D:\", 200), Drive(@"E:\", 900)));
            Assert.Equal(@"D:\PBSLoader", Suggest(Drive(@"C:\", 10), Drive(@"D:\", 50)));
            Assert.Equal(@"D:\PBSLoader", Suggest(Drive(@"D:\", 200), Drive(@"E:\", 900, "FAT32")));
            Assert.Equal(@"C:\PBSLoader", Suggest());
        }

        static bool NoGame(string folder) => false;

        [Fact]
        public void SubpastaOcupada_UsaOJogoQueEstaNelaOuUmNomeLivre()
        {
            string taken = Path.Combine(_folder.Raiz, "PBSLoader");
            Directory.CreateDirectory(taken);
            File.WriteAllText(Path.Combine(taken, "resto.txt"), "");
            Assert.Equal(taken + " 2", InstallFolder.From(_folder.Raiz, NoGame));
            Assert.Equal(taken, InstallFolder.From(_folder.Raiz, folder => folder == taken));
        }

        [Fact]
        public void PastaApontada_ComArquivosGanhaSubpasta()
        {
            string empty = Path.Combine(_folder.Raiz, "vazia");
            Directory.CreateDirectory(empty);
            Assert.Equal(empty, InstallFolder.From(empty, NoGame));
            Assert.Equal(Path.Combine(_folder.Raiz, "nova"), InstallFolder.From(Path.Combine(_folder.Raiz, "nova"), NoGame));
            Assert.Equal(Path.Combine(_folder.Raiz, "PBSLoader"), InstallFolder.From(_folder.Raiz, NoGame));
            Assert.Equal(@"C:\PBSLoader", InstallFolder.From(@"C:\", NoGame));
        }

        [Fact]
        public void DiscosFixos_TrazemODoWindows()
            => Assert.Contains(InstallFolder.FixedDrives(), d => d.Root == Path.GetPathRoot(Environment.SystemDirectory) && d.Free >= 0);
    }

    public sealed class TransferEstimateTests
    {
        static TimeSpan Second(double s) => TimeSpan.FromSeconds(s);

        [Fact]
        public void MedePelosUltimosSegundos()
        {
            var estimate = new TransferEstimate();
            estimate.Add(Second(0), 0, 1000);
            estimate.Add(Second(1), 10, 1000);
            Assert.Null(estimate.BytesPerSecond);
            estimate.Add(Second(2), 20, 1000);
            Assert.Equal(10, estimate.BytesPerSecond);
            Assert.Equal(98, estimate.Remaining.Value.TotalSeconds);
            for (int s = 3; s <= 20; s++) estimate.Add(Second(s), 20 + (s - 2) * 40, 1000);
            Assert.Equal(40, estimate.BytesPerSecond);
        }

        [Fact]
        public void Parado_NaoInventaTempoRestante()
        {
            var estimate = new TransferEstimate();
            estimate.Add(Second(0), 5, 10);
            estimate.Add(Second(5), 5, 10);
            Assert.Equal(0, estimate.BytesPerSecond);
            Assert.Null(estimate.Remaining);
        }
    }

    public sealed class LauncherLogTests : IDisposable
    {
        readonly PastaDeTeste _folder = new PastaDeTeste();

        public void Dispose() => _folder.Dispose();

        [Fact]
        public void RecomecaACadaSessao()
        {
            string path = Path.Combine(_folder.Raiz, "novo", "launcher.log");
            new LauncherLog(path).Write("antiga");
            var log = new LauncherLog(path);
            log.Write("um");
            log.Write("dois");
            Assert.Equal(new[] { "um", "dois" }, File.ReadAllLines(path).Select(l => l.Substring(9)));
        }

        [Fact]
        public void SemPermissao_NaoInterrompe()
        {
            string folderAsFile = Path.Combine(_folder.Raiz, "pasta");
            Directory.CreateDirectory(folderAsFile);
            new LauncherLog(folderAsFile).Write("x");
            Assert.EndsWith("launcher.log", LauncherLog.Default().FilePath);
        }
    }
}
