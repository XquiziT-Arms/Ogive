using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Learn;
using Xunit;

namespace Ogive.Tests;

/// <summary>"Why it changed" splits the last edit into each changed input's own share, run
/// through GMP's engine, plus what the inputs make together, never scaled to 100 %; the explainer cards' curves are
/// GMP's own runs; the glossary and Ogive's own help are in every language; a late result never lands in a closed sheet.</summary>
[Collection("Language")]
public sealed partial class Round19ExplainTests
{
    static int _copies;
    static string Copy(int example = 0)
    {
        string path = Path.Combine(TestHome.NewFolder("explain-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[example]), path);
        return path;
    }

    static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    /// <summary>A session whose results come back through a queue the test empties itself, as the UI thread would.</summary>
    sealed class Queued : IDisposable
    {
        readonly ConcurrentQueue<Action> _q = new();
        public readonly LoadSession Session;
        public Queued(int example = 0, Settings? settings = null) => Session = LoadSession.Open(Copy(example), settings, _q.Enqueue);
        public void Pump(Func<bool> until)
        {
            var end = DateTime.UtcNow.AddSeconds(60);
            while (true)
            {
                while (_q.TryDequeue(out var a)) a();
                if (until()) return;
                Assert.True(DateTime.UtcNow < end, "timed out");
                Thread.Sleep(5);
            }
        }
        public void Settle() => Pump(() => Session.UpToDate && Session.Latest != null && _q.IsEmpty);
        public void Dispose() => Session.Dispose();
    }

    static Simulation Alone(XDocument load, FieldDef f, double value, Settings settings)
    {
        var copy = new LoadDocument(new XDocument(load));
        LoadEdit.SetBase(copy, f, value);
        return Simulation.Run(copy.Snapshot(), settings);
    }

    // ── why it changed: GMP's engine, one input at a time ───────────────────────────────────────────────────────────

    [Fact]
    public void Each_share_is_GMPs_own_run_of_that_change_alone_to_the_last_digit()
    {
        using var load = LoadSession.Open(Copy());
        var then = load.RunNow();
        var thenLoad = load.Doc.Snapshot();
        double charge = load.GetBase(Fields.Charge), weight = load.GetBase(Fields.BulletWeight);
        load.SetBase(Fields.Charge, charge * 0.98);
        load.SetBase(Fields.BulletWeight, weight * 1.03);
        var now = load.RunNow();

        var why = WhyChanged.Of(new EditPair(thenLoad, then, load.Doc.Snapshot(), now, load.Settings, true), Ct);
        Assert.Equal(now.Result.MuzzleVelocity - then.Result.MuzzleVelocity, why.TotalVelocityMs);
        Assert.Equal(now.Result.MaxPressure - then.Result.MaxPressure, why.TotalPressureBar);
        Assert.Equal(2, why.Rows.Count);
        foreach (var (f, v) in new[] { (Fields.Charge, charge * 0.98), (Fields.BulletWeight, weight * 1.03) })
        {
            var one = Alone(thenLoad, f, v, load.Settings);
            var row = why.Rows.Single(r => r.Field == f);
            Assert.Equal(one.Result.MuzzleVelocity - then.Result.MuzzleVelocity, row.VelocityMs);
            Assert.Equal(one.Result.MaxPressure - then.Result.MaxPressure, row.PressureBar);
            Assert.Equal(100 * row.VelocityMs / why.TotalVelocityMs, row.VelocityPercent);
            Assert.Equal(100 * row.PressureBar / why.TotalPressureBar, row.PressurePercent);
        }
        // what the inputs make together is what is left, on its own line
        Assert.Equal(why.TotalVelocityMs - why.Rows.Sum(r => r.VelocityMs), why.RestVelocityMs);
        Assert.Equal(why.TotalPressureBar - why.Rows.Sum(r => r.PressureBar), why.RestPressureBar);
    }

    [Fact]
    public void Shares_are_never_scaled_to_add_up_to_100_percent()
    {
        // two inputs pulling the same way past the whole move: each keeps its own size, the rest is negative
        var x = new Explanation([new(Fields.Charge, 1, 2, 30, 300), new(Fields.SeatingDepth, 1, 2, 15, 120)], 40, 400);
        var why = WhyChanged.Of(x);
        Assert.Equal(75, why.Rows[0].VelocityPercent);
        Assert.Equal(37.5, why.Rows[1].VelocityPercent);
        Assert.Equal(-12.5, why.RestVelocityPercent);
        Assert.True(why.Rows.Sum(r => r.VelocityPercent!.Value) > 100);
        Assert.Equal(30, why.Rows[0].VelocityMs);
        // a whole move too small to divide by shows no percent at all
        var tiny = WhyChanged.Of(new Explanation([new(Fields.Charge, 1, 2, 0.01, 0.1)], 0.02, 0.2));
        Assert.Null(tiny.Rows[0].VelocityPercent);
        Assert.Null(tiny.Rows[0].PressurePercent);
        Assert.Null(tiny.RestVelocityPercent);
    }

    // ── the last edit ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_drag_is_one_edit_from_where_it_started_to_where_it_ended()
    {
        using var q = new Queued();
        var s = q.Session;
        var watch = EditWatch.For(s);
        s.Recompute();
        q.Settle();
        double charge = s.GetBase(Fields.Charge);
        using (s.UndoStep())
        {
            s.SetBase(Fields.Charge, charge * 0.99);
            q.Settle();   // results land mid-drag: no edit yet
            Assert.Equal(0, watch.Edits);
            s.SetBase(Fields.Charge, charge * 0.98);
            q.Settle();
        }
        q.Pump(() => watch.Edits == 1);
        var last = watch.Last!;
        Assert.Equal(charge, LoadEdit.GetBase(new LoadDocument(new XDocument(last.ThenLoad)), Fields.Charge), 12);
        Assert.Equal(charge * 0.98, LoadEdit.GetBase(new LoadDocument(new XDocument(last.NowLoad)), Fields.Charge), 12);
        Assert.True(last.SameSettings);
        Assert.Equal(last.Now.Result.MuzzleVelocity, s.Latest!.Result.MuzzleVelocity);

        // Undo is an edit of its own, back the other way
        s.Undo();
        q.Settle();
        q.Pump(() => watch.Edits == 2);
        Assert.Equal(charge, LoadEdit.GetBase(new LoadDocument(new XDocument(watch.Last!.NowLoad)), Fields.Charge), 12);
        Assert.Equal(-WhyChanged.Of(last, Ct).TotalVelocityMs, WhyChanged.Of(watch.Last!, Ct).TotalVelocityMs, 9);
    }

    [Fact]
    public void The_first_edit_after_a_load_is_first_shown_is_kept_too()
    {
        // the shell runs a newly shown load on its own thread (no event): the watch takes that result at the first edit
        using var q = new Queued();
        var s = q.Session;
        var watch = EditWatch.For(s);
        var first = s.RunNow();
        s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 1.01);
        q.Settle();
        q.Pump(() => watch.Edits == 1);
        Assert.Same(first, watch.Last!.Then);
    }

    [Fact]
    public void A_settings_change_inside_an_edit_is_marked()
    {
        using var q = new Queued();
        var s = q.Session;
        var watch = EditWatch.For(s);
        s.Recompute();
        q.Settle();
        s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 0.99);
        s.Settings = s.Settings with { Model = InteriorModel.Bnp1 };
        q.Settle();
        q.Pump(() => watch.Edits == 1);
        Assert.False(watch.Last!.SameSettings);
        Assert.False(WhyChanged.SameModel(new Settings(), new Settings { Model = InteriorModel.Bnp1 }));
        Assert.True(WhyChanged.SameModel(new Settings(), new Settings()));
    }

