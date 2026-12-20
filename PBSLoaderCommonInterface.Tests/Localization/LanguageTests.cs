using System;
using System.IO;
using PBSLoaderCommonInterface.Localization;
using Xunit;

namespace PBSLoaderCommonInterface.Tests.Localization
{
    public class UiLanguageCodesTests
    {
        [Theory]
        [InlineData(UiLanguage.Portuguese, "pt", "pt-BR")]
        [InlineData(UiLanguage.Spanish, "es", "pt-BR")]
        [InlineData(UiLanguage.English, "en", "en-US")]
        public void Tags_RoundTrip(UiLanguage language, string tag, string native)
        {
            Assert.Equal(tag, UiLanguageCodes.ToTag(language));
            Assert.Equal(native, UiLanguageCodes.ToNativeTag(language));
            Assert.True(UiLanguageCodes.TryParseTag(tag, out var parsed));
            Assert.Equal(language, parsed);
        }

        [Theory]
        [InlineData(" EN\n", UiLanguage.English)]
        [InlineData("Es", UiLanguage.Spanish)]
        public void TryParseTag_IgnoresCaseAndSpaces(string tag, UiLanguage expected)
        {
            Assert.True(UiLanguageCodes.TryParseTag(tag, out var parsed));
            Assert.Equal(expected, parsed);
        }

        [Theory]
        [InlineData("fr")]
        [InlineData("")]
        [InlineData(null)]
        public void TryParseTag_RejectsUnknown(string tag)
        {
            Assert.False(UiLanguageCodes.TryParseTag(tag, out var parsed));
            Assert.Equal(UiLanguage.Portuguese, parsed);
        }

        [Fact]
        public void All_ListsThreeLanguagesInMenuOrder()
        {
            Assert.Equal(new[] { UiLanguage.Portuguese, UiLanguage.Spanish, UiLanguage.English }, UiLanguageCodes.All);
        }
    }

    public sealed class LanguagePreferenceTests : IDisposable
    {
        readonly string _dir = Path.Combine(Path.GetTempPath(), "pbs-i18n-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        [Fact]
        public void Load_WithoutFileReturnsNull()
        {
            Assert.Null(LanguagePreference.Load(_dir));
        }

        [Fact]
        public void Save_CreatesDirectoryAndRoundTrips()
        {
            LanguagePreference.Save(_dir, UiLanguage.Spanish);

            Assert.Equal("es", File.ReadAllText(Path.Combine(_dir, LanguagePreference.FileName)));
            Assert.Equal(UiLanguage.Spanish, LanguagePreference.Load(_dir));
        }

        [Fact]
        public void Load_WithUnknownContentReturnsNull()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(Path.Combine(_dir, LanguagePreference.FileName), "klingon");

            Assert.Null(LanguagePreference.Load(_dir));
        }

        [Fact]
        public void Load_WhenFileIsLockedReturnsNull()
        {
            Directory.CreateDirectory(_dir);
            var path = Path.Combine(_dir, LanguagePreference.FileName);
            File.WriteAllText(path, "en");
            using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            Assert.Null(LanguagePreference.Load(_dir));
        }
    }
}
