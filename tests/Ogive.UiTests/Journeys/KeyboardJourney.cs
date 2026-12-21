using Avalonia;
using Avalonia.Input;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Ladder;
using Ogive.Features.Shell;

namespace Ogive.Tests.Journeys;

/// <summary>Journey 3: the first run again, with a keyboard and nothing else (Tab, Shift+Tab, arrows, Enter, Esc and the
/// shortcuts). The keys must never lose their place or get stuck, and every step of journey 1 must be reachable.</summary>
public class KeyboardJourney
{
    static string Describe(IInputElement? e) => e is null ? "nothing" : e.GetType().Name + (e is Avalonia.Controls.Control { Name: { Length: > 0 } n } ? "#" + n : "");

    /// <summary>Tabs (or Shift+Tabs) until the focused element satisfies <paramref name="found"/>. Fails when the focus is
    /// lost, or when it goes round without finding it (a stuck or missing stop).</summary>
    static void TabTo(Run run, Func<IInputElement, bool> found, string what, bool back = false, int limit = 400)
    {
        var seen = new HashSet<IInputElement>();
        for (int i = 0; i < limit; i++)
        {
            if (run.Focused is { } now && found(now)) return;
            run.Tab(back);
            var at = run.Focused;
            Assert.True(at != null, $"focus was lost after {i + 1} Tab presses looking for {what}");
            if (!seen.Add(at!) && seen.Count > 1 && i > seen.Count + 2) Assert.Fail($"the keys went round without reaching {what} (stopped on {Describe(at)})");
        }
        Assert.Fail($"{what} was not reached in {limit} Tab presses");
    }

    static bool IsField(IInputElement e, FieldDef def) => e is StyledElement { DataContext: FieldViewModel f } && f.Def == def;

    /// <summary>Command+K, the action's own words typed into the box, Down until it is the chosen line, Enter.</summary>
    static void FromPalette(Run run, string title)
    {
        var palette = run.Shell.Palette;
        run.Chord(PhysicalKey.K);
        Assert.True(palette.IsOpen);
        Assert.IsType<Avalonia.Controls.TextBox>(run.Focused);   // the keys are in the box
        run.Type(title);
        Assert.Contains(palette.Items, i => i.Title == title);
        for (int i = 0; i < palette.Items.Count && palette.Items[palette.SelectedIndex].Title != title; i++) run.Press(PhysicalKey.ArrowDown);
        Assert.Equal(title, palette.Items[palette.SelectedIndex].Title);
        run.Press(PhysicalKey.Enter);
        Assert.False(palette.IsOpen);
    }

    /// <summary>Tabs to a row of numbers, opens it for typing with Enter, types <paramref name="text"/> over what was
    /// there and gives it with Enter.</summary>
    static void TypeInto(Run run, Func<IInputElement, bool> row, string what, string text, bool back = false)
    {
        TabTo(run, row, what, back);
        run.Press(PhysicalKey.Enter);
        Assert.IsType<Avalonia.Controls.TextBox>(run.Focused);
        run.Type(text);
        run.Press(PhysicalKey.Enter);
        Assert.True(row(run.Focused!), $"{what} did not keep the keys after typing: {Describe(run.Focused)}");
    }

