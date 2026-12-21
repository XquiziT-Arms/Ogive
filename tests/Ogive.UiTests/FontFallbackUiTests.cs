using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>Avalonia reads the font fallbacks once, when the app is built, so the self-test's fit
/// check measured Chinese with the first language's list (Japanese first). Core/Fonts.Use now sets the list on the
/// font manager per language: the self-test, the shots tool and a language switch in the window each use it, and the
/// self-test measures Japanese, Chinese and Korean each with its own list.</summary>
public sealed class FontFallbackUiTests
{
    [Fact]
    public void Each_language_sets_its_own_fallback_list_on_the_font_manager() => HeadlessUi.Run(() =>
    {
        try
        {
            foreach (var (language, own) in new[] { ("zh", "Microsoft YaHei UI"), ("ko", "Malgun Gothic"), ("ja", "Yu Gothic UI"), ("de", "Yu Gothic UI"), ("zh", "Microsoft YaHei UI") })
            {
                Assert.True(Fonts.Use(language));
                Assert.Equal(Fonts.Fallbacks(language), Fonts.InUse());
                Assert.Equal(own, Fonts.InUse()[0]);
                Assert.Equal(Fonts.Own(language), Fonts.InUse().Take(Fonts.Own(language).Count));
            }
        }
        finally { Fonts.Use("en"); }
    });

    [Fact]
    public void A_language_switch_in_the_window_moves_the_fonts_with_it() => HeadlessUi.Run(() =>
    {
        using var shell = TestHome.Shell();
        try
        {
            shell.UseLanguage("zh");
            Assert.Equal(Fonts.Fallbacks("zh"), Fonts.InUse());
            shell.UseLanguage("ko");
            Assert.Equal(Fonts.Fallbacks("ko"), Fonts.InUse());
            shell.UseLanguage("");                                   // the system's language
            Assert.Equal(Fonts.Fallbacks(Loc.Language), Fonts.InUse());
        }
        finally { Loc.Use("en"); Fonts.Use("en"); }
    });

    /// <summary>The self-test measures each script with its own list (it calls Fonts.Use per language); this checks what
    /// that relies on, in place of reading ScreenChecks.cs for strings: the three CJK languages
    /// have lists that differ from each other, so a measure with another language's list is a
    /// different measure, and the list read back is the language's own.</summary>
    [Fact]
    public void Each_script_has_a_list_of_its_own_so_measuring_with_another_languages_would_differ() => HeadlessUi.Run(() =>
    {
        try
        {
            var lists = new Dictionary<string, IReadOnlyList<string>>();
            foreach (var language in new[] { "ja", "zh", "ko" })
            {
                Assert.True(Fonts.Use(language));
                lists[language] = Fonts.InUse();
                Assert.Equal(Fonts.Fallbacks(language), lists[language]);
            }
            foreach (var a in new[] { "ja", "zh", "ko" })
                foreach (var b in new[] { "ja", "zh", "ko" })
                    if (a != b) Assert.NotEqual(lists[a], lists[b]);
        }
        finally { Fonts.Use("en"); }
    });
}