    // ── explainer cards: GMP's engine ───────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("charge")]
    [InlineData("seating")]
    [InlineData("temperature")]
    [InlineData("qex")]
    public void A_cards_points_are_GMPs_own_runs_and_its_own_point_is_the_load(string which)
    {
        var f = which switch { "charge" => Fields.Charge, "seating" => Fields.SeatingDepth, "temperature" => Fields.Temperature, _ => Fields.Qex };
        using var load = LoadSession.Open(Copy());
        var now = load.RunNow();
        var snapshot = load.Doc.Snapshot();
        var curve = InputCurves.Of(snapshot, now, load.Settings, f, Ct)!;
        Assert.True(curve.Drawable);
        var with = LadderSweep.Pinned(snapshot, load.Settings);
        double own = load.GetBase(f);
        var values = InputCurves.Values(f, own);
        for (int i = 0; i < values.Count; i++)
        {
            var direct = i == InputCurves.OwnIndex ? Simulation.Run(snapshot, with) : Alone(snapshot, f, values[i], with);
            Assert.Equal(direct.Result.MuzzleVelocity, curve.Points[i].VelocityMs);
            Assert.Equal(direct.Result.MaxPressure, curve.Points[i].PressureBar);
        }
        // the own point is what the canvas shows for the load
        Assert.Equal(now.Result.MuzzleVelocity, curve.Points[curve.Own].VelocityMs);
        Assert.Equal(now.Result.MaxPressure, curve.Points[curve.Own].PressureBar);
        Assert.Equal(own, curve.Points[curve.Own].Value);
    }

