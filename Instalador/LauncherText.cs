using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using PBSLoaderCommonInterface.Localization;

namespace PbsuLoader
{
    /// <summary>Textos da tela inicial em português, espanhol ou inglês, com números no formato do idioma.</summary>
    sealed class LauncherText
    {
        const string LanguageSetting = "idioma";
        const string ResourceName = "PbsuLoader.strings.tsv";
        const double Gigabyte = 1024d * 1024 * 1024, Megabyte = 1024d * 1024;

        static readonly Lazy<TranslationTable> SharedTable = new Lazy<TranslationTable>(() => TranslationTable.Parse(ReadEmbeddedTable()));

        public UiLanguage Language { get; }

        public LauncherText(UiLanguage language) { Language = language; }

        internal static TranslationTable Table => SharedTable.Value;

        CultureInfo Culture => CultureInfo.GetCultureInfo(Language == UiLanguage.Portuguese ? "pt-BR" : UiLanguageCodes.ToTag(Language));

        public string this[string key] => Table.Get(key, Language);

        public string Format(string key, params object[] args) => string.Format(Culture, this[key], args);

        /// <summary>"4,8 GB" ou "350 MB".</summary>
        public string Size(double bytes)
            => bytes >= Gigabyte ? (bytes / Gigabyte).ToString("0.0", Culture) + " GB" : (bytes / Megabyte).ToString("0", Culture) + " MB";

        public string Speed(double bytesPerSecond) => Format("progress.speed", (bytesPerSecond / Megabyte).ToString("0.0", Culture) + " MB");

        public string Remaining(TimeSpan remaining)
        {
            if (remaining < TimeSpan.FromMinutes(1)) return this["progress.under_a_minute"];
            int minutes = (int)Math.Ceiling(Math.Min(remaining.TotalMinutes, int.MaxValue));
            return minutes < 60 ? Format("progress.minutes", minutes) : Format("progress.hours", minutes / 60, minutes % 60);
        }

        /// <summary>O idioma que o jogador escolheu no launcher ou, sem escolha, o do Windows.</summary>
        public static UiLanguage SavedLanguage()
            => UiLanguageCodes.TryParseTag(Config.Ler(LanguageSetting), out var chosen) ? chosen : FromWindows(CultureInfo.CurrentUICulture);

        internal static UiLanguage FromWindows(CultureInfo culture)
            => UiLanguageCodes.TryParseTag(culture.TwoLetterISOLanguageName, out var language) ? language : UiLanguage.English;

        public static void SaveLanguage(UiLanguage language) => Config.Gravar(LanguageSetting, UiLanguageCodes.ToTag(language));

        static string ReadEmbeddedTable()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                return reader.ReadToEnd();
        }
    }
}
