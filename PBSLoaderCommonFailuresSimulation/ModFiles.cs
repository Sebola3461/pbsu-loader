using System.IO;
using System.Linq;
using MelonLoader.Utils;

namespace PBSLoaderCommonFailuresSimulation
{
    /// <summary>Files shipped inside the mod.</summary>
    internal static class ModFiles
    {
        /// <summary>Null when the mod does not have it.</summary>
        public static byte[]? Read(string name)
        {
            using Stream? resource = typeof(ModFiles).Assembly.GetManifestResourceStream(name);
            if (resource == null) return null;
            using var copy = new MemoryStream();
            resource.CopyTo(copy);
            return copy.ToArray();
        }

        /// <summary>
        /// Writes the file to disk, for the game loaders that only open files there. Returns its path, or null when the mod
        /// does not have it.
        /// </summary>
        public static string? Extract(string name, string folder)
        {
            if (Read(name) is not byte[] bytes) return null;

            string path = Path.Combine(MelonEnvironment.UserDataDirectory, FailureSettings.Category, folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(bytes)) File.WriteAllBytes(path, bytes);
            return path;
        }
    }
}
