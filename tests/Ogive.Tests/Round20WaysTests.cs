using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Calib;
using Ogive.Features.Downrange;
using Ogive.Features.Explorer;
using Ogive.Features.Notes;
using Ogive.Features.YourData;
using Avalonia.Input;
using Xunit;

namespace Ogive.Tests;

/// <summary>The ways into the features. Downrange reads GMP's wind clock as well as degrees and says
/// which (U6) while what it keeps, and so every number it flies, stays the same; History tells same-minute saves apart and
/// names its row buttons (U3, A6); Notes' delete is undone inside the sheet (U5); the Explorer's note no longer repeats
/// "No temperature data" (U13); the trade-off readout shows velocity as the canvas does (U14); the Range days wind note
/// says Downrange uses the wind (U8).</summary>
[Collection("Language")]
public class Round20WaysTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static int _copies;

    static LoadSession OpenCopy()
    {
        string example = GmpLoads.Examples.First(e => LoadBc.Of(XDocument.Load(GmpLoads.Path_(e))) is { } b && (b.G1 > 0 || b.G7 > 0));
        string path = Path.Combine(TestHome.NewFolder("ways-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example), path);
        return LoadSession.Open(path);
    }

    sealed class Downrange : IDisposable
    {
        public readonly DownrangeViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("ways-downrange"));
        public readonly List<bool> Chosen = [];
        public readonly LoadSession Load = OpenCopy();
        public Downrange(bool clock = false)
        {
            Loc.Use("en");
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Say = _ => { };
            Vm.SayProblem = (_, _) => { };
            Vm.RunWork = work => Task.FromResult(work());
            Vm.ClockChosen = Chosen.Add;
            Vm.ShowClock(clock);
            Vm.Open(UnitSet.Metric);
        }
        public LoadDownrange? Stored => SideStore.ReadOne(DownrangeStore.Kind, Store.PathOf(DownrangeStore.Name)) is { } f && LoadLinks.For(Load) is { } link
            ? DownrangeStore.LoadOf(f, link) : null;
        public void Dispose() { Vm.Close(); Load.Dispose(); }
    }

    // ── U6: the wind as GMP's clock or in degrees ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0, "12")]
    [InlineData(90, "3")]
    [InlineData(180, "6")]
    [InlineData(270, "9")]
    [InlineData(360, "12")]
    [InlineData(45, "1.5")]
    [InlineData(-90, "9")]
    [InlineData(100, "3.3")]
    public void Degrees_show_as_GMPs_clock_hour(double deg, string hour)
    {
        Loc.Use("en");
        Assert.Equal(hour, DownrangeBox.ClockText(deg));
    }

    [Fact]
    public void The_clock_is_read_as_GMP_reads_it_and_the_kept_degrees_fly_the_same_rows()
    {
        // in degrees: 90 from the right
        using var deg = new Downrange();
        deg.Vm.Wind.Text = "5";
        deg.Vm.Direction.Text = "90";
        Assert.True(deg.Vm.Commit());
        Assert.Equal("°", deg.Vm.Direction.Unit);
        Assert.Equal(Loc.T("RangeDay.FromTip"), deg.Vm.Direction.Hint);
        var inDegrees = deg.Vm.Result!.Solution.Rows;

        // as a clock: 3 o'clock is the same wind, kept in degrees (GMP: DirectionDeg = hour × 30)
        using var clock = new Downrange(clock: true);
        Assert.True(clock.Vm.WindClock);
        Assert.Empty(clock.Chosen);   // the preference shown is not a choice made
        Assert.Equal(Loc.T("Downrange.ClockUnit"), clock.Vm.Direction.Unit);
        Assert.Equal(Loc.T("Downrange.ClockTip"), clock.Vm.Direction.Hint);
        clock.Vm.Wind.Text = "5";
        clock.Vm.Direction.Text = "3";
        Assert.True(clock.Vm.Commit());
        Assert.Equal(90, clock.Stored!.WindFromDeg);
        Assert.Equal(90, clock.Vm.Result!.Shot.Conditions.WindDirectionDeg);
        Assert.Equal(inDegrees, clock.Vm.Result.Solution.Rows);   // every number the same, bit for bit

        // an hour past 12 is not a clock hour (GMP's ±360° is the box's range)
        clock.Vm.Direction.Text = "13";
        Assert.True(clock.Vm.Direction.Bad);
        clock.Vm.Direction.Text = "3";
        Assert.False(clock.Vm.Direction.Bad);
    }

    [Fact]
    public void Switching_converts_the_box_keeps_a_draft_and_never_changes_what_is_kept()
    {
        using var sheet = new Downrange();
        var vm = sheet.Vm;
        vm.Direction.Text = "270";
        Assert.True(vm.Commit());
        double kept = sheet.Stored!.WindFromDeg;
        vm.WindClock = true;
        Assert.Equal([true], sheet.Chosen);
        Assert.Equal("9", vm.Direction.Text);
        Assert.Equal(kept, sheet.Stored!.WindFromDeg);
        // a draft typed as a clock is read as one, and shown back in degrees when switched
        bool couldUndo = vm.CanUndo;
        vm.Direction.Text = "1.5";
        vm.WindClock = false;
        Assert.Equal([true, false], sheet.Chosen);
        // The switch only converts the box, as GMP's does; 1.5 o'clock is 45°, still a draft, and
        // nothing is written, so the switch is no undo step
        Assert.Equal(kept, sheet.Stored!.WindFromDeg);
        Assert.Equal("45", vm.Direction.Text);
        Assert.Equal("°", vm.Direction.Unit);
        Assert.True(vm.HasDraft);
        Assert.Equal(couldUndo, vm.CanUndo);
        // keeping it writes 45°, one undo step, and Undo takes it back to what was kept before
        Assert.True(vm.Commit());
        Assert.Equal(45, sheet.Stored!.WindFromDeg);
        Assert.False(vm.HasDraft);
        Assert.True(vm.CanUndo);
        vm.Undo();
        Assert.Equal(kept, sheet.Stored!.WindFromDeg);
    }

    [Fact]
    public void Switching_the_clock_leaves_a_draft_in_another_box_and_one_that_does_not_read_as_typed()
    {
        // The switch writes nothing, so a wind speed typed and not yet kept stays a draft
        using var sheet = new Downrange();
        var vm = sheet.Vm;
        var speed = vm.Boxes.Single(b => b.Key == "Wind");
        string before = speed.Stored;
        double keptDir = sheet.Stored?.WindFromDeg ?? 0;
        speed.Text = "7.5";
        vm.WindClock = true;
        Assert.Equal("7.5", speed.Text);
        Assert.Equal(before, speed.Stored);
        Assert.True(vm.HasDraft);
        Assert.Equal(keptDir, sheet.Stored?.WindFromDeg ?? 0);
        // a direction that does not read stays as typed, marked, for the user to put right
        vm.Direction.Text = "x";
        vm.WindClock = false;
        Assert.Equal("x", vm.Direction.Text);
        Assert.True(vm.Direction.Bad);
    }

    /// <summary>The clock tick box is in Ogive's own words, in English and in every translation: it
    /// was GMP's <c>Ballistic_WindClock</c> word for word. The clock itself (12 head wind, 3 from the right) is GMP's.</summary>
    [Fact]
    public void The_clock_box_is_in_Ogives_own_words_in_every_language()
    {
        string gmp = Path.Combine(GmpLoads.Root, "src", "Grt.App", "Translations");
        int checkedLangs = 0;
        foreach (var lang in Loc.Languages.Select(l => l.Code).Where(c => c != "en"))
        {
            string file = Path.Combine(gmp, $"gmp.{lang}.locale");
            if (!File.Exists(file)) continue;
            checkedLangs++;
            string text = File.ReadAllText(file);
            string mine = Loc.Texts(lang)["Downrange.WindClock"];
            string ours = System.Net.WebUtility.HtmlEncode(mine).Replace("&#39;", "'");
            Assert.False(text.Contains("value=\"" + mine + "\"") || text.Contains("value=\"" + ours + "\""),
                lang + ": Downrange.WindClock is GMP's own string");
            Assert.True(mine.Contains("12") && mine.Contains('3'), lang + ": " + mine);
        }
        Assert.True(checkedLangs >= 20, $"only {checkedLangs} of GMP's languages were found");
        string english = Loc.Texts("en")["Downrange.WindClock"];
        Assert.Equal("Type the wind direction as a clock hour: 12 is a head wind, 3 is from the right. Untick to type it in degrees.", english);
        string gmpEnglish = File.ReadAllText(Path.Combine(GmpLoads.Root, "src", "Grt.App", "Strings.resx"));
        Assert.Contains("Wind from as a clock (12 = head wind, 3 = from the right); clear for degrees", gmpEnglish);
        Assert.DoesNotContain(english, gmpEnglish);
    }

    // ── U8: the Range days wind note ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_range_days_wind_note_says_Downrange_uses_the_wind_in_each_language()
    {
        foreach (var lang in Loc.Languages.Select(l => l.Code))
        {
            var t = Loc.Texts(lang);
            Assert.Contains(t["Downrange.Title"].ToLowerInvariant(), t["RangeDay.WindKept"].ToLowerInvariant());
        }
    }

    // ── U3, A6: History numbers, seconds and named row buttons ───────────────────────────────────────────────────

    [Fact]
    public void Two_saves_in_one_minute_read_differently_and_each_row_button_names_its_version()
    {
        Loc.Use("en");
        var a = new DateTime(2026, 12, 6, 18, 40, 5, DateTimeKind.Utc);
        var b = a.AddSeconds(20);
        string wa = YourDataViewModel.WhenText(a), wb = YourDataViewModel.WhenText(b);
        Assert.NotEqual(wa, wb);
        var row = new VersionRow(new LoadVersion { Id = "x" }, 3, wa, "Saved", "4 KB", false);
        Assert.Equal("#3", row.NumberText);
        Assert.StartsWith("#3 · " + wa, row.Title);
        Assert.Equal($"Compare #3, {wa} with the latest version", row.CompareName);
        Assert.Equal($"Restore #3, {wa}", row.RestoreName);
        Assert.Contains("#3", row.Spoken);
        Assert.Equal("Compare with latest", Loc.T("YourData.History.CompareThis"));
        var backup = new BackupRow(new BackupInfo("f", a, 1), wa, "1 KB");
        Assert.Equal($"Restore the backup of {wa}", backup.RestoreName);
    }

    [Fact]
    public void History_numbers_the_oldest_version_one_and_its_compare_opens_the_compare_tab()
    {
        Loc.Use("en");
        string dir = TestHome.NewFolder("ways-history");
        string path = Path.Combine(dir, "History.grtload");
        using (var s = LoadSession.New()) { s.Doc.Set("propellant", "pname", "P 1"); s.SetBase(Fields.Charge, 0.0028); s.Save(path); }
        var store = new SideStore(TestHome.NewFolder("ways-history-store"));
        var vm = new YourDataViewModel
        {
            Store = () => store, Say = _ => { }, SayProblem = (_, _) => { }, Confirm = (_, _, _, _, _, _) => Task.FromResult("primary"),
            FileReplaced = _ => { }, OpenLoad = _ => { }, FileWork = w => Task.FromResult(w()), RunCompare = w => Task.FromResult(w()),
        };
        using (var s = LoadSession.Open(path)) vm.Keep(s, LoadHistory.HowOpened);
        using (var s = LoadSession.Open(path)) { s.SetBase(Fields.Charge, 0.0029); s.Save(path); vm.Keep(s, LoadHistory.HowSaved); }
        using (var s = LoadSession.Open(path)) { s.SetBase(Fields.Charge, 0.0030); s.Save(path); vm.Keep(s, LoadHistory.HowSaved); }
        using var open = LoadSession.Open(path);
        vm.CurrentLoad = () => open;
        vm.OpenLoads = () => [open];
        vm.Open(UnitSet.Metric, YourDataViewModel.HistoryTab);
        Assert.Equal(["#3", "#2", "#1"], vm.Versions.Select(v => v.NumberText));
        Assert.True(vm.Versions[0].Latest);
        Assert.Equal(3, vm.Versions.Select(v => v.RestoreName).Distinct().Count());
        // U11 (disputed in part): the row's Compare does open the Compare tab, beside the latest version
        vm.CompareVersion(vm.Versions[2]);
        Assert.Equal(YourDataViewModel.CompareTab, vm.Tab);
    }

    // ── U5: Notes' delete is undone inside the sheet ─────────────────────────────────────────────────────────────

    [Fact]
    public void A_deleted_note_comes_back_with_the_sheets_undo_in_its_place_and_redo_deletes_it_again()
    {
        Loc.Use("en");
        using var s = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        foreach (var t in new[] { "Alpha", "Bravo", "Charlie" }) Ogive.Core.Notes.Add(s.Doc, t, new DateOnly(2026, 12, 5));
        var vm = new NotesViewModel { Today = () => new DateOnly(2026, 12, 6) };
        vm.Open(s);
        var before = vm.Rows.Select(r => r.Title).ToList();
        vm.SelectCommand.Execute(vm.Rows.Single(r => r.Title == "Bravo"));
        long bravo = vm.SelectedId;
        vm.DeleteCommand.Execute(null);
        Assert.DoesNotContain(vm.Rows, r => r.Title == "Bravo");
        Assert.True(vm.CanUndo);
        vm.Undo();
        Assert.Equal(before, vm.Rows.Select(r => r.Title));
        Assert.Equal(bravo, vm.SelectedId);   // the note that came back is the one shown
        Assert.True(vm.CanRedo);
        vm.Redo();
        Assert.Equal(before.Where(t => t != "Bravo"), vm.Rows.Select(r => r.Title));
        // a typed draft is written first, so Undo takes the typing back as one step
        vm.SelectCommand.Execute(vm.Rows.Single(r => r.Title == "Alpha"));
        vm.TitleText = "Alpha edited";
        Assert.True(vm.CanUndo);
        vm.Undo();
        Assert.Contains(vm.Rows, r => r.Title == "Alpha");
        Assert.DoesNotContain(vm.Rows, r => r.Title == "Alpha edited");
    }

    [Theory]
    [InlineData(Key.Z, KeyModifiers.Meta | KeyModifiers.Shift, true, true)]
    [InlineData(Key.Z, KeyModifiers.Meta, true, false)]
    [InlineData(Key.Y, KeyModifiers.Control, false, true)]
    [InlineData(Key.Z, KeyModifiers.Control | KeyModifiers.Shift, false, true)]
    [InlineData(Key.Y, KeyModifiers.Meta, true, false)]
    [InlineData(Key.Z, KeyModifiers.Control, false, false)]
    public void Redo_is_the_platforms_redo_key(Key key, KeyModifiers mods, bool mac, bool redo)
    {
        Assert.Equal(redo, NotesView.RedoKey(key, mods, mac));
        if (!redo && key == Key.Z && (mods & KeyModifiers.Shift) == 0) Assert.True(CalibView.UndoKey(key, mods, mac));
    }

    // ── U13: the Explorer's note; U14: the trade-off readout ─────────────────────────────────────────────────────

    [Fact]
    public void The_finder_row_says_no_temperature_data_once_on_screen_and_the_CSV_keeps_it()
    {
        Loc.Use("en");
        using var s = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var powder = SynthSheetTests.Powder(s.Doc, "Own");
        double ceiling = LoadEdit.GetBase(s.Doc, Fields.MaxPressure);
        var run = PowderFinder.Run(s.Doc.Snapshot(), s.Settings, [powder], new FinderOptions(ceiling), ct: Ct);
        var row = run.Rows.Single() with { VelocityPerDegree = double.NaN };
        Assert.True(row.Hit.HasCharge);
        Assert.Contains(Loc.T("Explorer.NoTempData"), FinderCsv.Note(row));
        Assert.DoesNotContain(Loc.T("Explorer.NoTempData"), FinderCsv.Note(row, withTempData: false));
        Assert.StartsWith(FinderCsv.Note(row, withTempData: false), FinderCsv.Note(row));
    }

    [Fact]
    public void The_trade_off_readout_shows_velocity_as_the_canvas_does_and_the_CSV_keeps_its_decimal()
    {
        Loc.Use("en");
        using var s = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        var xml = s.Doc.Snapshot();
        double kg = GrtLoad.Parse(xml).P.mc;
        var run = Tradeoff.Run(xml, new Settings(), [TradeLine.OfLoad(xml)], [kg], 0, ct: Ct);
        var r = run.Rows[0][0];
        foreach (var units in new[] { UnitSet.Metric, UnitSet.Imperial })
        {
            Assert.Equal(0, Tradeoff.ShownDecimals(TradeAxis.Velocity, units));
            Assert.Equal(1, Tradeoff.Decimals(TradeAxis.Velocity, units));   // the CSV's own
            string readout = TradeoffViewModel.Readout("Own", r, false, units);
            string title = Loc.T("Explorer.Trade.Axis." + TradeAxis.Velocity);
            string line = readout.Split('\n').Single(l => l.StartsWith(title + " ", StringComparison.Ordinal));
            Assert.Equal($"{title} {Format.Number(Tradeoff.Shown(r, TradeAxis.Velocity, units), 0)} {Tradeoff.Unit(TradeAxis.Velocity, units)}", line);
            Assert.DoesNotContain(Loc.Culture.NumberFormat.NumberDecimalSeparator, line[title.Length..]);
            foreach (var a in Enum.GetValues<TradeAxis>().Where(a => a != TradeAxis.Velocity))
                Assert.Equal(Tradeoff.Decimals(a, units), Tradeoff.ShownDecimals(a, units));
        }
    }
}
