using System;
using System.IO;
using System.Text;

namespace PBSLoaderCommonExtra.Core.Shell;

/// <summary>
/// Reescreve um arquivo clássico de som do Proton Bus (<c>sounds1.txt</c>) para morar em <c>_gerado/</c>. O jogo
/// resolve cada <c>file=</c> e <c>random_file_dir=</c> a partir do <c>baseDir</c> do <c>.ini</c> (que no Extra é
/// <c>&lt;pacote&gt;/_gerado/</c>), então os caminhos relativos dos áudios do pacote ganham o prefixo <c>../</c>.
/// </summary>
public static class ClassicSoundRewriter
{
    /// <summary>Nome do arquivo de som clássico gravado dentro de <c>_gerado/</c>.</summary>
    public const string GeneratedFileName = "sons_classico.txt";

    /// <summary>Tamanho máximo aceito para o arquivo de som clássico, em bytes.</summary>
    public const int MaxFileBytes = 10 * 1024 * 1024;

    static readonly Encoding Utf8Strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Lê o texto do arquivo clássico (UTF-8, com fallback para ISO-8859-1 usado em mods antigos).</summary>
    public static string ReadText(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        try
        {
            return Utf8Strict.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    /// <summary>
    /// Ajusta os caminhos relativos de <c>file=</c> e <c>random_file_dir=</c> para apontarem a partir de
    /// <c>_gerado/</c> para a pasta do pacote. Se o arquivo de som clássico estiver numa subpasta (ex.: <c>sons/sounds1.txt</c>)
    /// e o áudio existir relativo a ela (e não à raiz do pacote), preserva esse subcaminho.
    /// </summary>
    public static string RewriteForGeneratedFolder(string text, string packageDirectory, string classicFileRelativePath)
    {
        string? classicSubDir = Path.GetDirectoryName(classicFileRelativePath.Replace('\\', '/'))?.Replace('\\', '/');
        if (string.IsNullOrEmpty(classicSubDir) || classicSubDir == ".") classicSubDir = null;

        var output = new StringBuilder(text.Length + 256);
        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            output.Append(RewriteLine(line, packageDirectory, classicSubDir));
            output.Append("\r\n");
        }

        return output.ToString();
    }

    static string RewriteLine(string line, string packageDirectory, string? classicSubDir)
    {
        string trimmedStart = line.TrimStart();
        if (trimmedStart.Length == 0 || trimmedStart[0] is '#' or ';' or '[') return line;

        int eq = line.IndexOf('=');
        if (eq <= 0) return line;

        string key = line[..eq].Trim();
        bool isFile = key.Equals("file", StringComparison.OrdinalIgnoreCase);
        bool isDir = !isFile && key.Equals("random_file_dir", StringComparison.OrdinalIgnoreCase);
        if (!isFile && !isDir) return line;

        string value = line[(eq + 1)..].Trim();
        if (value.Length == 0 || Path.IsPathRooted(value)
            || value.StartsWith("../", StringComparison.Ordinal)
            || value.StartsWith("..\\", StringComparison.Ordinal))
            return line;

        string normalized = value.Replace('\\', '/').TrimStart('/');
        if (normalized.Length == 0) return line;

        string resolved = ResolveRelative(normalized, packageDirectory, classicSubDir, isDir);
        return line[..(eq + 1)] + "../" + resolved;
    }

    static string ResolveRelative(string normalized, string packageDirectory, string? classicSubDir, bool isDir)
    {
        if (classicSubDir is null) return normalized;

        string atRoot = Path.Combine(packageDirectory, normalized);
        if (isDir ? Directory.Exists(atRoot) : File.Exists(atRoot)) return normalized;

        string inSubDir = Path.Combine(packageDirectory, classicSubDir, normalized);
        if (isDir ? Directory.Exists(inSubDir) : File.Exists(inSubDir)) return classicSubDir + "/" + normalized;

        return normalized;
    }
}
