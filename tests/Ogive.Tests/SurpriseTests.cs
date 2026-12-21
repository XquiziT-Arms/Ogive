using Avalonia.Input;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>the extras. Each explains how the simulation answers; none of them proposes a load.</summary>
public class SurpriseTests
{
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    [Fact]
    public void The_keyboard_sheet_lists_every_command_key_the_window_answers_to()
    {
        foreach (bool mac in new[] { false, true })
        {
            var groups = Shortcuts.Groups(mac);
            Assert.Equal(4, groups.Count);
            // The "From GMP" note lists GMP's keys, not the window's; its heading line has no keys
            var gmp = Shortcuts.FromGmp(mac).Select(l => l.Text).ToHashSet();
            var lines = groups.SelectMany(g => g.Lines).Where(l => !gmp.Contains(l.Text)).ToList();
            Assert.Equal(gmp.Count, groups.SelectMany(g => g.Lines).Count(l => gmp.Contains(l.Text)));
            Assert.All(lines, l => { Assert.NotEmpty(l.Keys); Assert.False(string.IsNullOrWhiteSpace(l.Text)); });
            string cmd = mac ? "⌘" : "Ctrl";
            foreach (string key in new[] { "N", "O", "S", "W", "Z", "K", "1", "2", "3", "D", "U", "L", "B" })
                Assert.Contains(lines, l => l.Keys[0] == cmd && l.Keys[^1] == key);
            // no two lines claim the same keys, but F1, which does one thing in each place (elsewhere this
            // sheet, inside a sheet its help page, on an input's tip its glossary entry)
            var plain = lines.Where(l => !l.Keys.SequenceEqual(["F1"])).ToList();
            Assert.Equal(plain.Count, plain.Select(l => string.Join("+", l.Keys)).Distinct().Count());
            Assert.Equal(["Keys.ThisSheet", "Keys.SheetHelp", "Keys.TipGlossary"],
                new[] { "Keys.ThisSheet", "Keys.SheetHelp", "Keys.TipGlossary" }.Where(k => lines.Any(l => l.Keys.SequenceEqual(["F1"]) && l.Text == Loc.T(k))));
            Assert.Equal(3, lines.Count(l => l.Keys.SequenceEqual(["F1"])));
        }
    }

    [Fact]
    public void The_sheet_opens_on_the_question_mark_but_not_while_typing()
    {
        Assert.True(Shortcuts.OpensSheet(Key.OemQuestion, command: false, typing: false));
        Assert.False(Shortcuts.OpensSheet(Key.OemQuestion, command: false, typing: true));
        Assert.True(Shortcuts.OpensSheet(Key.OemQuestion, command: true, typing: true));
        Assert.True(Shortcuts.OpensSheet(Key.F1, command: false, typing: true));
        Assert.False(Shortcuts.OpensSheet(Key.K, command: true, typing: false));
    }

    [Fact]
    public void The_sheet_is_an_overlay_that_escape_closes_and_the_palette_offers()
    {
        using var shell = TestHome.Shell();
        shell.ShowShortcuts();
        Assert.True(shell.ShortcutsOpen && shell.AnyOverlay);
        Assert.True(shell.Escape());
        Assert.False(shell.ShortcutsOpen);

        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Keys.Title");
        Assert.Contains(shell.Palette.Items, i => i.Title == Loc.T("Keys.Title"));
    }

    [Fact]
    public void A_drag_tells_the_charts_to_keep_a_ghost_and_stays_one_undo_step()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var (canvas, session) = (shell.Canvas, shell.Session!);
        double charge = session.GetBase(Fields.Charge);

        canvas.SliderDragStarted();
        Assert.True(canvas.Scrubbing);
        session.SetBase(Fields.Charge, charge * 0.98);
        session.SetBase(Fields.Charge, charge * 0.97);
        canvas.SliderDragEnded();
        Assert.False(canvas.Scrubbing);
        shell.Undo();
        Assert.Equal(charge, session.GetBase(Fields.Charge), 12);

