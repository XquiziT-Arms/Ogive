using System.Xml.Linq;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>Ladders over the seating depth and the barrel length: each step equals GMP's <c>Interior.Run</c> for the
/// load edited the way the canvas edits it; and the table that leaves Ogive holds the same numbers.</summary>
public sealed class LadderAxisTests
{
    static XDocument Xml(string name) => GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();

    public static IEnumerable<TheoryDataRow<string, LadderAxis>> Cases()
    {
        foreach (var name in GmpLoads.Examples)
        {
            yield return new(name, LadderAxis.SeatingDepth);
            yield return new(name, LadderAxis.BarrelLength);
        }
    }

    /// <summary>The range a test sweeps: around the load's own value.</summary>
    static (double From, double To) Range(LoadSession session, LadderAxis axis)
    {
        double own = session.GetBase(LadderSweep.Field(axis));
        return axis == LadderAxis.SeatingDepth ? (own * 0.8, own * 1.2) : (own * 0.75, own * 1.15);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Each_step_equals_GMP_for_the_load_edited_on_the_canvas(string name, LadderAxis axis)
    {
        var xml = Xml(name);
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var field = LadderSweep.Field(axis);
        double own = session.GetBase(field);
        var (from, to) = Range(session, axis);
        var sweep = LadderSweep.Run(axis, xml, new Settings(), from, to, 6, TestContext.Current.CancellationToken);

        Assert.Equal(axis, sweep.Axis);
        Assert.Equal(own, sweep.LoadValue);
        Assert.Equal(6, sweep.Points.Count);
        Assert.Contains(sweep.Points, p => p.Valid);
        foreach (var point in sweep.Points)
        {
            session.SetBase(field, point.Value);   // the canvas's own write: GMP's unit, the link to the overall length
            var gmp = Interior.Run(session.Doc.Snapshot(), new Settings());
            Assert.Equal(gmp.MuzzleVelocity, point.VelocityMs);
            Assert.Equal(gmp.MaxPressure, point.PressureBar);
            Assert.Equal(gmp.MuzzleTime, point.Sim.Result.MuzzleTime);
            Assert.Equal(gmp.LoadRatio, point.Sim.Result.LoadRatio);
            Assert.Equal(gmp.z, point.Sim.Result.z);
        }
        // the steps are different loads, not one load six times
        var valid = sweep.Points.Where(p => p.Valid).ToList();
        Assert.True(valid.Select(p => p.VelocityMs).Distinct().Count() > 1);
    }

    [Fact]
    public void A_seating_step_moves_the_overall_length_with_it()
    {
        string name = GmpLoads.Examples[0];
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        double depth = session.GetBase(Fields.SeatingDepth), oal = session.GetBase(Fields.Oal);
        Assert.True(depth > 0 && oal > 0);

        var stepped = new LoadDocument(LadderSweep.At(Xml(name), LadderAxis.SeatingDepth, depth + 0.001));
        Assert.Equal(depth + 0.001, LoadEdit.GetBase(stepped, Fields.SeatingDepth), 9);
        Assert.Equal(oal - 0.001, LoadEdit.GetBase(stepped, Fields.Oal), 9);
        // the barrel is not part of that link
        var longer = new LoadDocument(LadderSweep.At(Xml(name), LadderAxis.BarrelLength, session.GetBase(Fields.BarrelLength) + 0.05));
        Assert.Equal(oal, LoadEdit.GetBase(longer, Fields.Oal), 12);
        // and the load handed in is left as it was
        Assert.Equal(depth, session.GetBase(Fields.SeatingDepth));
    }

    [Theory]
    [InlineData(LadderAxis.SeatingDepth)]
    [InlineData(LadderAxis.BarrelLength)]
    public void In_BNP1_mode_each_step_is_GMPs_run_with_the_loads_own_burn_rate(LadderAxis axis)
    {
        string name = GmpLoads.Examples[0];
        var xml = Xml(name);
        var model = new EngineModel(Path.Combine(TestHome.NewFolder("store"), "bnp1-powders.json"));
        var settings = model.Build(true, 1, true);
        var powder = settings.Bnp1Powder!(xml);
        Assert.NotNull(powder);
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var (from, to) = Range(session, axis);

        var sweep = LadderSweep.Run(axis, xml, settings, from, to, 4, TestContext.Current.CancellationToken);
        var pinned = settings with { Bnp1Powder = _ => powder };
        foreach (var point in sweep.Points)
        {
            var gmp = Interior.Run(LadderSweep.At(xml, axis, point.Value), pinned);
            Assert.Equal(gmp.MuzzleVelocity, point.VelocityMs);
            Assert.Equal(gmp.MaxPressure, point.PressureBar);
            Assert.True(point.Sim.Bnp1);
        }
        Assert.True(sweep.Points.Where(p => p.Valid).Select(p => p.VelocityMs).Distinct().Count() > 1);
    }

    [Fact]
    public void A_charge_sweep_by_axis_is_the_charge_ladder()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        var (_, p) = GrtLoad.Parse(xml);
        var a = LadderSweep.Run(xml, new Settings(), p.mc * 0.95, p.mc * 1.02, 4, TestContext.Current.CancellationToken);
        var b = LadderSweep.Run(LadderAxis.Charge, xml, new Settings(), p.mc * 0.95, p.mc * 1.02, 4, TestContext.Current.CancellationToken);
        Assert.Equal(LadderAxis.Charge, b.Axis);
        Assert.Equal(p.mc, b.LoadValue);
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(a.Points[i].Value, b.Points[i].Value);
            Assert.Equal(a.Points[i].Value, b.Points[i].ChargeKg);
            Assert.Equal(a.Points[i].VelocityMs, b.Points[i].VelocityMs);
        }
    }

    [Fact]
    public void The_page_switches_what_it_steps_and_applies_a_step_to_the_load()
    {
        using var shell = TestHome.Shell();
        shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0]));
        var session = shell.Session!;
        var ladder = shell.Ladder;
        shell.Page = Page.Ladder;
        ladder.RefreshNow();
        Assert.True(ladder.ByCharge);
        Assert.Equal("Charge ladder", ladder.Title);
        string chargeFrom = ladder.From.Text;

        ladder.Axis = LadderAxis.SeatingDepth;
        ladder.RefreshNow();
        Assert.Equal("Seating depth ladder", ladder.Title);
        Assert.Equal(12, ladder.Rows.Count);   // 11 even steps and the load's own depth, off them
        Assert.Single(ladder.Rows, r => r.IsLoad);
        Assert.Equal(LadderAxis.SeatingDepth, ladder.Sweep!.Axis);

        double oal = session.GetBase(Fields.Oal), depth = session.GetBase(Fields.SeatingDepth), charge = session.GetBase(Fields.Charge);
        int deepest = ladder.Rows.Count - 1;
        ladder.Select(deepest);
        Assert.True(ladder.HasSelection);
        double picked = ladder.Sweep.Points[deepest].Value;
        Assert.True(ladder.ApplySelected());
        Assert.Equal(picked, session.GetBase(Fields.SeatingDepth), 7);
        Assert.Equal(oal - (picked - depth), session.GetBase(Fields.Oal), 7);
        Assert.Equal(charge, session.GetBase(Fields.Charge));

        ladder.Axis = LadderAxis.BarrelLength;
        ladder.RefreshNow();
        Assert.Equal("Barrel length ladder", ladder.Title);
        Assert.Equal(10, ladder.Rows.Count);   // 9 even steps and the load's own length, off them
        Assert.Single(ladder.Rows, r => r.IsLoad);

        ladder.Axis = LadderAxis.Charge;   // back: the charge range is as it was
        Assert.Equal(chargeFrom, ladder.From.Text);
    }

    [Fact]
    public void The_table_holds_the_steps_numbers_in_the_units_shown()
    {
        var xml = Xml(GmpLoads.Examples[0]);
        using var session = LoadSession.Open(GmpLoads.Path_(GmpLoads.Examples[0]));
        double own = session.GetBase(Fields.BarrelLength);
        var sweep = LadderSweep.Run(LadderAxis.BarrelLength, xml, new Settings(), own - 0.05, own + 0.05, 3, TestContext.Current.CancellationToken);
        var units = UnitSet.Metric;

        var lines = LadderExport.Csv(sweep, units, "A \"quoted\" load, with a comma").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2 + 3, lines.Length);
        Assert.StartsWith("\"A \"\"quoted\"\" load, with a comma. Barrel length ladder from Ogive. Simulation, not load data.\"", lines[0]);
        var head = lines[1].Split(',');
        Assert.Equal(10, head.Length);
        Assert.Equal("Barrel length (mm)", head[0]);
        Assert.StartsWith("Muzzle velocity (", head[1]);
        Assert.StartsWith("Peak pressure (", head[2]);
        Assert.DoesNotContain("GRT", string.Join(" ", lines));
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var (vu, pu) = (units.Result(Quantity.Velocity), units.Result(Quantity.Pressure));
        for (int i = 0; i < 3; i++)
        {
            var cells = lines[2 + i].Split(',');
            var p = sweep.Points[i];
            Assert.Equal(10, cells.Length);
            Assert.Equal(p.Value * 1000, double.Parse(cells[0], inv), 3);
            Assert.Equal(vu.FromBase(p.VelocityMs), double.Parse(cells[1], inv), 1);
            Assert.Equal(pu.FromBase(p.PressureBar), double.Parse(cells[2], inv), 0);
            Assert.Equal(p.Sim.Result.MuzzleTime, double.Parse(cells[6], inv), 3);
        }

        var tabbed = LadderExport.Tabbed(sweep, UnitSet.Imperial, "Load").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, tabbed.Length);
        Assert.Equal("Load. Barrel length ladder from Ogive. Simulation, not load data.", tabbed[0]);
        Assert.Equal(10, tabbed[1].Split('\t').Length);
        Assert.Equal("Barrel length (in)", tabbed[1].Split('\t')[0]);
        Assert.Equal((own - 0.05) / 0.0254, double.Parse(tabbed[2].Split('\t')[0], inv), 2);
    }

    sealed class Host : IShellHost
    {
        public string? Copied, SavePath, Suggested;
        public Task<IReadOnlyList<string>> PickOpenAsync() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveTableAsync(string suggestedName) { Suggested = suggestedName; return Task.FromResult(SavePath); }
        public Task CopyTextAsync(string text) { Copied = text; return Task.CompletedTask; }
        public Task<string?> PickSaveCardAsync(string suggestedName) => Task.FromResult<string?>(null);
        public void SaveCard(Ogive.Features.Card.LoadCardModel card, string path, Ogive.Features.Card.CardPaper paper) { }
        public void ApplyTheme(bool dark) { }
        public void ApplyMotion(bool on) { }
    }

    [Fact]
    public async Task Copy_and_export_hand_over_the_ladder_on_the_page()
    {
        using var shell = TestHome.Shell();
        var host = new Host { SavePath = Path.Combine(TestHome.NewFolder("export"), "ladder.csv") };
        shell.Host = host;
        shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0]));
        shell.Page = Page.Ladder;
        shell.Ladder.Axis = LadderAxis.SeatingDepth;
        shell.Ladder.RefreshNow();

        await shell.CopyLadderAsync();
        Assert.NotNull(host.Copied);
        var copied = host.Copied!.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2 + shell.Ladder.Rows.Count, copied.Length);
        Assert.Contains("Seating depth ladder from Ogive. Simulation, not load data.", copied[0]);
        Assert.StartsWith("Seating depth (", copied[1]);

        await shell.ExportLadderAsync();
        Assert.EndsWith("seating depth ladder.csv", host.Suggested);
        string file = await File.ReadAllTextAsync(host.SavePath!, TestContext.Current.CancellationToken);
        Assert.Equal(shell.Ladder.Csv(), file);
        Assert.Equal(copied.Length, file.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    /// <summary>The CSV goes through GMP's AtomicFile, so a failed export leaves the old file whole
    /// and no temp file behind (here the folder is made read-only after the old file is in it: an in-place write would
    /// still replace the file's content).</summary>
    [Fact]
    public async Task The_export_never_leaves_the_old_file_cut_short_or_a_temp_file()
    {
        if (OperatingSystem.IsWindows()) return;   // folder permissions as below are Unix's
        using var shell = TestHome.Shell();
        string folder = TestHome.NewFolder("export-atomic"), path = Path.Combine(folder, "ladder.csv");
        var host = new Host { SavePath = path };
        shell.Host = host;
        shell.OpenPath(GmpLoads.Path_(GmpLoads.Examples[0]));
        shell.Page = Page.Ladder;
        shell.Ladder.Axis = LadderAxis.SeatingDepth;
        shell.Ladder.RefreshNow();
        var ct = TestContext.Current.CancellationToken;

        await File.WriteAllTextAsync(path, "the old table", ct);
        await shell.ExportLadderAsync();
        Assert.Equal(shell.Ladder.Csv(), await File.ReadAllTextAsync(path, ct));
        Assert.Equal([path], Directory.GetFiles(folder));

        await File.WriteAllTextAsync(path, "the old table", ct);
        var mode = File.GetUnixFileMode(folder);
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try { await shell.ExportLadderAsync(); }
        finally { File.SetUnixFileMode(folder, mode); }
        Assert.Equal("the old table", await File.ReadAllTextAsync(path, ct));
        Assert.Equal([path], Directory.GetFiles(folder));
    }
}
