using System.Linq;
using PBSLoaderCommonInterface.Localization;
using Xunit;

namespace PBSLoaderCommonInterface.Tests.Localization
{
    public class TranslationTableTests
    {
        static TranslationTable Table(params string[] rows) =>
            TranslationTable.Parse(TranslationTable.Header + "\n" + string.Join("\n", rows));

        [Fact]
        public void Parse_SkipsHeaderCommentsAndBlankLines()
        {
            var t = Table("# comentário", "", "a\tUm\t\tOne\tUno");

            Assert.Single(t.Rows);
            Assert.Empty(t.ParseProblems);
        }

        [Fact]
        public void Parse_AcceptsWindowsLineEndings()
        {
            var t = TranslationTable.Parse(TranslationTable.Header + "\r\na\tUm\t\tOne\tUno\r\n");

            Assert.Equal("Uno", t.Get("a", UiLanguage.Spanish));
        }

        [Fact]
        public void Parse_ReportsRowWithWrongColumnCount()
        {
            var t = Table("a\tUm\tOne");

            Assert.Empty(t.Rows);
            Assert.Contains(t.ParseProblems, p => p.Contains("3 colunas"));
            Assert.Contains(t.Validate(), p => p.Contains("3 colunas"));
        }

        [Theory]
        [InlineData(UiLanguage.Portuguese, "Um")]
        [InlineData(UiLanguage.Spanish, "Uno")]
        [InlineData(UiLanguage.English, "One")]
        public void Get_ReturnsColumnOfLanguage(UiLanguage language, string expected)
        {
            Assert.Equal(expected, Table("a\tUm\tAuthor one\tOne\tUno").Get("a", language));
        }

        [Fact]
        public void Get_EnglishFallsBackToAuthorThenPortuguese()
        {
            var t = Table("a\tUm\tAuthor one\t\t", "b\tDois\t\t\t");

            Assert.Equal("Author one", t.Get("a", UiLanguage.English));
            Assert.Equal("Dois", t.Get("b", UiLanguage.English));
            Assert.Equal("Dois", t.Get("b", UiLanguage.Spanish));
        }

        [Fact]
        public void Get_MissingKeyReturnsKey()
        {
            var t = Table("a\tUm\t\tOne\tUno");

            Assert.Equal("nao.existe", t.Get("nao.existe", UiLanguage.English));
            Assert.Null(t.Get(null, UiLanguage.English));
            Assert.True(t.Contains("a"));
            Assert.False(t.Contains("b"));
            Assert.False(t.Contains(null));
        }

        [Fact]
        public void TranslateNative_MatchesPortugueseOrAuthorEnglish()
        {
            var t = Table("bus\tMáx. ônibus\tMax buses\tMax buses\tMáx. autobuses");

            Assert.Equal("Máx. autobuses", t.TranslateNative("Máx. ônibus", UiLanguage.Spanish));
            Assert.Equal("Máx. autobuses", t.TranslateNative("  Max buses ", UiLanguage.Spanish));
            Assert.Equal("Máx. ônibus", t.TranslateNative("Max buses", UiLanguage.Portuguese));
        }

        [Fact]
        public void TranslateNative_UnknownTextIsReturnedUnchanged()
        {
            var t = Table("a\tUm\t\tOne\tUno");

            Assert.Equal("Linha 123", t.TranslateNative("Linha 123", UiLanguage.Spanish));
            Assert.Null(t.TranslateNative(null, UiLanguage.Spanish));
            Assert.Equal("", t.TranslateNative("", UiLanguage.Spanish));
        }

        [Theory]
        [InlineData(@"a\nb", "a\nb")]
        [InlineData(@"a\tb", "a\tb")]
        [InlineData(@"a\\b", @"a\b")]
        [InlineData(@"a\xb", "axb")]
        [InlineData(@"fim\", @"fim\")]
        [InlineData("sem escape", "sem escape")]
        [InlineData("", "")]
        [InlineData(null, "")]
        public void Unescape_HandlesEscapes(string cell, string expected)
        {
            Assert.Equal(expected, TranslationTable.Unescape(cell));
        }

        [Fact]
        public void Validate_AcceptsCompleteTable()
        {
            var t = Table("a\tUm\tOne\t\tUno", "b\tDois\t\tTwo\tDos", "c\tIgual\tIgual\tSame\tIgual");

            Assert.Empty(t.Validate());
        }

        [Fact]
        public void Validate_ReportsDuplicateAndEmptyKeys()
        {
            var problems = Table("a\tUm\t\tOne\tUno", "a\tOutro\t\tOther\tOtro", "\tSem\t\tNone\tSin").Validate();

            Assert.Contains(problems, p => p.Contains("chave repetida"));
            Assert.Contains(problems, p => p.Contains("chave vazia"));
        }

        [Fact]
        public void Validate_ReportsMissingColumns()
        {
            var problems = Table("a\t\t\t\t").Validate();

            Assert.Contains(problems, p => p.Contains("falta pt"));
            Assert.Contains(problems, p => p.Contains("falta en"));
            Assert.Contains(problems, p => p.Contains("falta es"));
        }

        [Fact]
        public void Validate_ReportsNativeTextWithTwoTranslations()
        {
            var problems = Table("a\tAbrir\t\tOpen\tAbrir", "b\tAbrir\t\tUnlock\tDesbloquear").Validate();

            Assert.Single(problems);
            Assert.Contains("já traduzido de outro jeito", problems[0]);
        }

        [Fact]
        public void Validate_AllowsRepeatedNativeTextWithSameTranslation()
        {
            var problems = Table("a\tSair\t\tQuit\tSalir", "b\tSair\t\tQuit\tSalir").Validate();

            Assert.Empty(problems);
        }

        [Fact]
        public void TranslateNative_FirstRowWinsForRepeatedText()
        {
            var t = Table("a\tSair\t\tQuit\tSalir", "b\tSair\t\tQuit\tSalir");

            Assert.Equal("Quit", t.TranslateNative("Sair", UiLanguage.English));
            Assert.Equal(2, t.Rows.Count(r => r.Pt == "Sair"));
        }
    }
}