    // ── the sheet ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Without_a_load_the_sheet_opens_at_the_glossary_and_hides_the_load_parts()
    {
        Loc.Use("en");
        var vm = new LearnViewModel();
        vm.Open(UnitSet.Metric);
        Assert.True(vm.IsGlossaryTab);
        Assert.False(vm.Tabs[0].Shown);
        Assert.False(vm.Tabs[1].Shown);
        Assert.Equal(Glossary.Terms.Count, vm.GlossLines.Count);
        vm.GlossSearch = "covolume";
        Assert.Contains(vm.GlossLines, l => l.Id == "covolume");
        vm.GlossSearch = "zzqqxx";
        Assert.True(vm.GlossEmpty);
        vm.ChoosePage(vm.Pages.Single(p => p.Id == HelpPages.Safety));
        Assert.Equal(Loc.T("Guide.safety.Title"), vm.PageTitle);
        Assert.True(vm.Paragraphs.Count >= 3);
        vm.Close();
        Assert.False(vm.IsOpen);
    }

    [Fact]
    public void The_glossary_opens_at_the_entry_an_input_names()
    {
        Loc.Use("en");
        var vm = new LearnViewModel();
        GlossLine? shown = null;
        vm.ShowEntry += l => shown = l;
        vm.Open(UnitSet.Metric, LearnViewModel.GlossaryTab, term: "seatingdepth");
        Assert.Equal("seatingdepth", vm.GlossLines.Single(l => l.Selected).Id);
        Assert.Equal("seatingdepth", shown!.Id);
    }

    [Fact]
    public async Task The_why_part_shows_each_share_and_the_rest_and_the_whole_in_the_units_chosen()
    {
        Loc.Use("en");
        using var q = new Queued();
        var s = q.Session;
        var watch = EditWatch.For(s);
        s.Recompute();
        q.Settle();
        s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 0.98);
        s.SetBase(Fields.CaseVolume, s.GetBase(Fields.CaseVolume) * 1.02);
        q.Settle();
        q.Pump(() => watch.Edits == 1);

