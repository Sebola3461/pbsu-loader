using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MelonLoader;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PBSLoaderCommonInterface.Localization
{
    // Ferramenta de quem mantém as traduções: grava cada texto nativo que a Interface espelha, com o idioma do
    // jogo e o caminho do objeto. Uma passada pelas telas em pt-BR e outra em en-US geram os pares da tabela
    // (tools/i18n/montar-tabela-nativa.py). Desligada por padrão; liga em MelonPreferences.cfg.
    internal static class NativeTextCollector
    {
        internal const string FileName = "textos-nativos.tsv";

        static MelonPreferences_Entry<bool> _enabled;
        static readonly HashSet<string> _seen = new(StringComparer.Ordinal);
        static readonly Dictionary<IntPtr, string> _paths = new();
        static bool _seeded;
        static readonly UTF8Encoding Utf8WithoutBom = new(false);

        internal static bool Enabled => _enabled != null && _enabled.Value;

        internal static void CreatePreferences(MelonPreferences_Category cat)
        {
            _enabled = cat.CreateEntry("ColetarTextosNativos", false, "Coletar textos nativos (tradução)",
                "Grava em UserData/PBSLoaderCommonInterface/" + FileName + " os textos do jogo que a interface mostra", is_hidden: true);
        }

        internal static void SceneChanged() => _paths.Clear();

        internal static void Record(Transform source, string text, string suffix = null)
        {
            if (!Enabled || source == null || string.IsNullOrWhiteSpace(text)) return;
            try
            {
                string language = NativeLanguage.CurrentTag();
                string path = PathOf(source) + suffix;
                string line = string.Join("\t", language, SceneManager.GetActiveScene().name, Escape(path), Escape(text.Trim()));
                SeedFromFile();
                if (!_seen.Add(line)) return;
                File.AppendAllText(FilePath, line + "\n", Utf8WithoutBom);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                _enabled.Value = false;
                Melon<PBSLoaderCommonInterfaceMod>.Logger.Warning("Coleta de textos nativos desligada: " + e.Message);
            }
        }

        static string FilePath => Path.Combine(UiText.PreferenceDirectory, FileName);

        static void SeedFromFile()
        {
            if (_seeded) return;
            _seeded = true;
            Directory.CreateDirectory(UiText.PreferenceDirectory);
            if (!File.Exists(FilePath)) return;
            foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8)) _seen.Add(l);
        }

        static string PathOf(Transform t)
        {
            if (_paths.TryGetValue(t.Pointer, out var cached)) return cached;
            var parts = new List<string>();
            for (var p = t; p != null; p = p.parent) parts.Add(p.name);
            parts.Reverse();
            var path = string.Join("/", parts);
            _paths[t.Pointer] = path;
            return path;
        }

        static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "").Replace("\n", "\\n");
    }
}
