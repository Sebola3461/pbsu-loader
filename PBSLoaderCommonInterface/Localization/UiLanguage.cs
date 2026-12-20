namespace PBSLoaderCommonInterface.Localization
{
    public enum UiLanguage
    {
        Portuguese,
        Spanish,
        English,
    }

    public static class UiLanguageCodes
    {
        public static readonly UiLanguage[] All = { UiLanguage.Portuguese, UiLanguage.Spanish, UiLanguage.English };

        public static string ToTag(UiLanguage language) => language switch
        {
            UiLanguage.Spanish => "es",
            UiLanguage.English => "en",
            _ => "pt",
        };

        public static bool TryParseTag(string tag, out UiLanguage language)
        {
            switch ((tag ?? "").Trim().ToLowerInvariant())
            {
                case "pt": language = UiLanguage.Portuguese; return true;
                case "es": language = UiLanguage.Spanish; return true;
                case "en": language = UiLanguage.English; return true;
                default: language = UiLanguage.Portuguese; return false;
            }
        }

        // O jogo só conhece pt-BR e en-US. Espanhol fica com o jogo em português: quem lê espanhol entende
        // melhor o português que sobrar nas telas nativas não redesenhadas do que o inglês.
        public static string ToNativeTag(UiLanguage language) => language == UiLanguage.English ? "en-US" : "pt-BR";
    }
}