        var vm = new LearnViewModel { CurrentLoad = () => s, WhyWork = w => Task.FromResult(w()) };
        vm.Open(UnitSet.Imperial);
        await vm.Working;
        Assert.True(vm.HasWhy);
        Assert.False(vm.HasWhyNote);
        var why = WhyChanged.Of(watch.Last!, Ct);
        var inputs = vm.WhyLines.Where(l => l.IsInput).ToList();
        Assert.Equal(why.Rows.Select(r => r.Field.FullLabel), inputs.Select(l => l.Name));
        Assert.True(vm.WhyLines[^1].IsWhole);
        Assert.Contains(Format.Label(UnitSet.Imperial.Result(Quantity.Velocity)), vm.VelocityHead);
        Assert.Contains(Format.Label(UnitSet.Imperial.Result(Quantity.Pressure)), vm.PressureHead);
        Assert.NotEqual(Format.Label(UnitSet.Metric.Result(Quantity.Pressure)), Format.Label(UnitSet.Imperial.Result(Quantity.Pressure)));
        // the shares as the model gave them, each its own percent of the whole move
        var vu = UnitSet.Imperial.Result(Quantity.Velocity);
        double V(double ms) => vu.FromBase(ms) - vu.FromBase(0);
        Assert.Equal(Format.Signed(V(why.Rows[0].VelocityMs).ToString("+0.0;-0.0;0.0", Loc.Culture)), inputs[0].Velocity);
        Assert.Equal(Format.Signed(why.Rows[0].VelocityPercent!.Value.ToString("0;-0;0", Loc.Culture) + "%"), inputs[0].VelocityShare);
        Assert.Contains("model estimate", Loc.T("Learn.Why.Note"), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_why_result_that_comes_after_the_sheet_closed_is_dropped()
    {
        Loc.Use("en");
        using var q = new Queued();
        var s = q.Session;
        var watch = EditWatch.For(s);
        s.Recompute();
        q.Settle();
        s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 0.98);
        q.Settle();
        q.Pump(() => watch.Edits == 1);

        var held = new TaskCompletionSource<WhyResult>();
        var vm = new LearnViewModel { CurrentLoad = () => s, WhyWork = _ => held.Task };
        vm.Open(UnitSet.Metric);
        Assert.True(vm.WhyBusy);
        vm.Close();
        held.SetResult(WhyChanged.Of(watch.Last!, Ct));   // its own run finished just as the sheet closed
        Assert.False(vm.HasWhy);
        Assert.Empty(vm.WhyLines);
        Assert.False(vm.WhyBusy);
    }

    [Fact]
    public async Task The_cards_draw_GMPs_curves_and_a_late_card_never_lands_in_a_closed_sheet()
    {
        Loc.Use("en");
        using var load = LoadSession.Open(Copy());
        load.RunNow();
        var vm = new LearnViewModel { CurrentLoad = () => load, CurveWork = w => Task.FromResult(w()) };
        vm.Open(UnitSet.Metric, LearnViewModel.InputsTab);
        await vm.Working;
        Assert.Equal(InputCurves.Inputs.Count, vm.Cards.Count);
        var charge = vm.Cards.Single(c => c.Field == Fields.Charge);
        Assert.True(charge.HasCharts);
        // GMP's numbers in the units shown: every step, then the load's own point as a marker of its own
        var curve = InputCurves.Of(load.Doc.Snapshot(), load.Latest!, load.Settings, Fields.Charge, Ct)!;
        var vu = UnitSet.Metric.Result(Quantity.Velocity);
        var pu = UnitSet.Metric.Result(Quantity.Pressure);
        Assert.Equal(2, charge.Chart.Lines.Count);
        // 2.0 access (U10): velocity in the velocity colour, pressure (the second axis) in the pressure colour
        Assert.Equal(0, charge.Chart.Lines[0].Ink);
        Assert.Equal(1, charge.Chart.Lines[0].Ink2);
        Assert.Equal(Ogive.Design.Palette.Light.Pressure, Ogive.Controls.TradeGeometry.Ink(Ogive.Design.Palette.Light, 1).Color);
        Assert.Equal(curve.Points.Select(p => vu.FromBase(p.VelocityMs)), charge.Chart.Lines[0].Points.Select(p => p.Y));
        Assert.Equal(curve.Points.Select(p => pu.FromBase(p.PressureBar)), charge.Chart.Lines[0].Points.Select(p => p.Y2));
        var own = Assert.Single(charge.Chart.Lines[1].Points);
        Assert.Equal(vu.FromBase(curve.Points[curve.Own].VelocityMs), own.Y);
        Assert.Equal(pu.FromBase(curve.MaxAllowedBar), charge.Chart.Ceiling);
        Assert.Equal(2, charge.Chart.CeilingAxis);
        Assert.All(charge.Chart.Lines.SelectMany(l => l.Points), p => Assert.EndsWith(Loc.T("Explorer.ModelEstimate"), p.Readout));
        Assert.EndsWith(Loc.T("Learn.Inputs.Span")[^16..], charge.Span);
        Assert.Contains(Loc.T("Gloss.charge.Text"), charge.Text);
        // every card has a glossary entry to open
        Assert.All(vm.Cards, c => Assert.True(c.HasTerm));
        vm.ShowTerm(charge);
        Assert.True(vm.IsGlossaryTab);
        Assert.Equal("charge", vm.GlossLines.Single(l => l.Selected).Id);

        // held work: the sheet closes before the first card comes back
        var held = new TaskCompletionSource<InputCurve?>();
        var vm2 = new LearnViewModel { CurrentLoad = () => load, CurveWork = _ => held.Task };
        vm2.Open(UnitSet.Metric, LearnViewModel.InputsTab);
        Assert.True(vm2.Cards[0].Busy);
        vm2.Close();
        held.SetResult(InputCurves.Of(load.Doc.Snapshot(), load.Latest!, load.Settings, Fields.Charge, Ct));
        await vm2.Working;
        Assert.All(vm2.Cards, c => Assert.False(c.HasCharts));
    }