        var field = canvas.Groups.SelectMany(g => g.Fields).First(f => f.Def == Fields.Charge);
        using (field.BeginScrub()) Assert.True(canvas.Scrubbing);
        Assert.False(canvas.Scrubbing);
    }

    [Fact]
    public void What_changed_lists_each_differing_input_and_its_lines_add_up_to_the_whole()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var (canvas, session) = (shell.Canvas, shell.Session!);
        canvas.Post = a => a();
        session.RunNow();
        var pinned = session.Doc.Snapshot();
        var then = session.Latest!;
        double charge = session.GetBase(Fields.Charge), seat = session.GetBase(Fields.SeatingDepth);
        session.SetBase(Fields.Charge, charge * 0.985);
        session.SetBase(Fields.SeatingDepth, seat + 0.0004);
        var now = session.RunNow();

        var e = Explain.Of(pinned, then, session.Doc.Snapshot(), now, session.Settings, TestContext.Current.CancellationToken);
        // the overall length only followed the seating depth: it is not a change of its own
        Assert.Equal([Fields.Charge, Fields.SeatingDepth], e.Shares.Select(s => s.Field).OrderBy(f => f == Fields.Charge ? 0 : 1));
        Assert.Equal(now.Result.MuzzleVelocity - then.Result.MuzzleVelocity, e.TotalVelocityMs, 9);
        Assert.Equal(now.Result.MaxPressure - then.Result.MaxPressure, e.TotalPressureBar, 9);
        // small changes: the single shares come close to the whole, and with the rest they are the whole
        Assert.InRange(Math.Abs(e.RestVelocityMs), 0, Math.Abs(e.TotalVelocityMs) * 0.05);
        Assert.InRange(Math.Abs(e.RestPressureBar), 0, Math.Abs(e.TotalPressureBar) * 0.05);
        Assert.Equal(e.TotalVelocityMs, e.Shares.Sum(s => s.VelocityMs) + e.RestVelocityMs, 9);

        // each share is the engine's own answer for that one change
        var alone = new Grt.Core.LoadDocument(new System.Xml.Linq.XDocument(pinned));
        LoadEdit.SetBase(alone, Fields.Charge, charge * 0.985);
        var one = Simulation.Run(alone.Snapshot(), session.Settings);
        Assert.Equal(one.Result.MuzzleVelocity - then.Result.MuzzleVelocity, e.Shares.Single(s => s.Field == Fields.Charge).VelocityMs, 9);
    }

    [Fact]
    public async Task The_what_changed_card_opens_from_a_pin_and_follows_the_load()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var (canvas, session) = (shell.Canvas, shell.Session!);
        canvas.Post = a => a();
        canvas.Show(session.RunNow());
        Assert.True(canvas.PinCurrent());
        var pin = canvas.Pins[0];

        pin.ExplainCommand.Execute(null);
        await canvas.Explaining;
        Assert.True(canvas.HasExplain && canvas.ExplainEmpty);
        Assert.Empty(canvas.ExplainRows);

        session.SetBase(Fields.Charge, session.GetBase(Fields.Charge) * 0.98);
        canvas.Show(session.RunNow());
        await canvas.Explaining;
        Assert.False(canvas.ExplainEmpty);
        var row = Assert.Single(canvas.ExplainRows, r => !r.Rest);
        Assert.Equal(Fields.Charge.FullLabel, row.Name);
        Assert.StartsWith("−", row.Velocity);
        Assert.Contains("→", row.Change);
        // one changed input: its line is the whole difference, as the chip shows it
        Assert.StartsWith(row.Velocity + " ", pin.DeltaVelocity);

        // two inputs: the lines still add up to the chip's own whole numbers
        session.SetBase(Fields.SeatingDepth, session.GetBase(Fields.SeatingDepth) + 0.0006);
        canvas.Show(session.RunNow());
        await canvas.Explaining;
        Assert.True(canvas.ExplainRows.Count >= 2);
        double Sum(Func<ExplainRow, string> of) => canvas.ExplainRows.Sum(r => double.Parse(of(r).Replace("−", "-").Replace("+", ""), Loc.Culture));
        double Chip(string text) => double.Parse(text[..text.IndexOf(' ')].Replace("−", "-").Replace("+", "").Replace("±", ""), Loc.Culture);
        Assert.Equal(Chip(pin.DeltaVelocity), Sum(r => r.Velocity));
        Assert.Equal(Chip(pin.DeltaPressure), Sum(r => r.Pressure));
        Assert.Equal([3, -2, 1], CanvasViewModel.Allot([2.6, -2.4, 0.4], 2));

        Assert.True(shell.Escape());
        Assert.False(canvas.HasExplain);
        pin.RemoveCommand.Execute(null);
        Assert.Null(canvas.Explained);
    }

    [Fact]
    public void About_names_the_engine_and_Gordon_and_no_organisation()
    {
        using var shell = TestHome.Shell();
        Assert.Matches(@"^\d+\.\d+\.\d+$", ShellViewModel.EngineVersion);
        Assert.Contains(ShellViewModel.EngineVersion, shell.EngineText);
        foreach (var (code, _) in Loc.Languages)
        {
            var text = Loc.Texts(code);
            Assert.Contains("Gordon's Reloading Tool", text["About.Gordon"]);
            foreach (string key in text.Keys.Where(k => k.StartsWith("About.", StringComparison.Ordinal)))
            {
                Assert.DoesNotContain("grtools", text[key], StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("GRT", text[key]);
            }
        }
        // the shortcut sheet is one click from About, and so is less motion
        shell.AboutOpen = true;
        shell.ShortcutsFromAboutCommand.Execute(null);
        Assert.True(shell.ShortcutsOpen && !shell.AboutOpen);
        bool was = shell.ReduceMotion;
        shell.ToggleReduceMotionCommand.Execute(null);
        Assert.Equal(!was, shell.Prefs.ReduceMotion);
    }

    [Fact]
    public void Sensitivity_is_the_engines_own_answer_for_each_input_alone()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var session = shell.Session!;
        var now = session.RunNow();
        var load = session.Doc.Snapshot();
        string before = load.ToString();
        double own = session.GetBase(Fields.Temperature);
        var e = Sensitivity.Of(load, now, session.Settings, [own - 20, own, own + 20], TestContext.Current.CancellationToken);
        Assert.Equal(before, load.ToString());
        Assert.Equal(before, session.Doc.Snapshot().ToString());

        // a row is two engine runs with that one input 1 % up and down
        var row = e.Rows.Single(r => r.Field == Fields.Charge);
        double charge = session.GetBase(Fields.Charge);
        var up = Simulation.Run(LadderSweep.At(load, LadderAxis.Charge, charge * 1.01), session.Settings);
        Assert.Equal(up.Result.MaxPressure / now.Result.MaxPressure - 1, row.PressureUp, 12);
        Assert.Equal(up.Result.MuzzleVelocity / now.Result.MuzzleVelocity - 1, row.VelocityUp, 12);
        Assert.True(row.PressureUp > 0 && row.PressureDown < 0);
        Assert.Contains(e.Rows, r => r.Field == Fields.CaseVolume && r.PressureUp < 0);

        // the sweep's point at the load's own temperature is the load's own result
        Assert.Equal(now.Result.MaxPressure, e.Temperature[1].PressureBar, 9);
        Assert.Equal(own, e.LoadTemperature, 9);
        if (e.TemperatureMatters)
        {
            Assert.NotNull(e.PerDegree);
            Assert.Equal((e.Temperature[1].PressureBar - e.Temperature[0].PressureBar) / 20, e.PerDegree!.Value.PressureBar, 9);
        }
        // the wall is where the sweep crosses the limit, and nowhere when it never does
        var low = e with { MaxAllowedBar = e.Temperature.Max(p => p.PressureBar) * 2 };
        Assert.Null(low.LimitTemperature);
        Assert.False(low.OverThroughout);
        var over = e with { MaxAllowedBar = e.Temperature.Min(p => p.PressureBar) * 0.5 };
        Assert.True(over.OverThroughout);
        Assert.Null(over.LimitTemperature);
    }

    [Fact]
    public async Task The_sensitivity_view_runs_only_while_open_and_changes_nothing()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var (canvas, session) = (shell.Canvas, shell.Session!);
        canvas.Post = a => a();
        canvas.Show(session.RunNow());
        Assert.False(canvas.HasSense);
        Assert.Empty(canvas.SenseLines);
        string before = session.Doc.Snapshot().ToString();
        bool undo = session.CanUndo;

        canvas.ShowSenseCommand.Execute(null);
        await canvas.Sensing;
        Assert.True(canvas.HasSense && canvas.IsSense);
        Assert.InRange(canvas.SenseLines.Count, 3, 8);
        // the biggest mover first, and its bar fills the row
        Assert.Equal(canvas.SenseLines.Max(l => Math.Max(Math.Abs(l.Up), Math.Abs(l.Down))), Math.Max(Math.Abs(canvas.SenseLines[0].Up), Math.Abs(canvas.SenseLines[0].Down)), 12);
        Assert.Equal(canvas.SenseLines[0].Scale, Math.Max(Math.Abs(canvas.SenseLines[0].Up), Math.Abs(canvas.SenseLines[0].Down)), 12);
        Assert.All(canvas.SenseLines, l => Assert.EndsWith(" %", l.Text));
        Assert.True(canvas.SenseChart.X.Length >= 13);
        Assert.NotNull(canvas.SenseChart.Limit);
        Assert.Equal(before, session.Doc.Snapshot().ToString());
        Assert.Equal(undo, session.CanUndo);

        var pressure = canvas.SenseLines.Select(l => l.Text).ToList();
        canvas.SenseVelocityCommand.Execute(null);
        Assert.NotEqual(pressure, canvas.SenseLines.Select(l => l.Text).ToList());

        // metric: the sweep is re-run on round Celsius steps
        shell.Imperial = false;
        await canvas.Sensing;
        Assert.Equal(-20, canvas.SenseChart.X[0], 6);
        Assert.Equal(50, canvas.SenseChart.X[^1], 6);
    }

    [Fact]
    public void The_tour_runs_once_ends_only_on_I_understand_and_changes_no_load()
    {
        using var shell = TestHome.Shell();
        Assert.False(shell.Prefs.TourDone);
        shell.FirstRun();
        Assert.True(shell.TourOpen && shell.AnyOverlay);
        Assert.Equal(1, shell.TourStep);
        Assert.Equal(Page.Canvas, shell.Page);
        Assert.NotNull(shell.Session);           // an empty load to point at
        Assert.False(shell.Session!.Changed);
        Assert.Equal(Loc.T("Tour.Next"), shell.TourNextText);

        // Escape and Skip go to the note first, so it is always seen
        Assert.True(shell.Escape());
        Assert.True(shell.TourOpen && shell.TourLast);
        Assert.Equal(Loc.T("Tour.IUnderstand"), shell.TourNextText);
        Assert.Contains("K", shell.TourTitle);
        shell.TourBack();
        Assert.Equal(shell.TourSteps - 1, shell.TourStep);
        shell.TourNext();
        Assert.False(shell.Prefs.TourDone);
        shell.TourNext();                        // "I understand"
        Assert.False(shell.TourOpen);
        Assert.True(shell.Prefs.TourDone);
        Assert.Equal(Page.Library, shell.Page);   // Home, and the empty load the tour opened is gone
        Assert.Empty(shell.Tabs);

        // seen once: not again by itself, but again when asked, on the load that is open
        shell.FirstRun();
        Assert.False(shell.TourOpen);
        Assert.True(shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0])));
        int tabs = shell.Tabs.Count;
        shell.StartTour();
        Assert.True(shell.TourOpen);
        Assert.Equal(tabs, shell.Tabs.Count);
        Assert.False(shell.Session!.Changed);

        // no step gives a charge, a number or a promise; the last one carries the note
        foreach (var key in new[] { "Tour.PickText", "Tour.DragText", "Tour.AssistText", "Tour.PinText", "Tour.LadderText", "Tour.MeasuredText", "Tour.CardText", "Tour.FindText", "Tour.Hint" })
            Assert.DoesNotMatch(@"\d", Loc.T(key).Replace("{0}", ""));   // the key name is filled in, no number is written
    }

    sealed class CardHost(string? path) : IShellHost
    {
        public string? Suggested;
        public (Ogive.Features.Card.LoadCardModel Card, string Path)? Saved;
        public Task<IReadOnlyList<string>> PickOpenAsync() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveTableAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveCardAsync(string suggestedName) { Suggested = suggestedName; return Task.FromResult(path); }
        public void SaveCard(Ogive.Features.Card.LoadCardModel card, string path, Ogive.Features.Card.CardPaper paper) => Saved = (card, path);
        public Task CopyTextAsync(string text) => Task.CompletedTask;
        public void ApplyTheme(bool dark) { }
        public void ApplyMotion(bool on) { }
    }

    [Fact]
    public async Task The_load_card_carries_the_stamp_the_limit_and_the_share_of_it()
    {
        using var shell = TestHome.Shell();
        var host = new CardHost("card.pdf");
        shell.Host = host;
        // nothing to print before there is a result
        Assert.Null(shell.LoadCard());
        await shell.SaveCardAsync();
        Assert.False(shell.CardExtra.IsOpen);
        Assert.Null(host.Saved);

        Assert.True(shell.OpenPath(Load(0)));
        var session = shell.Session!;
        var sim = session.RunNow();
        shell.Canvas.Show(sim);
        string before = session.Doc.Snapshot().ToString();
        var card = shell.LoadCard()!;
        Assert.Equal(Loc.T("Card.Stamp"), card.Stamp);
        Assert.Contains("not load data", card.Stamp, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not load data", card.Footer, StringComparison.OrdinalIgnoreCase);
        // the limit and the share of it are the canvas's own numbers
        Assert.Equal(Format.Pressure(sim.MaxAllowedBar, shell.Units), card.LimitText);
        Assert.Equal(Format.OfLimit(sim.PressureRatio) + " %", card.PercentText);
        Assert.Equal(shell.Canvas.PressureText, card.PressureText);
        Assert.Equal(shell.Canvas.VelocityText, card.VelocityText);
        Assert.Equal(shell.Canvas.LevelText, card.LevelText);
        Assert.Equal(sim.MaxAllowedBar > 0 ? shell.Canvas.PressureChart.Limit : null, card.PressureChart.Limit);
        Assert.Empty(card.PressureChart.Overlays);
        // every input the inspector shows is on it
        var rows = card.Left.Concat(card.Right).SelectMany(g => g.Rows).ToList();
        Assert.Equal(shell.Canvas.Groups.Sum(g => g.Fields.Count(f => f.IsOpen)), rows.Count);
        Assert.Contains(rows, r => r.Label == Fields.Charge.Label && r.Value == shell.Canvas.ChargeText);
        Assert.EndsWith(": Gordon's", card.ModelLine);
        Assert.Contains(ShellViewModel.Version, card.MadeLine);
        Assert.Contains("GMP", card.MadeLine);

        await shell.SaveCardAsync();
        // the card sheet asks for the paper first (and for the extras, when the load has them); Save then picks the file
        Assert.True(shell.CardExtra.IsOpen);
        shell.CardExtra.SaveCommand.Execute(null);
        await shell.CardWork;
        Assert.EndsWith(".pdf", host.Suggested);
        Assert.Equal("card.pdf", host.Saved!.Value.Path);
        Assert.Equal(before, session.Doc.Snapshot().ToString());
        Assert.False(session.Changed);
    }
}