    [Fact]
    public void The_first_run_with_the_keyboard_only() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home();
        string sample = home.CopyExample(GmpLoads.Examples[0]);
        // a GMP folder the user has: found by choosing it
        string gmp = Directory.CreateDirectory(Path.Combine(home.Root, "GMP")).FullName;
        File.WriteAllText(Path.Combine(gmp, "GRTMultiPlatform.exe"), "");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(gmp, UserDb.PortableFolderName)).FullName, "propellant.xml"), "<x/>");
        using var run = home.Start();
        var shell = run.Shell;
        // the database opens off the UI thread: the walks start once it is there, as a person's would after the tour
        await run.Until(() => run.DatabaseReady.IsCompleted, "the database");

        // the tour: Right steps on; on its last step Esc ends it. The keys are never nowhere.
        Assert.True(shell.TourOpen);
        for (int i = 0; i < ShellViewModel.TourAll.Length * 2 && !shell.TourLast; i++) run.Press(PhysicalKey.ArrowRight);
        Assert.True(shell.TourLast);
        run.Press(PhysicalKey.Escape);
        Assert.False(shell.TourOpen);
        Assert.True(shell.Prefs.TourDone);

        // the empty load the tour opened is closed (Command+W), then Command+O opens the sample from the dialog
        run.Chord(PhysicalKey.W);
        await run.Until(() => !shell.HasLoad || shell.Tabs.Count == 0, "the empty load to close");
        run.Host.OpenAnswers.Enqueue([sample]);
        run.Chord(PhysicalKey.O);
        await run.Until(() => shell.Session?.Path == sample, "the sample to open");
        await run.Computed();
        Assert.Contains("open", run.Host.Asked);

        // Tab to the charge and seating depth rows; arrows change them
        var s = shell.Session!;
        double charge0 = s.GetBase(Fields.Charge), depth0 = s.GetBase(Fields.SeatingDepth);
        string velocity0 = shell.Canvas.VelocityText;
        TabTo(run, e => IsField(e, Fields.Charge), "the charge");
        await run.Recomputed(() => { for (int i = 0; i < 4; i++) run.Press(PhysicalKey.ArrowUp); });
        Assert.True(IsField(run.Focused!, Fields.Charge), "the charge lost the keys while it was changed: " + Describe(run.Focused));
        TabTo(run, e => IsField(e, Fields.SeatingDepth), "the seating depth");
        await run.Recomputed(() => { for (int i = 0; i < 3; i++) run.Press(PhysicalKey.ArrowDown); });
        double charge1 = s.GetBase(Fields.Charge), depth1 = s.GetBase(Fields.SeatingDepth);
        Assert.True(charge1 > charge0);
        Assert.True(depth1 < depth0);
        string velocity1 = shell.Canvas.VelocityText;
        Assert.NotEqual(velocity0, velocity1);

        // Shift+Tab goes back the way Tab came: the charge is the stop before the seating depth's neighbours
        TabTo(run, e => IsField(e, Fields.Charge), "the charge, backwards", back: true);

        // undo and redo
        run.Focused!.GetType();
        int undone = 0;
        await run.Recomputed(() => { while (s.CanUndo && undone < 30) { run.Chord(PhysicalKey.Z); undone++; } });
        Assert.True(undone >= 2, "one undo per change at least");
        Assert.Equal(charge0, s.GetBase(Fields.Charge), 9);
        Assert.Equal(depth0, s.GetBase(Fields.SeatingDepth), 9);
        Assert.NotNull(run.Focused);
        await run.Recomputed(() => { for (int i = 0; i < undone; i++) run.Chord(PhysicalKey.Z, RawInputModifiers.Shift); });
        Assert.False(s.CanRedo);
        Assert.Equal(charge1, s.GetBase(Fields.Charge), 9);
        Assert.Equal(depth1, s.GetBase(Fields.SeatingDepth), 9);
        Assert.NotNull(run.Focused);

        // the search: Command+K opens it with the keys inside, Esc closes it and gives them back
        run.Chord(PhysicalKey.K);
        Assert.True(shell.Palette.IsOpen);
        Assert.NotNull(run.Focused);
        run.Press(PhysicalKey.Escape);
        Assert.False(shell.Palette.IsOpen);
        Assert.NotNull(run.Focused);

        // a 7-step charge ladder: the action from the search, then From, Step and To typed into their rows
        var ladder = shell.Ladder;
        FromPalette(run, Loc.T("Shell.LadderByCharge"));
        Assert.Equal(Page.Ladder, shell.Page);
        Assert.Equal(LadderAxis.Charge, ladder.Axis);
        var unit = Format.ChargeUnit(shell.Units);
        double lo = Math.Round(unit.FromBase(charge1 * 0.94) * 10) / 10, step = Math.Round(unit.FromBase(charge1 * 0.02) * 10) / 10;
        bool Range(IInputElement e, object range) => e is Ogive.Controls.ScrubField f && ReferenceEquals(f.Field, range);
        // (the rows are From, To, Step; each value given runs the ladder again, so the next row is reached once it has)
        TypeInto(run, e => Range(e, ladder.From), "the ladder's From", lo.ToString("F1", Loc.Culture));
        await run.Until(() => !ladder.Busy, "the ladder");
        TypeInto(run, e => Range(e, ladder.Step), "the ladder's Step", step.ToString("F1", Loc.Culture));
        await run.Until(() => !ladder.Busy, "the ladder");
        TypeInto(run, e => Range(e, ladder.To), "the ladder's To", (lo + 6 * step).ToString("F1", Loc.Culture), back: true);
        await run.Until(() => !ladder.Busy && ladder.Sweep is { } w && w.Points.Count(p => Math.Abs(p.ChargeKg - charge1) > 1e-12) == 7
            && ladder.Rows.Count == w.Points.Count, "the 7-step ladder");
        Assert.Equal(unit.ToBase(lo), ladder.Sweep!.Points.Min(p => p.ChargeKg), 9);

        // the ladder as CSV: the action from the search, the file named in the save dialog
        string csv = Path.Combine(home.Out, "ladder.csv");
        run.Host.TableAnswers.Enqueue(csv);
        FromPalette(run, Loc.T("Shell.ExportTheLadderAsCsv"));
        await run.Until(() => File.Exists(csv) && new FileInfo(csv).Length > 0, "the ladder CSV");
        Assert.Contains(run.Host.Asked, a => a.StartsWith("table:", StringComparison.Ordinal));
        Assert.Equal(ladder.Csv(), File.ReadAllText(csv));         // the ladder on screen, every row

        // the card: Command+P, then Tab to Save in its sheet and Enter; the file named in the save dialog
        run.Chord(PhysicalKey.Digit1);
        run.Tab();                                                  // a page shown by its key starts with no stop chosen
        Assert.NotNull(run.Focused);
        string pdf = Path.Combine(home.Out, "card.pdf");
        run.Host.CardAnswers.Enqueue(pdf);
        run.Chord(PhysicalKey.P);
        await run.Until(() => shell.CardExtra.IsOpen, "the card sheet");
        TabTo(run, e => e is Avalonia.Controls.Button b && b.Command == shell.CardExtra.SaveCommand, "the card's Save");
        run.Press(PhysicalKey.Enter);
        await run.Until(() => !shell.CardExtra.IsOpen && shell.CardWork.IsCompleted && File.Exists(pdf), "the card");
        Assert.Contains(run.Host.Asked, a => a.StartsWith("card:", StringComparison.Ordinal));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdf)[..4]));
        Assert.NotNull(run.Focused);

        // units (Command+U) and theme (Command+Shift+L)
        bool imperial0 = shell.Imperial, dark0 = shell.Dark;
        string velocityShown = shell.Canvas.VelocityText;
        run.Chord(PhysicalKey.U);
        Assert.NotEqual(imperial0, shell.Imperial);
        Assert.NotEqual(velocityShown, shell.Canvas.VelocityText);
        run.Chord(PhysicalKey.L, RawInputModifiers.Shift);
        Assert.NotEqual(dark0, shell.Dark);

        // the GMP folder: the action from the search, the folder picked in the system's dialog
        run.Host.FolderAnswers.Enqueue(gmp);
        FromPalette(run, Loc.T("Library.Choose"));
        await run.Until(() => Prefs.Load().ChosenDatabase == gmp, "the chosen folder to be remembered");
        Assert.Contains("folder", run.Host.Asked);
        run.Chord(PhysicalKey.Digit1);

        // every page: the keys visit stops and come round; Shift+Tab undoes Tab exactly
        foreach (var (key, page) in new[] { (PhysicalKey.Digit2, Page.Ladder), (PhysicalKey.Digit3, Page.Measured), (PhysicalKey.Digit1, Page.Canvas) })
        {
            run.Chord(key);
            Assert.Equal(page, shell.Page);
            // nothing still running behind the page (a ladder or a load run landing would rebuild rows mid-walk)
            await run.Until(() => !ladder.Busy && s.UpToDate, "the page's work to land");
            run.Tab();
            var start = run.Focused;
            Assert.NotNull(start);
            var stops = new List<IInputElement> { start! };
            for (int i = 0; i < 12; i++) { run.Tab(); Assert.True(run.Focused != null, $"focus lost on {page} after {i + 2} Tabs"); stops.Add(run.Focused!); }
            for (int i = stops.Count - 2; i >= 0; i--) { run.Tab(back: true); Assert.True(ReferenceEquals(stops[i], run.Focused), $"Shift+Tab on {page} did not return to {Describe(stops[i])} but {Describe(run.Focused)}"); }
            Assert.True(stops.Distinct().Count() >= 6, $"{page}: Tab only visited {stops.Distinct().Count()} different places");
        }

        // save, close the load and quit: nothing is asked, because nothing is unsaved
        run.Chord(PhysicalKey.S);
        await run.Until(() => !s.Changed, "the save");
        Assert.Equal(charge1, LoadEdit.GetBase(GrtLoadFile.Open(sample), Fields.Charge), 9);
        run.Chord(PhysicalKey.W);
        await run.Until(() => shell.Tabs.Count == 0, "the load to close");
        Assert.Equal(Page.Library, shell.Page);
        Assert.False(shell.ConfirmOpen);
        // quitting is the system's own key (Command+Q, Alt+F4): Ogive has no key of its own for it
        Assert.True(await run.QuitAsync());

        // start again: units, theme and folder as left; Tab to the load among the recent ones and Enter opens it
        using var again = home.Start();
        var next = again.Shell;
        await again.Until(() => again.DatabaseReady.IsCompleted, "the database");
        Assert.Equal(Page.Library, next.Page);
        Assert.NotEqual(imperial0, next.Imperial);
        Assert.NotEqual(dark0, next.Dark);
        Assert.Equal(gmp, next.Prefs.ChosenDatabase);
        TabTo(again, e => e is Avalonia.Controls.Button b && b.Command == next.OpenRecentCommand && Equals(b.CommandParameter, sample), "the load among the recent ones");
        again.Press(PhysicalKey.Enter);
        await again.Until(() => next.Session?.Path == sample, "the recent load to open");
        await again.Computed();
        Assert.Equal(charge1, next.Session!.GetBase(Fields.Charge), 9);
        Assert.True(await again.QuitAsync());
    });
}
