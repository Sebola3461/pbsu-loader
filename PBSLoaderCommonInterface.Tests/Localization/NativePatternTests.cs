using PBSLoaderCommonInterface.Localization;
using Xunit;

namespace PBSLoaderCommonInterface.Tests.Localization
{
    public class NativePatternTests
    {
        const string MapLoaded =
            "native.map_loaded\tMapa carregado em {0}s ({1} minutos).\tMap loaded in {0}s ({1} minutes).\tMap loaded in {0}s ({1} minutes).\tMapa cargado en {0}s ({1} minutos).";

        static TranslationTable Table(params string[] rows) =>
            TranslationTable.Parse(TranslationTable.Header + "\n" + string.Join("\n", rows));

        [Theory]
        [InlineData(UiLanguage.Portuguese, "Mapa carregado em 1,99s (0,03 minutos).")]
        [InlineData(UiLanguage.Spanish, "Mapa cargado en 1,99s (0,03 minutos).")]
        [InlineData(UiLanguage.English, "Map loaded in 1,99s (0,03 minutes).")]
        public void TextWithChangingNumbers_IsTranslatedKeepingTheNumbers(UiLanguage language, string expected)
        {
            var t = Table(MapLoaded);

            Assert.Equal(expected, t.TranslateNative("Map loaded in 1,99s (0,03 minutes).", language));
        }

        [Fact]
        public void PortugueseFormOfTheRule_AlsoMatches()
        {
            var t = Table(MapLoaded);

            Assert.Equal("Mapa cargado en 4,27s (0,07 minutos).", t.TranslateNative("  Mapa carregado em 4,27s (0,07 minutos). ", UiLanguage.Spanish));
        }

        [Fact]
        public void PlaceholdersInAnotherOrder_AreFilledByNumber()
        {
            var t = Table("native.order\tDe {0} para {1}\t\tFrom {0} to {1}\tA {1} desde {0}");

            Assert.Equal("A Centro desde Bairro", t.TranslateNative("De Bairro para Centro", UiLanguage.Spanish));
        }

        [Fact]
        public void TextThatDoesNotFitTheRule_ComesBackUnchanged()
        {
            var t = Table(MapLoaded);

            Assert.Equal("Map loaded in 2s", t.TranslateNative("Map loaded in 2s", UiLanguage.Spanish));
            Assert.Equal("10:02", t.TranslateNative("10:02", UiLanguage.Spanish));
        }

        [Fact]
        public void PlaceholderOutsideNativeRows_IsNotAPattern()
        {
            var t = Table("mp.status\t{0} jogadores\t\t{0} players\t{0} jugadores", "native.x\tPasta: {0}\t\tFolder: {0}\tCarpeta: {0}");

            Assert.Equal("3 jogadores", t.TranslateNative("3 jogadores", UiLanguage.English));
            Assert.Equal("Carpeta: C:\\mods", t.TranslateNative("Pasta: C:\\mods", UiLanguage.Spanish));
        }

        [Fact]
        public void ExactNativeText_StillWinsOverAPattern()
        {
            var t = Table("native.any\tMapa {0}\t\tMap {0}\tMapa {0}", "native.fixed\tMapa 1\t\tFirst map\tPrimer mapa");

            Assert.Equal("First map", t.TranslateNative("Mapa 1", UiLanguage.English));
            Assert.Equal("Map 2", t.TranslateNative("Mapa 2", UiLanguage.English));
        }

        [Fact]
        public void Validate_RejectsRuleStartingWithPlaceholder()
        {
            var t = Table("native.bad\t{0} minutos\t\t{0} minutes\t{0} minutos");

            Assert.Contains(t.Validate(), p => p.Contains("começa com lacuna"));
            Assert.Equal("5 minutos", t.TranslateNative("5 minutos", UiLanguage.English));
        }

        [Fact]
        public void Validate_RejectsLanguageMissingAPlaceholder()
        {
            var t = Table("native.bad\tMapa em {0}s ({1} min)\t\tMap in {0}s\tMapa en {0}s ({1} min)");

            Assert.Contains(t.Validate(), p => p.Contains("lacunas de English"));
        }

        [Fact]
        public void Validate_AcceptsWellFormedRule()
        {
            Assert.Empty(Table(MapLoaded).Validate());
        }
    }
}
