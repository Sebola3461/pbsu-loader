using System;
using System.IO;
using System.Reflection;
using MelonLoader;
using MelonLoader.Utils;

namespace PBSLoaderCommonInterface.Localization
{
    // Textos das telas da Interface e do Multiplayer no idioma escolhido. Pública para o Multiplayer usar as
    // mesmas chaves e a mesma escolha.
    public static class UiText
    {
        const string ResourceName = "PBSLoaderCommonInterface.strings.tsv";

        static readonly ProducedTextIndex Produced = new();
        static TranslationTable _table;
        static UiLanguage? _chosen;
        static bool _loaded;

        internal static string PreferenceDirectory => Path.Combine(MelonEnvironment.UserDataDirectory, "PBSLoaderCommonInterface");

        public static UiLanguage Current { get { EnsureLoaded(); return _chosen ?? UiLanguage.Portuguese; } }
        public static bool HasChoice { get { EnsureLoaded(); return _chosen.HasValue; } }

        public static string Get(string key)
        {
            EnsureLoaded();
            var text = _table.Get(key, Current);
            Produced.Remember(text, key);
            return text;
        }

        // Rótulo guardado antes de uma troca de idioma: se saiu da tabela, volta no idioma atual. Texto que
        // não veio da tabela (nome de sala, de ônibus, chat) passa intacto.
        internal static string Refresh(string text) =>
            Produced.TryGetKey(text, out var key) ? Get(key) : text;

        public static string Format(string key, params object[] args)
        {
            var pattern = Get(key);
            try { return string.Format(pattern, args); }
            catch (FormatException) { return pattern; }
        }

        // Texto lido de um controle nativo do jogo.
        public static string Native(string text)
        {
            EnsureLoaded();
            return _table.TranslateNative(text, Current);
        }

        internal static void Choose(UiLanguage language)
        {
            EnsureLoaded();
            _chosen = language;
            try { LanguagePreference.Save(PreferenceDirectory, language); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Melon<PBSLoaderCommonInterfaceMod>.Logger.Warning("Não consegui gravar o idioma escolhido: " + e.Message);
            }
        }

        static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            _chosen = LanguagePreference.Load(PreferenceDirectory);
            _table = TranslationTable.Parse(ReadEmbeddedTable());
            foreach (var p in _table.ParseProblems)
                Melon<PBSLoaderCommonInterfaceMod>.Logger.Warning("Tabela de idiomas: " + p);
        }

        static string ReadEmbeddedTable()
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream == null) return "";
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
            return reader.ReadToEnd();
        }
    }
}
