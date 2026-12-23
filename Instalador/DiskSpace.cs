using System;
using System.IO;

namespace PbsuLoader
{
    static class DiskSpace
    {
        const int DiskFullHResult = unchecked((int)0x80070070);
        const int HandleDiskFullHResult = unchecked((int)0x80070027);

        public static bool IsDiskFull(Exception e) => e.HResult == DiskFullHResult || e.HResult == HandleDiskFullHResult;

        /// <summary>FAT32 não guarda arquivo de 4 GB ou mais, por mais espaço livre que tenha.</summary>
        public static bool FitsInFormat(string driveFormat, long fileSize)
            => fileSize <= uint.MaxValue || !driveFormat.StartsWith("FAT", StringComparison.OrdinalIgnoreCase);

        public static string FormatAt(string path) => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).DriveFormat;

        /// <summary>Bytes livres para este usuário no disco de <paramref name="path"/>.</summary>
        public static long AvailableAt(string path) => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace;
    }
}
