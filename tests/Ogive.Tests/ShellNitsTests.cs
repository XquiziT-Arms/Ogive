using Grt.Core;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Tests;

/// <summary>Percent format, grouped numbers in fields, chart mark labels.</summary>
[Collection("Language")]
public class ShellNitsTests
{
    [Fact]
    public void Percent_uses_the_languages_own_format()
    {
        try
        {
            foreach (var lang in new[] { "en", "de", "ja" })
            {
                Loc.Use(lang);
                string t = Loc.F("Common.Percent", "5");
                Assert.Equal(lang == "ja" ? "5%" : "5 %", t);
            }
        }
        finally { Loc.Use("en"); }
    }

    [Fact]
    public void A_grouped_number_shown_in_a_field_reads_back()
    {
        try
        {
            Loc.Use("en");
            var shown = new ShownNumbers();
            Assert.True(shown.TryParse(shown.Put("52,869"), out double v));
            Assert.Equal(52869, v);
            Assert.True(shown.TryParse("41.5", out v));
            Assert.Equal(41.5, v);
            Loc.Use("de");
            shown.Clear();
            Assert.True(shown.TryParse(shown.Put("52.869"), out v));
            Assert.Equal(52869, v);
        }
        finally { Loc.Use("en"); }
    }

    /// <summary>C1: typing is read by GMP's rules, never with the screen's thousands mark. German
    /// "0.150" is 0.15, not 150; English "62,000" typed is refused with its hint.</summary>
    [Fact]
    public void A_typed_number_is_not_read_with_the_screens_thousands_mark()
    {
        try
        {
            Loc.Use("de");
            foreach (var (text, want) in new[] { ("0.150", 0.15), ("0.308", 0.308), ("41.500", 41.5) })
            {
                var row = new Ogive.Features.Assist.ChargeTargetViewModel(ChargeLimit.MaxPressure, "p", null, "", 1, "#,##0", null, () => { });
                row.Text = text;
                Assert.Equal(want, row.EngineValue);
            }
            var shownRow = new Ogive.Features.Assist.ChargeTargetViewModel(ChargeLimit.MaxPressure, "p", null, "", 1, "#,##0", 52869, () => { });
            shownRow.TakeCurrentCommand.Execute(null);
            Assert.Equal("52.869", shownRow.Text);
            Assert.Equal(52869, shownRow.EngineValue);

            Loc.Use("en");
            var typed = new Ogive.Features.Assist.ChargeTargetViewModel(ChargeLimit.MaxPressure, "p", null, "", 1, "#,##0", null, () => { });
            typed.Text = "62,000";
            Assert.True(typed.IsInvalid);
            Assert.Null(typed.EngineValue);
            Assert.False(new ShownNumbers().TryParse("62,000", out _));
            Assert.Equal(Loc.F("Format.NotThousands", "62000", "62.000"), Format.NotANumberHint("62,000"));
        }
        finally { Loc.Use("en"); }
    }

    [Fact]
    public void Chart_marks_close_together_do_not_share_a_spot()
    {
        var put = CurveChart.PlaceMarkLabels([(100, 60), (110, 60), (120, 60)], 40, 600);
        for (int a = 0; a < put.Length; a++)
            for (int b = a + 1; b < put.Length; b++)
                Assert.True(put[a].Row != put[b].Row || put[a].Left + 60 < put[b].Left || put[b].Left + 60 < put[a].Left);
    }

    [Fact]
    public void A_mark_at_the_right_edge_puts_its_label_on_the_left()
    {
        var put = CurveChart.PlaceMarkLabels([(590, 60)], 40, 600);
        Assert.True(put[0].Left + 60 <= 590);
    }

    [Fact]
    public void A_load_in_Recent_is_not_listed_again_in_the_folder()
    {
        string folder = TestHome.NewFolder("library-dedupe");
        string a = Path.Combine(folder, "A.grtload"), b = Path.Combine(folder, "B.grtload");
        File.WriteAllText(a, "x"); File.WriteAllText(b, "x");
        var prefs = new Prefs();
        prefs.Recent.Add(new RecentLoad(a, "A", "", "", "", 0, 0, 0, 0, [], DateTime.Now));
        var vm = new Ogive.Features.Library.LibraryViewModel();
        vm.Show(prefs, UnitSet.Metric, folder, true);
        Assert.True(vm.HasRecent);
        Assert.Equal(["B"], vm.Folder.Select(f => f.Name).ToArray());
        vm.Show(new Prefs(), UnitSet.Metric, folder, true);
        Assert.False(vm.HasRecent);
        Assert.Equal(2, vm.Folder.Count);
    }

    [Fact]
    public void Every_language_has_the_new_Shots_title_and_ja_filters_read_less_and_more()
    {
        foreach (var (code, _) in Loc.Languages) Assert.True(Loc.Texts(code).ContainsKey("Measure.Shots"), code);
        Assert.StartsWith("<", Loc.Texts("ja")["Synth.FilterMin"]);
        Assert.StartsWith(">", Loc.Texts("ja")["Synth.FilterMax"]);
    }
}
