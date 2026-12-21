using System.Globalization;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Ladder;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>What the review found, pinned down.</summary>
public class ReviewFixTests
{
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    // 1 ── start pressure reaches the bullet's entry

    [Fact]
    public void A_start_pressure_edit_is_in_the_saved_bullet()
    {
        var user = new UserDb(TestHome.NewFolder("userdb"));
        using var session = LoadSession.Open(Load(0));
        var (maker, name, lot) = UserEntries.Names("projectile", session.Doc);
        UserEntries.Save(user, NoLibrary, "projectile", session.Doc, maker, name, lot);

        double bar = Math.Round(session.GetBase(Fields.StartPressure)) + 37;
        session.SetBase(Fields.StartPressure, bar);
        Assert.Equal(bar, session.Doc.GetNumber("caliber", "ps"), 9);         // what the solver reads
        Assert.Equal(bar, session.Doc.GetNumber("projectile", "gpressure"), 9);   // what GMP's row and the entry hold
        Assert.Equal(EntryState.Differs, UserEntries.State(user, "projectile", session.Doc));

        UserEntries.Save(user, NoLibrary, "projectile", session.Doc, maker, name, lot);
        var entry = Assert.Single(user.Entries("projectile"));
        Assert.Equal(bar, double.Parse(entry.Get("gpressure"), Inv), 9);
        Assert.Equal(EntryState.Saved, UserEntries.State(user, "projectile", session.Doc));

        // the entry gives the start pressure back to a load, by GMP's own pick
        using var other = LoadSession.Open(Load(1));
        DbEntry.Apply("projectile", entry.Get, other.Doc);
        Assert.Equal(bar, other.GetBase(Fields.StartPressure), 9);

        session.Undo();
        Assert.NotEqual(bar, session.Doc.GetNumber("projectile", "gpressure"));   // one undo step takes both back
        Assert.NotEqual(bar, session.Doc.GetNumber("caliber", "ps"));
    }

    // 2 ── barrel-time nodes: half nodes unless switched off

