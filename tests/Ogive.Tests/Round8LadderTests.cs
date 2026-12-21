using System.Globalization;
using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Ladder;

namespace Ogive.Tests;

/// <summary>0.8's two-input ladder screen and BNP1 powder list: late results, one undo step, the over-limit ask, the
/// export, and the powder set against GMP's own BNP1 store.</summary>
public sealed class Round8LadderTests
{
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);

    // ── the two-input ladder ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Rows_of_a_grid_no_longer_shown_never_land()
    {
        using var a = LoadSession.Open(Load(0));
        using var b = LoadSession.Open(Load(1));
        var posted = new List<Action>();
        List<Action> Taken() { lock (posted) return posted.ToList(); }
        var grid = new LadderGridViewModel { Post = a => { lock (posted) posted.Add(a); } };
        grid.Attach(a, UnitSet.Metric);
        grid.Refresh();
        Assert.True(grid.Busy);
        var running = grid.Running;

        // another tab comes to the front while A's grid runs
        grid.Attach(b, UnitSet.Metric);
        await running;
        foreach (var action in Taken()) action();
        Assert.Null(grid.Grid);
        Assert.Same(Ogive.Controls.HeatGridModel.Empty, grid.Chart);
        Assert.False(grid.HasCells);

        // B's grid, then a range change while it runs: only the newer grid's rows land
        lock (posted) posted.Clear();
        grid.Refresh();
        var older = grid.Running;
        var olderGrid = grid.Grid;
        grid.AcrossTo.Nudge(1);
        Assert.NotSame(olderGrid, grid.Grid);
        await older;
        foreach (var action in Taken()) action();
        // the newer grid runs at the same time and may already be done; until it is, nothing shows as complete
        if (!grid.Grid!.Complete) Assert.False(grid.HasCells);
        Assert.Contains(grid.Chart.Cells, c => c.Text == "…" || c.Value != null);
        await grid.Running;
        foreach (var action in Taken()) action();
        Assert.True(grid.HasCells);
        Assert.False(grid.Busy);
        Assert.True(grid.Grid!.Complete);
        Assert.Equal(b.GetBase(Fields.Charge), grid.Grid.LoadChargeKg);
    }

    [Theory]
    [InlineData(GridDown.SeatingDepth)]
    [InlineData(GridDown.Oal)]
    public void Applying_a_cell_sets_charge_and_depth_as_one_undo_step(GridDown down)
    {
        using var s = LoadSession.Open(Load(0));
        var grid = new LadderGridViewModel { Post = Grids.Dropped };
        grid.Attach(s, UnitSet.Imperial);
        grid.Down = down;
        grid.RefreshNow();
        Assert.True(grid.HasCells);
        var field = LadderGrid.Field(down);
        double charge = s.GetBase(Fields.Charge), own = s.GetBase(field);
        string before = s.Doc.Snapshot().ToString();

        // a cell in another row and column than the load's
        var g = grid.Grid!;
        int index = Enumerable.Range(0, g.Downs.Count * g.Across.Count)
            .First(i => g.Cell(i / g.Across.Count, i % g.Across.Count) is { Valid: true } p && p.Sim.Level != PressureLevel.Over
                && Math.Abs(p.ChargeKg - charge) > 1e-7 && Math.Abs(g.Downs[i / g.Across.Count] - own) > 1e-6);
        grid.Select(index);
        var step = grid.Picked()!;
        Assert.True(grid.Apply(step));
        Assert.Equal(step.AcrossValue, s.GetBase(Fields.Charge), 9);
        Assert.Equal(step.DownValue, s.GetBase(field), 7);
        // the cell is the load now: GMP's run of it gives the cell's numbers
        var gmp = Interior.Run(s.Doc.Snapshot(), s.Settings);
        Assert.Equal(g.Cell(step.Row, step.Column)!.PressureBar, gmp.MaxPressure, 6);
        s.Undo();
        Assert.Equal(before, s.Doc.Snapshot().ToString());

        // a stale step (the grid ran again) applies nothing
        grid.RefreshNow();
        string now = s.Doc.Snapshot().ToString();
        Assert.False(grid.Apply(step));
        Assert.Equal(now, s.Doc.Snapshot().ToString());
    }

    [Fact]
    public void A_cell_over_the_limit_is_applied_only_when_confirmed()
    {
        using var s = LoadSession.Open(Load(0));
        var grid = new LadderGridViewModel { Post = Grids.Dropped };
        grid.Attach(s, UnitSet.Metric);
        grid.RefreshNow();
        var g = grid.Grid!;
        grid.Select(g.Across.Count - 1);
        var step = grid.Picked()! with { OverLimit = true };
        string before = s.Doc.Snapshot().ToString();
        Assert.False(grid.Apply(step));
        Assert.Equal(before, s.Doc.Snapshot().ToString());
        Assert.False(string.IsNullOrWhiteSpace(grid.OverLimitQuestion(step).Text));
        Assert.True(grid.Apply(step, overLimitConfirmed: true));
        Assert.Equal(step.AcrossValue, s.GetBase(Fields.Charge), 9);
    }

    [Fact]
    public void The_grid_export_has_one_line_per_cell_with_GMPs_numbers()
    {
        using var s = LoadSession.Open(Load(0));
        var grid = new LadderGridViewModel { Post = Grids.Dropped };
        grid.Attach(s, UnitSet.Metric);
        grid.RefreshNow();
        var g = grid.Grid!;
        var lines = LadderExport.GridCsv(g, UnitSet.Metric, "t", CultureInfo.InvariantCulture).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2 + g.Across.Count * g.Downs.Count, lines.Length);
        var first = lines[2].Split(',');
        var cell = g.Cell(0, 0)!;
        Assert.Equal(Math.Round(cell.VelocityMs, 1), double.Parse(first[2], CultureInfo.InvariantCulture), 1);
        Assert.NotNull(grid.Tabbed("t"));
    }

    // ── the BNP1 powder list ───────────────────────────────────────────────────────────────────────

    static ReloadingDb PlainDb(params UserEntry[] powders)
    {
        var folder = TestHome.NewFolder("plaindb");
        UserDb.WriteFile("propellant", powders.Select((e, i) => e.With("id", (i + 1).ToString(CultureInfo.InvariantCulture))),
            Path.Combine(folder, "propellant.xml"));
        var db = ReloadingDb.Open(folder);
        Assert.True(db.Available, db.Reason);
        return db;
    }

    static (ReloadingDb Db, PowderModel Own) TwoPowders()
    {
        var own = PowderModel.From(GrtLoadFile.Open(Load(0)).Snapshot());
        return (PlainDb(PowderCalibrationSave.ToEntry(own, "Ogive list test A"), PowderCalibrationSave.ToEntry(own, "Ogive list test B")), own);
    }

    [Fact]
    public void The_list_is_every_database_powder_with_or_without_a_store_entry()
    {
        var (db, own) = TwoPowders();
        var store = Bnp1PowderStore.Load(Path.Combine(TestHome.NewFolder("store"), "bnp1-powders.json"));
        var library = db.Search("propellant", "", 1000);
        var listed = Bnp1Powders.Of(db, null, store, [], library);
        // Every database powder, a store entry or not, each with its database entry to pick
        Assert.Contains(listed, p => p.Name == "Ogive list test A");
        Assert.Contains(listed, p => p.Name == "Ogive list test B");
        Assert.All(listed, p => Assert.NotNull(p.Item));
        Assert.All(listed, p => Assert.False(p.IsOwn));

        var entry = new Bnp1Entry(Bnp1Base.Single, 1.1, "user", null, new DateTime(2026, 12, 4));
        store.Set(new PowderName(own.Key.Maker, "Ogive list test A"), entry);
        listed = Bnp1Powders.Of(db, null, store, [], library);
        var a = Assert.Single(listed, p => p.Name == "Ogive list test A");
        Assert.Equal(entry, a.Entry! with { Id = null, Name = entry.Name });   // A User line, with GMP's Id
        Assert.True(a.IsOwn);
        Assert.False(a.IsLocked);
        var b = Assert.Single(listed, p => p.Name == "Ogive list test B");
        Assert.True(b.IsLocked);   // a database powder without an own entry: a Kolbe default, read-only
        Assert.Single(Bnp1Powders.Filter(listed, "list TEST a"));
        Assert.Empty(Bnp1Powders.Filter(listed, "nothing like it"));
        Assert.Equal("Ogive list test A", Assert.Single(Bnp1Powders.Filter(listed, "", onlyMine: true)).Name);
        Assert.Equal("Ogive list test B", Assert.Single(Bnp1Powders.Filter(listed, "list test", defaults: true)).Name);
    }

    [Fact]
    public async Task Picking_a_powder_sets_the_loads_powder_as_one_undo_step_in_BNP1_mode_only()
    {
        var (db, own) = TwoPowders();
        var model = new EngineModel(Path.Combine(TestHome.NewFolder("store"), "bnp1-powders.json"));
        model.Store.Set(new PowderName(own.Key.Maker, "Ogive list test B"), new Bnp1Entry(Bnp1Base.Double, 1.2, "user", null, new DateTime(2026, 12, 4)));
        using var shell = new Ogive.Features.Shell.ShellViewModel(new Prefs(), db, TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")), model);
        shell.OpenPath(Load(0));
        var s = shell.Session!;

        shell.OpenBnp1List();
        Assert.False(shell.Bnp1List.IsOpen);      // BNP1 mode only

        shell.Bnp1 = true;
        shell.Bnp1List.Post = a => a();
        shell.OpenBnp1List();
        Assert.True(shell.Bnp1List.IsOpen);
        Assert.True(shell.SheetHoldsLoad);
        await shell.Bnp1List.Listing.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.False(shell.Bnp1List.Busy);
        shell.Bnp1List.Query = "list test";
        Assert.Equal(2, shell.Bnp1List.Rows.Count);   // Every database powder, a store entry or not
        shell.Bnp1List.Query = "list test b";
        var row = Assert.Single(shell.Bnp1List.Rows);
        Assert.Equal("Ogive list test B", row.Powder.Name);

        string before = s.Doc.Snapshot().ToString();
        shell.Bnp1List.Choose(row);
        Assert.False(shell.Bnp1List.IsOpen);
        Assert.Equal("Ogive list test B", s.Text("propellant", "pname").Trim());
        // GMP's own database apply of the same item gives the same load
        using var expected = new LoadSession(new LoadDocument(XDocument.Parse(before)), live: false);
        Assert.True(row.IsOwn);
        expected.ApplyFromDatabase(db, "propellant", row.Powder.Item!);
        Bnp1LoadBa.Set(expected.Doc, row.Powder.Row.Own!);   // The load keeps the User line it was given
        static XDocument Plain(XDocument d) => XDocument.Parse(d.ToString());
        Assert.True(XNode.DeepEquals(Plain(expected.Doc.Snapshot()), Plain(s.Doc.Snapshot())));
        s.Undo();
        Assert.Equal(before, s.Doc.Snapshot().ToString());
    }
}
