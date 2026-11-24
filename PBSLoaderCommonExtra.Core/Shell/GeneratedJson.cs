using System;
using System.IO;
using System.Text.Json;

namespace PBSLoaderCommonExtra.Core.Shell;

/// <summary>Leitura tolerante dos JSON que o Extra grava em <c>_gerado/</c>: ausente ou ilegível vira null.</summary>
internal static class GeneratedJson
{
    public static T? TryRead<T>(string folder, string file) where T : class
    {
        try
        {
            string path = Path.Combine(folder, file);
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }
}