    [Fact]
    public void Barrel_time_lists_half_nodes_by_default_and_remembers_the_switch()
    {
        var load = GrtLoadFile.Open(Load(0)).Snapshot();
        var sim = Simulation.Run(load, new Settings());
        var gmp = ObtTool.Listed(Obt.Nodes(sim.BarrelLengthM, sim.Result.BulletLeadTime10Pmax, true)).Item1;
        var full = ObtTool.Listed(Obt.Nodes(sim.BarrelLengthM, sim.Result.BulletLeadTime10Pmax, false)).Item1;
        Assert.Equal(gmp, BarrelTiming.Of(sim).Nodes.Select(n => n.Node));
        Assert.Equal(full, BarrelTiming.Of(sim, false).Nodes.Select(n => n.Node));
        Assert.NotEqual(gmp.Count, full.Count);
        Assert.True(new Prefs().HalfNodes);

        string file = Path.Combine(TestHome.NewFolder("prefs"), "prefs.json");
        var prefs = Prefs.Load(file);
        TestHome.Scope();
        using (var shell = new ShellViewModel(prefs, NoLibrary, TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb"))))
        {
            Assert.True(shell.Canvas.HalfNodes);
            Assert.True(shell.OpenPath(Load(0)));
            shell.Canvas.Show(shell.Session!.RunNow());
            Assert.Equal(gmp.Count, shell.Canvas.TimingRows.Count);
            shell.Canvas.HalfNodes = false;
            Assert.Equal(full.Count, shell.Canvas.TimingRows.Count);
            Assert.False(prefs.HalfNodes);
        }
        var again = new Prefs { HalfNodes = false };
        TestHome.Scope();
        using var second = new ShellViewModel(again, NoLibrary, TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
        Assert.False(second.Canvas.HalfNodes);
    }

    // 3 ── typed numbers, by GMP's rules

    [Theory]
    [InlineData("41,5", 41.5)]
    [InlineData("41.5", 41.5)]
    [InlineData(" 0,264 ", 0.264)]
    [InlineData("-2,5", -2.5)]
    [InlineData("1e3", 1000)]
    [InlineData("62,00", 62)]
    [InlineData("62,0000", 62)]
    [InlineData("0,123", 0.123)]
    public void A_single_comma_is_a_decimal_point(string text, double expected)
    {
        Assert.True(Format.TryParse(text, out double v));
        Assert.Equal(expected, v, 12);
    }

    [Theory]
    [InlineData("62,000")]      // ambiguous: 62000 with a thousands separator, or 62
    [InlineData("-2,850")]
    [InlineData("1,234,567")]
    [InlineData("1e400")]       // not finite
    [InlineData("-1e400")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("abc")]
    [InlineData("")]
    public void What_is_not_a_plain_finite_number_is_refused(string text) => Assert.False(Format.TryParse(text, out _));

    [Fact]
    public void An_ambiguous_comma_is_explained_and_a_decimal_comma_culture_takes_it()
    {
        Assert.True(Format.TryParse("62,000", CultureInfo.GetCultureInfo("de-DE"), out double v));
        Assert.Equal(62, v);
        string hint = Format.NotANumberHint("62,000");
        Assert.Contains("62000", hint);
        Assert.Contains("62.000", hint);

        // the canvas: "41,5" lands as 41.5 (it was 415), and the refused one is said and changes nothing
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var barrel = shell.Canvas.Groups.SelectMany(g => g.Fields).First(f => f.Def == Fields.BarrelLength);
        Assert.True(barrel.Commit("24,5"));
        Assert.Equal(24.5 * 0.0254, shell.Session!.GetBase(Fields.BarrelLength), 9);
        double before = shell.Session!.GetBase(Fields.MaxPressure);
        var limit = shell.Canvas.Groups.SelectMany(g => g.Fields).First(f => f.Def == Fields.MaxPressure);
        Assert.False(limit.Commit("62,000"));
        Assert.Equal(before, shell.Session.GetBase(Fields.MaxPressure));
        Assert.Contains("62000", shell.Toast);
    }

    // 4 ── CBTO follows the seating depth

    static LoadSession WithComparator(out double cbto)
    {
        var session = LoadSession.Open(Load(0));
        double caselen = session.GetBase(Fields.CaseLength), depth = session.GetBase(Fields.SeatingDepth), bbto = 0.0102;
        cbto = caselen - depth + bbto;
        session.Doc.SetNumber("projectile", "bbto", bbto * 1000, "mm");
        session.Doc.SetNumber("projectile", "cbto", cbto * 1000, "mm");
        return session;
    }

    [Fact]
    public void A_seating_depth_or_length_edit_moves_CBTO_as_GMP_does()
    {
        using var session = WithComparator(out double cbto);
        double depth = session.GetBase(Fields.SeatingDepth), oal = session.GetBase(Fields.Oal);

        session.SetBase(Fields.SeatingDepth, depth + 0.0005);
        Assert.Equal((cbto - 0.0005) * 1000, session.Doc.GetNumber("projectile", "cbto"), 6);
        Assert.Equal(oal - 0.0005, session.GetBase(Fields.Oal), 9);
        session.Undo();
        Assert.Equal(cbto * 1000, session.Doc.GetNumber("projectile", "cbto"), 6);   // one undo step

        session.SetBase(Fields.Oal, oal + 0.001);   // longer cartridge: the bullet sits 1 mm less deep
        Assert.Equal((cbto + 0.001) * 1000, session.Doc.GetNumber("projectile", "cbto"), 6);

        // without both comparator lengths nothing is written (GMP's condition)
        using var plain = LoadSession.Open(Load(0));
        plain.SetBase(Fields.SeatingDepth, plain.GetBase(Fields.SeatingDepth) + 0.0005);
        Assert.False(plain.Doc.GetNumber("projectile", "cbto") > 0);
    }

    [Fact]
    public void A_seating_depth_ladder_step_carries_its_CBTO_and_applying_it_writes_it()
    {
        using var session = WithComparator(out double cbto);
        double depth = session.GetBase(Fields.SeatingDepth);
        var step = new LoadDocument(LadderSweep.At(session.Doc.Snapshot(), LadderAxis.SeatingDepth, depth + 0.001));
        Assert.Equal((cbto - 0.001) * 1000, step.GetNumber("projectile", "cbto"), 6);

        var ladder = new LadderViewModel { Axis = LadderAxis.SeatingDepth };
        ladder.Attach(session, UnitSet.Metric);
        ladder.RefreshNow();
        int row = ladder.Rows.First(r => r.Valid && !r.IsLoad).Index;
        ladder.Select(row);
        double picked = ladder.Sweep!.Points[row].Value;
        Assert.True(ladder.ApplySelected());
        Assert.Equal((cbto - (picked - depth)) * 1000, session.Doc.GetNumber("projectile", "cbto"), 6);
    }

    // 5 ── a sweep never lands in another tab

    [Fact]
    public async Task A_sweep_still_running_when_the_tab_changes_is_dropped()
    {
        using var a = LoadSession.Open(Load(0));
        using var b = LoadSession.Open(Load(1));
        var posted = new List<Action>();
        var ladder = new LadderViewModel { Post = posted.Add };
        ladder.Attach(a, UnitSet.Metric);
        ladder.Refresh();
        Assert.True(ladder.Busy);
        var running = ladder.Running;

        ladder.Attach(b, UnitSet.Metric);   // the tab changes while A's sweep runs
        Assert.False(ladder.Busy);
        await running;
        foreach (var action in posted.ToList()) action();

        Assert.Null(ladder.Sweep);
        Assert.Empty(ladder.Rows);
        Assert.False(ladder.HasRows);
        Assert.False(ladder.ApplySelected());
        double charge = b.GetBase(Fields.Charge);

        // and B's own sweep still arrives
        posted.Clear();
        ladder.Refresh();
        await ladder.Running;
        foreach (var action in posted.ToList()) action();
        Assert.NotNull(ladder.Sweep);
        Assert.Equal(charge, ladder.Sweep!.LoadChargeKg);
        Assert.False(ladder.Busy);
    }

    [Fact]
    public async Task A_newer_run_cancels_the_one_before()
    {
        using var a = LoadSession.Open(Load(0));
        var posted = new List<Action>();
        var ladder = new LadderViewModel { Post = posted.Add };
        ladder.Attach(a, UnitSet.Metric);
        ladder.Refresh();
        var first = ladder.Running;
        ladder.Refresh();
        await first;
        await ladder.Running;
        foreach (var action in posted.ToList()) action();
        Assert.NotNull(ladder.Sweep);
        Assert.False(ladder.Busy);
    }

    // 6 ── a database that can't be read is an error, not "no entry"

    [Fact]
    public void An_unreadable_database_fails_the_save_and_leaves_the_file_and_the_load_alone()
    {
        var user = new UserDb(TestHome.NewFolder("userdb"));
        using var session = LoadSession.Open(Load(0));
        var (maker, name, lot) = UserEntries.Names("propellant", session.Doc);
        UserEntries.Save(user, NoLibrary, "propellant", session.Doc, maker, name, lot);
        string file = user.PathOf("propellant");
        File.WriteAllText(file, "<grtuser><this is not xml");
        string broken = File.ReadAllText(file);
        string before = session.Doc.Snapshot().ToString();
        bool couldUndo = session.CanUndo;

        var e = Assert.ThrowsAny<Exception>(() => UserEntries.Save(user, NoLibrary, "propellant", session.Doc, maker, name + " renamed", "lot 9"));
        Assert.True(UserEntries.IsFileError(e));
        Assert.Equal(broken, File.ReadAllText(file));                     // no "… Copy1" written over it
        Assert.Equal(before, session.Doc.Snapshot().ToString());          // the load was not renamed
        Assert.Equal(couldUndo, session.CanUndo);
        Assert.False(UserEntries.Exists(user, "propellant", maker, name, lot));   // the hint just says no
        Assert.Equal(EntryState.None, UserEntries.State(user, "propellant", session.Doc));
        Assert.ThrowsAny<Exception>(() => UserEntries.Delete(user, "propellant", maker, name, lot));
    }

    [Fact]
    public void The_shell_says_so_when_the_database_cant_be_read()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var doc = shell.Session!.Doc;
        var (maker, name, lot) = UserEntries.Names("propellant", doc);
        Directory.CreateDirectory(shell.User.Folder);
        File.WriteAllText(shell.User.PathOf("propellant"), "<grtuser><this is not xml");
        shell.KeepEntry("propellant");
        shell.Entry.Name = name + " mine";
        shell.Entry.ConfirmCommand.Execute(null);
        // In the question box over everything, with only Close, never in the message that fades
        Assert.True(shell.ConfirmOpen);
        Assert.StartsWith("Couldn't save to your database", shell.ConfirmTitle);
        Assert.DoesNotContain("xml", shell.ConfirmTitle, StringComparison.OrdinalIgnoreCase);   // calm words, not the system's
        Assert.Equal("", shell.ConfirmPrimary);
        Assert.Equal("Close", shell.ConfirmCancelText);
        Assert.Equal(name, UserEntries.Names("propellant", doc).Name);
    }

    // 7 ── an update writes only what changed

    [Theory]
    [InlineData("projectile", "glen", "gmass")]
    [InlineData("propellant", "Qex", "Ba")]
    [InlineData("caliber", "L3", "V")]
    public void An_update_leaves_untouched_columns_to_the_letter(string table, string odd, string edited)
    {
        var user = new UserDb(TestHome.NewFolder("userdb"));
        using var session = LoadSession.Open(Load(0));
        var (maker, name, lot) = UserEntries.Names(table, session.Doc);
        var first = UserEntries.Save(user, NoLibrary, table, session.Doc, maker, name, lot);

        // the entry as someone else wrote it: a trailing zero, a note of their own
        string column = DbEntry.FromLoad(table, session.Doc).First(c => c.Column.Equals(odd, StringComparison.OrdinalIgnoreCase)).Column;
        string text = first.Get(column);
        string written = text.Contains('.') ? text + "0" : text + ".0";
        var theirs = user.Update(table, first, first.With(column, written).With("descr", "their own note"));
        Assert.Equal(EntryState.Saved, UserEntries.State(user, table, session.Doc));

        var map = DbEntry.FromLoad(table, session.Doc);
        string changed = map.First(c => c.Column.Equals(edited, StringComparison.OrdinalIgnoreCase)).Column;
        var input = DbEntry.LoadFields(table)[map.Select(c => c.Column).ToList().IndexOf(changed)];
        session.Doc.SetNumber(table, input, session.Doc.GetNumber(table, input) * 1.01);

        var stored = UserEntries.Save(user, NoLibrary, table, session.Doc, maker, name, lot);
        var entry = Assert.Single(user.Entries(table));
        Assert.NotEqual(theirs.Get(changed), entry.Get(changed));
        foreach (var c in DbEntry.Columns[table].Where(c => c != changed))
            Assert.Equal(theirs.Get(c), entry.Get(c));
        Assert.Equal(written, entry.Get(column));
        Assert.Equal(stored.Get(changed), entry.Get(changed));
        Assert.Equal(EntryState.Saved, UserEntries.State(user, table, session.Doc));
    }

    // 8 ── removing asks first, and removes the load's own entry

    [Fact]
    public async Task Removing_an_entry_asks_first_and_takes_the_loads_own_entry()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var doc = shell.Session!.Doc;
        var (maker, name, lot) = UserEntries.Names("propellant", doc);
        UserEntries.Save(shell.User, NoLibrary, "propellant", doc, maker, name, lot);
        UserEntries.Save(shell.User, NoLibrary, "propellant", new LoadDocument(doc.Snapshot()), maker, name + " other", "");
        Assert.Equal(2, shell.User.Entries("propellant").Count);

        shell.KeepEntry("propellant");
        Assert.True(shell.Entry.HasOwn);
        shell.Entry.Name = name + " other";            // typed since: must not become what is removed
        shell.Entry.DeleteCommand.Execute(null);
        Assert.True(shell.ConfirmOpen);
        Assert.Contains(name, shell.ConfirmTitle);
        Assert.DoesNotContain("other", shell.ConfirmTitle);
        Assert.Equal(2, shell.User.Entries("propellant").Count);   // nothing yet

        shell.Answer("cancel");
        await Task.Yield();
        Assert.Equal(2, shell.User.Entries("propellant").Count);

        shell.KeepEntry("propellant");
        shell.Entry.Name = name + " other";
        shell.Entry.DeleteCommand.Execute(null);
        shell.Answer("primary");
        await Task.Yield();
        var left = Assert.Single(shell.User.Entries("propellant"));
        Assert.Equal(name + " other", left.Get(DbEntry.NameColumn("propellant")));

        shell.KeepEntry("propellant");
        Assert.False(shell.Entry.HasOwn);              // no entry of the load's own: nothing to remove
        shell.Entry.DeleteCommand.Execute(null);
        Assert.False(shell.ConfirmOpen);
    }

    // 10 ── Windows: the table for the system's spreadsheet, and file names it takes

    [Fact]
    public void The_csv_is_written_for_the_systems_list_separator()
    {
        var xml = GrtLoadFile.Open(Load(0)).Snapshot();
        using var session = LoadSession.Open(Load(0));
        double own = session.GetBase(Fields.BarrelLength);
        var sweep = LadderSweep.Run(LadderAxis.BarrelLength, xml, new Settings(), own - 0.05, own + 0.05, 3, TestContext.Current.CancellationToken);
        var german = CultureInfo.GetCultureInfo("de-DE");
        Assert.Equal(";", german.TextInfo.ListSeparator);

        var lines = LadderExport.Csv(sweep, UnitSet.Imperial, "A load; with a semicolon, and a comma", german).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("\"A load; with a semicolon, and a comma. Barrel length ladder", lines[0]);
        Assert.Equal(10, lines[1].Split(';').Length);
        for (int i = 0; i < 3; i++)
        {
            var cells = lines[2 + i].Split(';');
            Assert.Equal(10, cells.Length);
            Assert.DoesNotContain(".", string.Join("", cells[..9]));
            Assert.Equal(sweep.Points[i].Value / 0.0254, double.Parse(cells[0], german), 0.001);
            Assert.Equal(sweep.Points[i].Sim.Result.MuzzleTime, double.Parse(cells[6], german), 0.001);
            Assert.Contains(",", cells[6]);
        }
        var tabbed = LadderExport.Tabbed(sweep, UnitSet.Imperial, "Load", german).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(sweep.Points[0].Sim.Result.MuzzleTime, double.Parse(tabbed[2].Split('\t')[6], german), 0.001);

        // a comma system reads the same numbers with points
        var english = LadderExport.Csv(sweep, UnitSet.Imperial, "Load", CultureInfo.GetCultureInfo("en-US")).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(10, english[2].Split(',').Length);
        Assert.Equal(sweep.Points[0].Sim.Result.MuzzleTime, double.Parse(english[2].Split(',')[6], Inv), 0.001);
    }

    [Theory]
    [InlineData("6.5 CM 144 H4350", "6.5 CM 144 H4350")]
    [InlineData("7.62x51 / .308 Win: 168 gr \"match\"?", "7.62x51 .308 Win 168 gr match")]
    [InlineData("a<b>c|d*e\\f", "a b c d e f")]
    [InlineData("ends with a dot. ", "ends with a dot")]
    [InlineData("CON", "_CON")]
    [InlineData("com1.5 load", "_com1.5 load")]
    [InlineData("tab\there", "tab here")]
    [InlineData("???", "Load")]
    public void A_suggested_file_name_is_one_Windows_takes(string title, string expected)
    {
        string name = Format.FileName(title);
        Assert.Equal(expected, name);
        Assert.True(name.IndexOfAny(['<', '>', ':', '"', '/', '\\', '|', '?', '*']) < 0);
    }
}
