using System.Globalization;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.RangeHands;
using Xunit;

namespace Ogive.Tests;

/// <summary>hands-free range. The voice says GMP's own numbers (its ChargeStats through the Measured
/// page's summary, written with its UnitConverter.Format), speaks only where a voice is there and says why not otherwise;
/// keys of a number pad or foot pedal run the bench's actions, are refused with a reason when they cannot be one, and a
/// test press shows what each does; the cool-down counts down and the wait is logged beside each shot with an optional
/// barrel temperature, in range-waits.json.</summary>
[Collection("Language")]
public class Round41HandsTests
{
    static int _copies;

    static LoadSession OpenCopy()
    {
        string path = Path.Combine(TestHome.NewFolder("hands-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return LoadSession.Open(path);
    }

    sealed class Sheet
    {
        public readonly RangeHandsViewModel Vm = new();
        public readonly FakeVoice Voice = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public DateTimeOffset Now = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

        public Sheet(LoadSession? load, VoiceGap gap = VoiceGap.None, SideStore? store = null, UnitSet? units = null, string language = "en")
        {
            Loc.Use(language);
            Load = load;
            Voice.Gap = gap;
            Store = store ?? new SideStore(TestHome.NewFolder("hands-sheet"));
            Vm.Store = () => Store;
            Vm.MakeVoice = () => Voice;
            Vm.Now = () => Now;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.Open(units ?? UnitSet.Metric);
        }

        public void Later(double seconds) => Now = Now.AddSeconds(seconds);
    }

    // ── GMP first: the numbers said are GMP's ───────────────────────────────────────────────────────────────

    [Fact]
    public void SD_and_ES_said_are_GMPs_ChargeStats_written_with_GMPs_format()
    {
        Loc.Use("en");
        double[] speeds = [853.2, 857.9, 849.4, 861.0, 855.55];
        var charge = new Charge("", 0, "", false, speeds.Select(v => new Shot("", v, 0, "")).ToList());
        var gmp = ChargeStats.For(charge, null)!;
        var ours = Spoken.Stats(speeds);
        Assert.Equal(5, ours.Shots);
        Assert.Equal(gmp.Velocity.Sd, ours.SdMs);
        Assert.Equal(gmp.Velocity.Es, ours.EsMs);
        Assert.Equal(gmp.Velocity.Avg, ours.VelocityMs);
        Assert.Equal($"SD {UnitConverter.Format(gmp.Velocity.Sd!.Value, 1)}, ES {UnitConverter.Format(gmp.Velocity.Es, 1)}", Spoken.StatsLine(ours, UnitSet.Metric));
        // in feet per second, through the unit GMP's result pages show
        var fps = UnitSet.Imperial.Result(Quantity.Velocity);
        Assert.Equal($"SD {UnitConverter.Format(fps.FromBase(gmp.Velocity.Sd!.Value), 1)}, ES {UnitConverter.Format(fps.FromBase(gmp.Velocity.Es), 1)}",
            Spoken.StatsLine(ours, UnitSet.Imperial));
        // one shot: nothing to say about the string; none counted below zero
        Assert.Null(Spoken.StatsLine(Spoken.Stats([850]), UnitSet.Metric));
        Assert.Equal(1, Spoken.Stats([850, 0, -3]).Shots);
    }

    [Fact]
    public void A_number_said_has_the_languages_decimal_mark_and_no_thousands_separator()
    {
        Assert.Equal("2845.5", Spoken.Number(2845.46, CultureInfo.InvariantCulture));
        Assert.Equal("2845,5", Spoken.Number(2845.46, CultureInfo.GetCultureInfo("de")));
        Assert.Equal(UnitConverter.Format(-0.04, 1), Spoken.Number(-0.04, CultureInfo.InvariantCulture));
        Loc.Use("de");
        try
        {
            Assert.Equal(Loc.F("RangeHands.SayShot", 3, "853,6"), Spoken.Shot(3, 853.6, UnitSet.Metric));
            Assert.Null(Spoken.AfterShot([853.6], 1, 853.6, false, true, UnitSet.Metric));
            Assert.Equal(Spoken.Shot(1, 853.6, UnitSet.Metric), Spoken.AfterShot([853.6], 1, 853.6, true, true, UnitSet.Metric));
            Assert.Null(Spoken.AfterShot([], 1, null, true, true, UnitSet.Metric));
        }
        finally { Loc.Use("en"); }
    }

    // ── keys ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_number_pad_defaults_run_the_bench_and_held_ctrl_or_meta_never_does()
    {
        var d = RangeKeys.Defaults;
        Assert.Equal(HandsActions.Enter, RangeKeys.Resolve(d, "Enter", HandsMods.None));
        Assert.Equal(HandsActions.Enter, RangeKeys.Resolve(d, "Return", HandsMods.None));
        Assert.Equal(HandsActions.Undo, RangeKeys.Resolve(d, "Subtract", HandsMods.None));
        Assert.Equal(HandsActions.Next, RangeKeys.Resolve(d, "Add", HandsMods.None));
        Assert.Equal(HandsActions.Say, RangeKeys.Resolve(d, "Multiply", HandsMods.None));
        Assert.Equal(HandsActions.Cool, RangeKeys.Resolve(d, "Divide", HandsMods.None));
        Assert.Null(RangeKeys.Resolve(d, "Add", HandsMods.Ctrl));
        Assert.Null(RangeKeys.Resolve(d, "Add", HandsMods.Meta));
        Assert.Null(RangeKeys.Resolve(d, "Add", HandsMods.Shift));
        Assert.Null(RangeKeys.Resolve(d, "F9", HandsMods.None));
        Assert.Equal(d.Select(b => b.Key).Distinct().Count(), d.Count);
    }

    [Theory]
    [InlineData("Escape", HandsMods.None, KeyRefusal.Reserved)]
    [InlineData("Tab", HandsMods.None, KeyRefusal.Reserved)]
    [InlineData("LeftShift", HandsMods.Shift, KeyRefusal.ModifierOnly)]
    [InlineData("RightCtrl", HandsMods.Ctrl, KeyRefusal.ModifierOnly)]
    [InlineData("F5", HandsMods.Ctrl, KeyRefusal.Shortcut)]
    [InlineData("S", HandsMods.Meta, KeyRefusal.Shortcut)]
    [InlineData("NumLock", HandsMods.None, KeyRefusal.NumLock)]
    [InlineData("D5", HandsMods.None, KeyRefusal.Typing)]
    [InlineData("NumPad7", HandsMods.None, KeyRefusal.Typing)]
    [InlineData("Decimal", HandsMods.None, KeyRefusal.Typing)]
    [InlineData("OemComma", HandsMods.None, KeyRefusal.Typing)]
    [InlineData("F9", HandsMods.None, KeyRefusal.None)]
    [InlineData("PageDown", HandsMods.None, KeyRefusal.None)]
    [InlineData("B", HandsMods.Shift, KeyRefusal.None)]
    [InlineData("Add", HandsMods.None, KeyRefusal.None)]
    public void A_key_that_cannot_be_an_action_is_refused_with_its_reason(string key, HandsMods mods, KeyRefusal why) =>
        Assert.Equal(why, RangeKeys.Refusal(key, mods));

    [Fact]
    public void One_key_per_action_and_never_one_key_for_two()
    {
        var d = RangeKeys.Defaults;
        Assert.Equal(KeyRefusal.Taken, RangeKeys.Refusal(d, HandsActions.Prev, "Add", HandsMods.None));
        Assert.Equal(KeyRefusal.None, RangeKeys.Refusal(d, HandsActions.Next, "Add", HandsMods.None));   // its own key again
        var b = RangeKeys.With(d, HandsActions.Prev, "PageUp");
        Assert.Equal(HandsActions.Prev, RangeKeys.Resolve(b, "Prior", HandsMods.None));
        b = RangeKeys.With(b, HandsActions.Prev, "F2");
        Assert.Null(RangeKeys.Resolve(b, "PageUp", HandsMods.None));
        Assert.Single(b, x => x.Action == HandsActions.Prev);
        b = RangeKeys.With(b, HandsActions.Prev, null);
        Assert.DoesNotContain(b, x => x.Action == HandsActions.Prev);
        Assert.Equal(HandsActions.All.Where(a => b.Any(x => x.Action == a)), b.Select(x => x.Action));   // in the actions' order
    }

    [Fact]
    public void Keys_are_shown_by_the_names_on_them()
    {
        Loc.Use("en");
        Assert.Equal("Num +", RangeKeys.Show("Add"));
        Assert.Equal("Enter", RangeKeys.Show("Return"));
        Assert.Equal("Page Down", RangeKeys.Show("Next"));
        Assert.Equal("Shift+F9", RangeKeys.Show("F9", HandsMods.Shift));
        Assert.Equal("Shift+Alt+B", RangeKeys.Show("B", HandsMods.Shift | HandsMods.Alt));
    }

    // ── the cool-down ───────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_cool_down_counts_down_and_says_once_that_it_ran_out()
    {
        var t = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        var c = new CoolDown();
        Assert.False(c.Tick(t));
        c.Start(t, 90);
        Assert.Equal(90, c.LeftS(t));
        Assert.Equal(61, c.LeftS(t.AddSeconds(29.5)));   // rounded up
        Assert.False(c.Tick(t.AddSeconds(89)));
        Assert.True(c.Tick(t.AddSeconds(90)));
        Assert.False(c.Tick(t.AddSeconds(91)));
        Assert.False(c.Running);
        c.Start(t, 0);
        Assert.False(c.Running);
    }

    [Theory]
    [InlineData("", 3600, 0)]
    [InlineData("90", 3600, 90)]
    [InlineData(" 1:30 ", 3600, 90)]
    [InlineData("1:00:00", 3600, 3600)]
    [InlineData("1:00:01", 3600, null)]
    [InlineData("1:60", 3600, null)]
    [InlineData("-5", 3600, null)]
    [InlineData("1.5", 3600, null)]
    [InlineData("::", 3600, null)]
    [InlineData("99999999999", 3600, null)]
    [InlineData("abc", 3600, null)]
    public void A_typed_cool_down_reads_as_seconds_or_minutes_and_seconds(string text, int max, int? seconds) =>
        Assert.Equal(seconds, CoolDown.Parse(text, max));

    [Fact]
    public void A_cool_down_is_shown_as_minutes_and_seconds() =>
        Assert.Equal(["0:00", "0:09", "1:30", "59:59", "1:00:00", "1:05:07"],
            new[] { -4, 9, 90, 3599, 3600, 3907 }.Select(CoolDown.Show).ToArray());

    // ── the voice ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_voice_is_picked_for_the_language_by_its_exact_tag_then_its_language()
    {
        IReadOnlyList<(string, IReadOnlyList<int>)> voices =
        [
            ("Hedda", Voices.Languages("407")),        // de-DE
            ("Zira", Voices.Languages("409;9")),       // en-US
            ("Hazel", Voices.Languages("809")),        // en-GB
            ("Broken", Voices.Languages("zz;;")),
        ];
        Assert.Equal(2, Voices.Pick(voices, CultureInfo.GetCultureInfo("en-GB")));
        Assert.Equal(1, Voices.Pick(voices, CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal(0, Voices.Pick(voices, CultureInfo.GetCultureInfo("de-AT")));   // German, any country
        Assert.Equal(0, Voices.Pick(voices, CultureInfo.GetCultureInfo("de")));
        Assert.Equal(-1, Voices.Pick(voices, CultureInfo.GetCultureInfo("fi")));
        Assert.Equal(-1, Voices.Pick([], CultureInfo.GetCultureInfo("en")));
        Assert.Empty(Voices.Languages(null));
        Assert.Empty(Voices.Languages("zz;;"));
        Assert.Equal([0x409, 0x9], Voices.Languages("409;9"));
    }

    [Fact]
    public void Off_the_Mac_speaks_nothing_and_says_why()
    {
        if (OperatingSystem.IsWindows()) return;
        using var v = Voices.System();
        Assert.Equal(VoiceGap.NotWindows, v.Check(CultureInfo.InvariantCulture).Gap);
        v.Speak("nothing", CultureInfo.InvariantCulture, 0);   // quietly nothing
        v.Stop();
    }

    [Theory]
    [InlineData(VoiceGap.NotWindows, "RangeHands.VoiceNotWindows")]
    [InlineData(VoiceGap.NoEngine, "RangeHands.VoiceNoEngine")]
    [InlineData(VoiceGap.NoVoiceForLanguage, "RangeHands.VoiceNoLanguage")]
    public void Without_a_voice_the_option_is_off_and_says_why(VoiceGap gap, string key)
    {
        using var load = OpenCopy();
        var s = new Sheet(load, gap);
        Assert.False(s.Vm.VoiceReady);
        Assert.False(s.Vm.Speaking);
        Assert.Equal(gap == VoiceGap.NoVoiceForLanguage ? Loc.F(key, "English") : Loc.T(key), s.Vm.VoiceState);
        s.Vm.Speaking = true;   // greyed out: stays off, nothing written
        Assert.False(s.Vm.Speaking);
        Assert.False(s.Store.Read(RangeHandsStore.Kind).Data.Voice);
        s.Vm.VelocityText = "850";
        s.Vm.LogShot();
        s.Vm.TestVoice();
        Assert.Empty(s.Voice.Said);
        Assert.Single(s.Vm.Shots);   // the bench works without it
    }

    [Fact]
    public void Turned_on_it_says_each_shot_and_the_strings_SD_and_ES_in_the_rate_chosen()
    {
        using var load = OpenCopy();
        var s = new Sheet(load);
        Assert.True(s.Vm.VoiceReady);
        Assert.Equal(Loc.F("RangeHands.VoiceUses", "Test voice", "English"), s.Vm.VoiceState);
        Assert.False(s.Vm.Speaking);   // off until turned on
        s.Vm.VelocityText = "850";
        s.Vm.LogShot();
        Assert.Empty(s.Voice.Said);
        s.Vm.Speaking = true;
        Assert.True(s.Store.Read(RangeHandsStore.Kind).Data.Voice);
        s.Vm.ChooseRate(s.Vm.Rates[2]);
        s.Vm.VelocityText = "855.5";
        s.Vm.LogShot();
        var said = s.Voice.Said.Single();
        var st = Spoken.Stats([850, 855.5]);
        Assert.Equal($"Shot 2, 855.5. SD {UnitConverter.Format(st.SdMs!.Value, 1)}, ES 5.5", said.Text);
        Assert.Equal((RangeHandsStore.Fast, Loc.Culture.Name), (said.Rate, said.Culture));
        Assert.Equal(Loc.F("RangeHands.StatsLine", 2, Format.In(st.VelocityMs!.Value, UnitSet.Metric.Result(Quantity.Velocity), 1),
            Format.In(st.SdMs.Value, UnitSet.Metric.Result(Quantity.Velocity), 1), "5.5", "m/s"), s.Vm.StatsLine);
        // shots only
        s.Vm.SayStats = false;
        s.Voice.Clear();
        s.Vm.VelocityText = "849";
        s.Vm.LogShot();
        Assert.Equal("Shot 3, 849.0", s.Voice.Last);
        // a shot without a speed says nothing; the test says a sample
        s.Voice.Clear();
        s.Vm.LogShot();
        Assert.Empty(s.Voice.Said);
        s.Vm.TestVoice();
        Assert.Contains(Spoken.Shot(1, RangeHandsViewModel.TestSpeedMs, UnitSet.Metric), s.Voice.Last);
        // read back after the app starts again
        var again = new Sheet(load, store: s.Store);
        Assert.True(again.Vm.Speaking);
        Assert.False(again.Vm.SayStats);
        Assert.True(again.Vm.Rates[2].On);
        s.Vm.Close();
        Assert.True(s.Voice.Stops > 0);
    }

    // ── the bench: keys, waits, barrel temperature, cool-down ───────────────────────────────────────────────

    [Fact]
    public void The_wait_since_the_shot_before_and_the_typed_barrel_temperature_are_logged_with_each_shot()
    {
        using var load = OpenCopy();
        var s = new Sheet(load, units: UnitSet.Imperial);
        Assert.Equal("°F", s.Vm.TemperatureUnit);
        Assert.Equal("ft/s", s.Vm.SpeedUnit);
        s.Vm.BarrelText = "86";
        s.Vm.VelocityText = "2800";
        s.Vm.LogShot();
        s.Later(95.4);
        s.Vm.LogShot();
        s.Later(30);
        s.Vm.BarrelText = "104";
        s.Vm.LogShot();
        var shots = RangeWaitsStore.LoadOf(s.Store.Read(RangeWaitsStore.Kind).Data, LoadLinks.For(load)!)!.Strings.Single().Shots;
        Assert.Equal([null, 95.0, 30.0], shots.Select(x => x.WaitS));
        Assert.Equal(30.0, shots[0].BarrelC!.Value, 9);
        Assert.Null(shots[1].BarrelC);   // the box empties after each shot
        Assert.Equal(40.0, shots[2].BarrelC!.Value, 9);
        Assert.Equal(2800 * 0.3048, shots[0].VelocityMs!.Value, 6);
        Assert.Equal("", s.Vm.BarrelText);
        Assert.Equal(Loc.F("RangeHands.WaitAfter", "1:35"), s.Vm.Shots[1].Wait);
        Assert.Equal(Loc.F("RangeHands.BarrelShown", "104.0", "°F"), s.Vm.Shots[2].Barrel);
        // a wait longer than a day is no cool-down
        s.Later(90_000);
        s.Vm.LogShot();
        Assert.Equal("", s.Vm.Shots[3].Wait);
    }

    [Fact]
    public void A_speed_or_barrel_temperature_that_does_not_read_logs_nothing_and_says_so()
    {
        using var load = OpenCopy();
        var s = new Sheet(load);
        s.Vm.VelocityText = "fast";
        Assert.True(s.Vm.VelocityBad);
        s.Vm.LogShot();
        s.Vm.VelocityText = "";
        s.Vm.BarrelText = "900";
        Assert.True(s.Vm.BarrelBad);
        s.Vm.LogShot();
        Assert.Empty(s.Vm.Shots);
        Assert.Equal([Loc.F("RangeHands.BadSpeed", "fast"), Loc.F("RangeHands.BadBarrel", "900")], s.Said);
    }

    [Fact]
    public void Keys_run_the_bench_and_a_cool_down_starts_after_a_shot_and_after_a_string()
    {
        using var load = OpenCopy();
        var s = new Sheet(load);
        s.Vm.CoolShotText = "1:30";
        s.Vm.CoolStringText = "300";
        Assert.True(s.Vm.CommitCool());
        Assert.Equal((90, 300), (s.Vm.Settings!.CoolShotS, s.Vm.Settings.CoolStringS));
        s.Vm.Speaking = true;
        s.Vm.VelocityText = "850";
        Assert.True(s.Vm.Press("Enter", HandsMods.None));
        Assert.Equal(90, s.Vm.CoolLeftS);
        s.Later(30);
        s.Vm.Tick();
        Assert.Equal(Loc.F("RangeHands.CoolLeft", "1:00"), s.Vm.CoolText);
        s.Voice.Clear();
        s.Later(60);
        s.Vm.Tick();
        s.Vm.Tick();
        Assert.Equal(Loc.T("RangeHands.SayReady"), s.Voice.Said.Single().Text);   // said once
        Assert.Equal(Loc.T("RangeHands.CoolDone"), s.Vm.CoolText);
        // take back by key, then the next string by key
        Assert.True(s.Vm.Press("Enter", HandsMods.None));
        Assert.Equal(2, s.Vm.Shots.Count);
        Assert.True(s.Vm.Press("Subtract", HandsMods.None));
        Assert.Single(s.Vm.Shots);
        Assert.True(s.Vm.Press("Add", HandsMods.None));
        Assert.Equal(300, s.Vm.CoolLeftS);
        Assert.Empty(s.Vm.Shots);
        Assert.Equal(Loc.F("RangeHands.StringOf", Loc.F("RangeHands.StringN", 2), 2, 2), s.Vm.StringTitle);
        Assert.True(s.Vm.Press("Add", HandsMods.None));   // an empty string has no next
        Assert.Equal(Loc.T("RangeHands.EmptyString"), s.Said[^1]);
        s.Vm.Press("Enter", HandsMods.None);
        s.Vm.PrevString();
        Assert.Single(s.Vm.Shots);
        Assert.Equal(Loc.F("RangeHands.StringOf", Loc.F("RangeHands.StringN", 1), 1, 2), s.Vm.StringTitle);
        // the say key, with Ctrl held nothing runs
        s.Voice.Clear();
        Assert.True(s.Vm.Press("Multiply", HandsMods.None));
        Assert.Equal(Loc.T("RangeHands.NoStats"), s.Voice.Last);
        Assert.False(s.Vm.Press("Multiply", HandsMods.Ctrl));
        // off the bench tab keys do nothing
        s.Vm.Tab = RangeHandsViewModel.VoiceTab;
        Assert.False(s.Vm.Press("Enter", HandsMods.None));
        var file = s.Store.Read(RangeWaitsStore.Kind).Data;
        Assert.Equal([1, 1], RangeWaitsStore.LoadOf(file, LoadLinks.For(load)!)!.Strings.Select(x => x.Shots.Count));
    }

    [Fact]
    public void A_key_is_set_by_pressing_it_refused_with_its_reason_and_the_test_press_shows_what_each_does()
    {
        using var load = OpenCopy();
        var s = new Sheet(load);
        s.Vm.Tab = RangeHandsViewModel.KeysTab;
        var prev = s.Vm.KeyRows.Single(r => r.Action == HandsActions.Prev);
        Assert.False(prev.HasKey);
        s.Vm.SetKey(prev);
        Assert.True(prev.Capturing);
        Assert.True(s.Vm.Press("Add", HandsMods.None));   // Next's
        Assert.Equal(Loc.F("RangeHands.RefuseTaken", "Num +", Loc.T("RangeHands.Act.Next")), s.Vm.KeysNote);
        Assert.True(s.Vm.KeysNoteBad);
        s.Vm.Press("D4", HandsMods.None);
        Assert.Equal(Loc.F("RangeHands.RefuseTyping", "4"), s.Vm.KeysNote);
        s.Vm.Press("S", HandsMods.Ctrl);
        Assert.Equal(Loc.F("RangeHands.RefuseShortcut", "S"), s.Vm.KeysNote);
        Assert.True(prev.Capturing);
        s.Vm.Press("PageUp", HandsMods.None);
        Assert.False(prev.Capturing);
        Assert.Equal("Page Up", prev.KeyText);
        Assert.Equal(Loc.F("RangeHands.KeySet", "Page Up", Loc.T("RangeHands.Act.Prev")), s.Vm.KeysNote);
        Assert.True(s.Store.Read(RangeHandsStore.Kind).Data.KeysSet);
        // Esc stops waiting without a key
        s.Vm.SetKey(prev);
        s.Vm.Escape();
        Assert.True(s.Vm.IsOpen);
        Assert.Equal("Page Up", prev.KeyText);
        // the test press
        s.Vm.ToggleTest();
        Assert.True(s.Vm.Testing);
        s.Vm.Press("Prior", HandsMods.None);
        Assert.Equal(Loc.F("RangeHands.TestHit", "Page Up", Loc.T("RangeHands.Act.Prev")), s.Vm.TestLine);
        Assert.True(prev.Tested);
        s.Vm.Press("F7", HandsMods.None);
        Assert.Equal(Loc.F("RangeHands.TestNone", "F7"), s.Vm.TestLine);
        Assert.Empty(s.Vm.Shots);   // testing runs nothing
        s.Vm.Escape();
        Assert.False(s.Vm.Testing);
        Assert.False(prev.Tested);
        // clear, then back to the defaults
        var enter = s.Vm.KeyRows.Single(r => r.Action == HandsActions.Enter);
        s.Vm.ClearKey(enter);
        Assert.False(enter.HasKey);
        Assert.Null(RangeKeys.Resolve(s.Vm.Bindings, "Enter", HandsMods.None));
        s.Vm.ResetKeys();
        Assert.Equal(RangeKeys.Defaults, s.Vm.Bindings);
        Assert.False(prev.HasKey);
        s.Vm.Escape();
        Assert.False(s.Vm.IsOpen);
    }

    [Fact]
    public void Without_a_saved_load_the_bench_says_what_it_needs_and_the_voice_and_keys_still_work()
    {
        var s = new Sheet(null);
        Assert.False(s.Vm.CanLog);
        Assert.Equal(Loc.T("RangeHands.NoLoad"), s.Vm.LoadNote);
        s.Vm.LogShot();
        Assert.Equal(Loc.T("RangeHands.NoLoad"), s.Said.Single());
        Assert.Empty(s.Store.Read(RangeWaitsStore.Kind).Data.Loads);
        s.Vm.Speaking = true;
        s.Vm.TestVoice();
        Assert.Single(s.Voice.Said);
    }

    [Fact]
    public void The_sheet_follows_the_language_and_units()
    {
        using var load = OpenCopy();
        var s = new Sheet(load);
        s.Vm.VelocityText = "850";
        s.Vm.BarrelText = "30";
        s.Vm.LogShot();
        Loc.Use("de");
        try
        {
            s.Vm.Relocalize();
            s.Vm.SetUnits(UnitSet.Imperial);
            Assert.Equal(Loc.T("RangeHands.Tab.Bench"), s.Vm.Tabs[2].Title);
            Assert.Equal(Loc.F("RangeHands.BarrelShown", "86,0", "°F"), s.Vm.Shots[0].Barrel);
            Assert.Equal(Loc.F("RangeHands.VoiceUses", "Test voice", "Deutsch"), s.Vm.VoiceState);
            s.Vm.Speaking = true;
            s.Vm.TestVoice();
            Assert.Equal(Loc.Culture.Name, s.Voice.Said.Single().Culture);
            Assert.StartsWith("de", Loc.Culture.Name);
        }
        finally { Loc.Use("en"); }
    }

    // ── the files ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Settings_out_of_range_are_tidied_and_keys_that_cannot_be_one_are_dropped()
    {
        var f = new RangeHandsFile
        {
            Rate = 9, CoolShotS = -4, CoolStringS = 99_999, KeysSet = true,
            Keys =
            [
                new() { Action = HandsActions.Enter, Key = "Return" },
                new() { Action = HandsActions.Undo, Key = "Enter" },        // Enter is taken
                new() { Action = "fire", Key = "F2" },                      // no such action
                new() { Action = HandsActions.Next, Key = "D1" },           // types
                new() { Action = HandsActions.Prev, Key = "F3", Mods = HandsMods.Ctrl | HandsMods.Shift },   // Ogive's shortcut
                new() { Action = HandsActions.Say, Key = "F6", Mods = HandsMods.Meta },                       // Ogive's shortcut
                new() { Action = HandsActions.Cool, Key = "F4", Mods = HandsMods.Shift | (HandsMods)16 }, // an unknown modifier is let go
                new() { Action = HandsActions.Enter, Key = "F5" },          // Enter has a key
                null!,
            ],
        };
        RangeHandsStore.Tidy(f);
        Assert.Equal((RangeHandsStore.Fast, 0, CoolDown.MaxStringS), (f.Rate, f.CoolShotS, f.CoolStringS));
        Assert.Equal([(HandsActions.Enter, "Enter", HandsMods.None), (HandsActions.Cool, "F4", HandsMods.Shift)],
            f.Keys.Select(k => (k.Action, k.Key, k.Mods)));
        f.Rate = -1;
        RangeHandsStore.Tidy(f);
        Assert.Equal(RangeHandsStore.Slow, f.Rate);
    }

    [Fact]
    public void Waits_are_kept_per_load_and_follow_a_moved_load()
    {
        var f = new RangeWaitsFile();
        var t = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        var a = LoadLinks.Of("/loads/a.grtload", new LoadIdentity("C", "B", "P", "a"));
        var b = LoadLinks.Of("/loads/b.grtload", new LoadIdentity("C", "B", "P2", "b"));
        RangeWaitsStore.Log(f, a, "s1", "String 1", t, 25, 850);
        RangeWaitsStore.Log(f, b, "s1", "String 1", t.AddSeconds(10), null, null);
        var x = RangeWaitsStore.Log(f, a, "s2", "String 2", t.AddSeconds(61), 9999, 9999)!;
        Assert.Equal((2, 1), (f.Loads.Count, x.N));
        Assert.Equal(61.0, x.WaitS);   // since the load's newest shot, in any string
        Assert.Null(x.BarrelC);
        Assert.Null(x.VelocityMs);
        var moved = LoadLinks.Of("/elsewhere/a.grtload", new LoadIdentity("C", "B", "P", "a"));
        var l = RangeWaitsStore.For(f, moved, _ => false);
        Assert.Equal(moved.Path, l.Load.Path);
        Assert.Equal(2, l.Strings.Count);
        Assert.True(RangeWaitsStore.TakeBack(f, moved, "s2"));
        Assert.False(RangeWaitsStore.TakeBack(f, moved, "s2"));
        Assert.False(RangeWaitsStore.TakeBack(f, moved, "nope"));
    }

    [Fact]
    public void A_full_string_takes_no_more_shots_and_says_so()
    {
        using var load = OpenCopy();
        var store = new SideStore(TestHome.NewFolder("hands-full"));
        var link = LoadLinks.For(load)!;
        var book = RangeWaitsStore.Open(store);
        var t = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);
        Assert.True(book.Change(f => { for (int i = 0; i < RangeWaitsStore.MaxShots; i++) RangeWaitsStore.Log(f, link, "b1", "", t.AddSeconds(i), null, null); }, out _));
        var s = new Sheet(load, store: store);
        Assert.Equal(RangeWaitsStore.MaxShots, s.Vm.Shots.Count);
        s.Vm.LogShot();
        Assert.Equal(Loc.F("RangeHands.Full", RangeWaitsStore.MaxShots), s.Said.Single());
        Assert.Equal(RangeWaitsStore.MaxShots, s.Vm.Shots.Count);
    }

    // ── the shell ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_search_box_opens_the_sheet_with_or_without_a_load_and_Esc_closes_it()
    {
        Loc.Use("en");
        using var shell = TestHome.Shell();
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("RangeHands.Title");
        shell.Palette.Items.First(i => i.Title == Loc.T("RangeHands.Title")).Run();
        Assert.True(shell.RangeHands.IsOpen);
        Assert.True(shell.AnyOverlay);
        Assert.True(shell.RangeHands.IsVoiceTab);   // no load: the voice first
        Assert.Equal(OperatingSystem.IsWindows() ? shell.RangeHands.VoiceState : Loc.T("RangeHands.VoiceNotWindows"), shell.RangeHands.VoiceState);
        Assert.True(shell.Escape());
        Assert.False(shell.RangeHands.IsOpen);
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        shell.OpenRangeHands();
        Assert.True(shell.RangeHands.IsOpen);
        shell.CloseSheets();
        Assert.False(shell.AnyOverlay);
    }
}
