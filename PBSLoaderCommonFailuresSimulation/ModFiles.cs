using System.IO;
using System.Linq;
using MelonLoader.Utils;

namespace PBSLoaderCommonFailuresSimulation
{
    /// <summary>Files shipped inside the mod. The game loaders only open files on disk, so they are written there first.</summary>
    internal static class ModFiles
    {
        /// <summary>Path of the file on disk, or null when the mod does not have it.</summary>
        public static string? Extract(string name, string folder)
        {
            using Stream? resource = typeof(ModFiles).Assembly.GetManifestResourceStream(name);
            if (resource == null) return null;
            using var copy = new MemoryStream();
            resource.CopyTo(copy);
            byte[] bytes = copy.ToArray();

            string path = Path.Combine(MelonEnvironment.UserDataDirectory, FailureSettings.Category, folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(bytes)) File.WriteAllBytes(path, bytes);
            return path;
        }
    }
}
