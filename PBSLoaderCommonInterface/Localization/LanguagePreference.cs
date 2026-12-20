using System;
using System.IO;

namespace PBSLoaderCommonInterface.Localization
{
    // Idioma escolhido pelo jogador, num arquivo de uma linha ("pt", "es" ou "en") em UserData.
    public static class LanguagePreference
    {
        public const string FileName = "idioma.txt";

        public static UiLanguage? Load(string directory)
        {
            try
            {
                var path = Path.Combine(directory, FileName);
                if (!File.Exists(path)) return null;
                return UiLanguageCodes.TryParseTag(File.ReadAllText(path), out var language) ? language : null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return null;
            }
        }

        public static void Save(string directory, UiLanguage language)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, FileName), UiLanguageCodes.ToTag(language));
        }
    }
}