    // ── glossary, help and their words ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_glossary_entry_and_help_page_is_written_in_every_language()
    {
        var english = Loc.Texts("en");
        foreach (var (code, _) in Loc.Languages)
        {
            var texts = Loc.Texts(code);
            foreach (var key in Glossary.Terms.SelectMany(t => new[] { t.TermKey, t.TextKey })
                         .Concat(HelpPages.All.Where(p => !p.EnglishOnly).SelectMany(p => new[] { p.TitleKey, p.BodyKey })))
            {
                Assert.True(texts.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v), $"{code}: {key}");
                if (code != "en" && (key.EndsWith(".Text") || key.EndsWith(".Body")))
                    Assert.True(v != english[key], $"{code}: {key} is English");
            }
        }
        Assert.Equal(Glossary.Terms.Count, Glossary.Terms.Select(t => t.Id).Distinct().Count());
        Assert.Contains(HelpPages.All, p => p.Id == HelpPages.Safety);
    }

    [Fact]
    public void An_inputs_tip_names_its_glossary_entry_and_every_card_input_has_one()
    {
        Loc.Use("en");
        foreach (var f in InputCurves.Inputs) Assert.NotNull(Glossary.For(f));
        foreach (var t in Glossary.Terms)
            foreach (var f in t.Fields)
            {
                Assert.Same(t, Glossary.For(f));   // one entry per input
                Assert.Contains(Loc.F("Learn.TipGlossary", t.Term), FieldTips.Of(f, "mm"));
            }
    }

    [GeneratedRegex(@"\b(safe|safer|safely|best|recommend\w*|optimal|optimum|CUP|GRT)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Banned();

    [Fact]
    public void The_new_english_text_gives_no_advice_and_names_no_CUP()
    {
        var en = Loc.Texts("en");
        foreach (var (k, v) in en.Where(e => e.Key.StartsWith("Learn.") || e.Key.StartsWith("Gloss.") || (e.Key.StartsWith("Guide.") && !e.Key.StartsWith("Guide.tribute."))))
            Assert.False(Banned().IsMatch(v), $"{k}: {Banned().Match(v).Value}");
        // every model number on the sheet is called a model estimate
        Assert.Contains("Model estimate", en["Learn.Why.Note"]);
        Assert.Contains("Model estimate", en["Learn.Inputs.Note"]);
        Assert.Contains("Model estimate", en["Learn.Inputs.Span"]);
    }

    [Fact]
    public void The_help_is_in_Ogives_own_words_not_a_copy_of_its_older_strings()
    {
        // no run of eight words from the strings Ogive took over from GMP (the field help) is in the new help
        static IEnumerable<string> Runs(string t)
        {
            var w = Regex.Matches(t.ToLowerInvariant(), @"[\p{L}\p{N}']+").Select(m => m.Value).ToArray();
            for (int i = 0; i + 8 <= w.Length; i++) yield return string.Join(' ', w, i, 8);
        }
        var en = Loc.Texts("en");
        var old = en.Where(e => e.Key.StartsWith("Tips.Help.") || e.Key.StartsWith("Fields.")).SelectMany(e => Runs(e.Value)).ToHashSet();
        foreach (var (k, v) in en.Where(e => e.Key.StartsWith("Gloss.") || e.Key.StartsWith("Guide.")))
            Assert.DoesNotContain(Runs(v), old.Contains);
    }

    // ── The help against GMP's own help ────────────────────────────────────────────────────────

    /// <summary>Runs of seven words shared only because they name a thing: allowed.</summary>
    static readonly string[] NamePhrases = ["with the model of gordon's reloading tool"];

    static IEnumerable<string> Runs7(string t)
    {
        var w = Regex.Matches(t.ToLowerInvariant().Replace('’', '\''), @"[\p{L}\p{N}']+").Select(m => m.Value).ToArray();
        for (int i = 0; i + 7 <= w.Length; i++) yield return string.Join(' ', w, i, 7);
    }

    static string GmpHelp => Path.Combine(GmpLoads.Root, "help", "en");

    static HashSet<string> GmpHelpRuns() =>
        Directory.EnumerateFiles(GmpHelp, "*.txt", SearchOption.AllDirectories).SelectMany(f => Runs7(File.ReadAllText(f))).ToHashSet();

    /// <summary>The first run of seven words the text shares with GMP's help, name phrases aside.</summary>
    static string? SharedWithGmp(string text, HashSet<string> gmp) =>
        Runs7(text).FirstOrDefault(r => gmp.Contains(r) && !NamePhrases.Any(p => p.Contains(r, StringComparison.Ordinal)));

    static IEnumerable<KeyValuePair<string, string>> OwnHelp() => Loc.Texts("en")
        .Where(e => e.Key.StartsWith("Gloss.") || (e.Key.StartsWith("Guide.") && !e.Key.StartsWith("Guide.tribute.")) || e.Key.StartsWith("Learn."));   // Charlie's tribute is his own text

    [Fact]
    public void The_help_shares_no_run_of_seven_words_with_GMPs_help()
    {
        if (!Directory.Exists(GmpHelp)) Assert.Skip("GMP's help is not here: " + GmpHelp);
        var gmp = GmpHelpRuns();
        Assert.NotEmpty(gmp);
        foreach (var (k, v) in OwnHelp())
        {
            string? shared = SharedWithGmp(v, gmp);
            Assert.True(shared is null, $"{k} shares \"{shared}\" with GMP's help");
        }
    }

    [Fact]
    public void A_sentence_planted_from_GMPs_help_is_caught()
    {
        string file = Path.Combine(GmpHelp, "doku", "inputfields-projectile.txt");
        if (!File.Exists(file)) Assert.Skip("GMP's help is not here: " + file);
        var gmp = GmpHelpRuns();
        // the file's first plain sentence of prose (no table, link or heading markup)
        string sentence = File.ReadLines(file).Select(l => l.Trim())
            .Where(l => l.Length > 0 && l.IndexOfAny(['|', '^', '[', '=', '*']) < 0)
            .SelectMany(l => Regex.Split(l, @"(?<=\.)\s+"))
            .First(s => Regex.Matches(s, @"[\p{L}\p{N}']+").Count >= 10);
        Assert.NotNull(SharedWithGmp("Ogive's own words. " + sentence + " More of Ogive's own words.", gmp));
        // the name phrase alone passes
        Assert.Null(SharedWithGmp("It runs each input with the model of Gordon's Reloading Tool, as set.", gmp));
    }
}
