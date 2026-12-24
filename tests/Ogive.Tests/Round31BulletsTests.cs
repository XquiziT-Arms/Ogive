using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Bullets;
using Xunit;
using RifleStore = Ogive.Core.Store.Rifles;

namespace Ogive.Tests;

/// <summary>Bullet lots with the user's own measurements in Ogive's side file, the
/// sort and its histogram (the bins), the open load's COAL and CBTO with the user's comparator offset, the magazine
/// check, the jump to the lands from the barrel log, the bullet drawn to scale and the jump planner. The planner's
/// numbers are GMP's to the bit (<see cref="BulletsParityTests"/>); a damaged file is <see cref="FileFuzz.BulletsFuzzTests"/>.</summary>
[Collection("Language")]
public sealed class Round31BulletsTests
{
    const double Gr = 0.00006479891, Inch = 0.0254;
    static readonly DateOnly Day = new(2026, 12, 6);
    static int _copies;

    static LoadSession OpenCopy(ConcurrentQueue<Action> posted, int example = 0)
    {
        string path = Path.Combine(TestHome.NewFolder("bullets-load"), $"bullet load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[example]), path);
        return LoadSession.Open(path, null, posted.Enqueue);
    }

    static BulletLot LotOf(params (double? Gr, double? BtoMm, double? BearingMm, double? LengthMm)[] pieces)
    {
        var l = new BulletLot { Id = BulletLots.NewId(), Name = "Lot" };
        int n = 1;
        foreach (var (g, b, s, len) in pieces)
            l.Pieces.Add(new BulletPiece { No = n++, WeightKg = g * Gr, BtoM = b / 1000, BearingM = s / 1000, LengthM = len / 1000 });
        return l;
    }

    // ── the file ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Lots_bullets_and_tools_are_kept_in_Ogives_own_side_file_and_read_back_as_written()
    {
        var store = new SideStore(TestHome.NewFolder("bullets-file"));
        var book = BulletLots.Open(store);
        var lot = LotOf((180.1, 24.05, 10.5, 39.31), (179.9, null, null, 39.28));
        (lot.Name, lot.Bullet, lot.Date, lot.Notes) = ("Hybrid ünïcode", "Berger 180 Hybrid", "2026-12-06", "a\nb");
        Assert.True(book.Change(f =>
        {
            f.Lots.Add(lot);
            f.Tools = new SeatingTools { ComparatorOffsetM = -0.0254, MagazineM = 0.0745, LandsAs = SeatingTools.Comparator };
        }));
        Assert.Equal("bullets.json", Path.GetFileName(book.File));
        var back = new SideStore(store.Folder).Read(BulletLots.Kind);
        Assert.Equal(SideProblem.None, back.Problem);
        var l = Assert.Single(back.Data.Lots);
        Assert.Equal(("Hybrid ünïcode", "Berger 180 Hybrid", "2026-12-06", "a\nb"), (l.Name, l.Bullet, l.Date, l.Notes));
        Assert.Equal(2, l.Pieces.Count);
        Assert.Equal(180.1 * Gr, l.Pieces[0].WeightKg!.Value);
        Assert.Equal(24.05 / 1000, l.Pieces[0].BtoM!.Value);
        Assert.Null(l.Pieces[1].BtoM);
        Assert.Equal((-0.0254, 0.0745, SeatingTools.Comparator), (back.Data.Tools.ComparatorOffsetM!.Value, back.Data.Tools.MagazineM!.Value, back.Data.Tools.LandsAs));
        Assert.Single(Directory.GetFiles(store.Folder, "*.json"));
    }

    [Fact]
    public void Tidy_clears_nulls_makes_ids_unique_and_drops_measurements_and_tools_that_cannot_be()
    {
        var f = new BulletFile
        {
            Lots =
            [
                new BulletLot { Id = "same", Pieces = [new BulletPiece { No = 0, WeightKg = -1, BtoM = 0.3, BearingM = double.NaN, LengthM = 0.039 }, null!] },
                new BulletLot { Id = "same", Name = null!, Notes = null!, Pieces = null! },
                null!,
            ],
            Tools = new SeatingTools { ComparatorOffsetM = 1, MagazineM = -0.07, LandsAs = "sideways" },
        };
        BulletLots.Tidy(f);
        Assert.Equal(2, f.Lots.Count);
        Assert.NotEqual(f.Lots[0].Id, f.Lots[1].Id);
        var p = Assert.Single(f.Lots[0].Pieces);
        Assert.Equal(1, p.No);
        Assert.Null(p.WeightKg); Assert.Null(p.BtoM); Assert.Null(p.BearingM);
        Assert.Equal(0.039, p.LengthM);
        Assert.Equal(("", ""), (f.Lots[1].Name, f.Lots[1].Notes));
        Assert.Empty(f.Lots[1].Pieces);
        Assert.Null(f.Tools.ComparatorOffsetM);
        Assert.Null(f.Tools.MagazineM);
        Assert.Equal(SeatingTools.Overall, f.Tools.LandsAs);
    }

    // ── the sort ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_sort_is_round_27s_case_sort_on_bullets_with_round_15s_bins_in_the_shown_unit()
    {
        var lot = LotOf((180.0, 24.00, null, null), (180.2, 24.02, null, null), (180.4, 24.10, null, null), (179.6, null, null, null), (180.1, 24.03, null, null));
        var st = BulletSort.Stats(lot.Pieces, BulletMeasure.Weight)!.Value;
        double[] grains = [180.0, 180.2, 180.4, 179.6, 180.1];
        Assert.Equal(5, st.Count);
        Assert.Equal(grains.Average() * Gr, st.Mean, 15);
        double mean = grains.Average(), sd = Math.Sqrt(grains.Sum(g => (g - mean) * (g - mean)) / 4);
        Assert.Equal(sd * Gr, st.Sd!.Value, 15);
        Assert.Equal(0.8 * Gr, st.Spread, 12);
        Assert.Equal(4, BulletSort.Stats(lot.Pieces, BulletMeasure.Bto)!.Value.Count);
        Assert.Null(BulletSort.Stats(lot.Pieces, BulletMeasure.Bearing));

        // groups of 0.2 gr: the edges are round grains and every weighed bullet is in one group, by number
        var (bins, groups) = BulletSort.Sort(lot.Pieces, BulletMeasure.Weight, kg => kg / Gr, 0.2);
        Assert.Equal(0.2, bins.Width, 12);
        Assert.Equal(5, bins.Counts.Sum());
        Assert.Equal([1, 2, 3, 4, 5], groups.SelectMany(g => g.Cases).Order());
        Assert.Equal([4], groups[0].Cases);
        Assert.Equal("A", groups[0].Letter);
        Assert.True(groups[0].Low <= 179.6 + 1e-9 && groups[0].High > 179.6);
        Assert.Equal(McHistogram.Of(grains, 0.2).Counts, bins.Counts);
        // the same bins and letters as the case sort of the same numbers
        var asCases = grains.Select((g, i) => new SortedCase(i + 1, g)).ToList();
        Assert.Equal(CaseSort.Bins(asCases, 0.2).Select(b => (b.Letter, b.Low, b.High, string.Join(",", b.Cases))),
            groups.Select(b => (b.Letter, b.Low, b.High, string.Join(",", b.Cases))));
        // no width: the suggested width
        Assert.Equal(CaseSort.SuggestWidth(grains)!.Value, BulletSort.Sort(lot.Pieces, BulletMeasure.Weight, kg => kg / Gr).Bins.Width, 12);
        // the base to ogive leaves out the bullet not measured
        Assert.DoesNotContain(4, BulletSort.Sort(lot.Pieces, BulletMeasure.Bto, m => m * 1000).Groups.SelectMany(g => g.Cases));
    }

    // ── seating lengths ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_comparator_reading_the_magazine_check_and_the_jump_are_plain_sums()
    {
        Assert.Equal(0.0560 + -0.0254, Seating.ToolReading(0.0560, -0.0254));
        Assert.Equal(0.0560, Seating.FromToolReading(Seating.ToolReading(0.0560, 0.003), 0.003), 15);
        Assert.Equal(0.0560, Seating.ToolReading(0.0560, null));
        // a lot's longest bullet makes the longest round at the same seating depth
        var s = new SeatingLengths(0.0515, 0.0390, 0.0070, 0.0835, null, null, 0.00782, 1, 0.004, 0.00782, 0.0065);
        var lot = LotOf((null, null, null, 39.0), (null, null, null, 39.2));
        Assert.Equal(0.0835 + 0.0002, Seating.Longest(s, 0.0835, lot.Pieces), 15);
        Assert.Equal(0.0835, Seating.Longest(s, 0.0835, null));
        var fit = Seating.Fit(0.0837, 0.0845)!;
        Assert.True(fit.Fits);
        Assert.Equal(0.0008, fit.RoomM, 15);
        Assert.False(Seating.Fit(0.0850, 0.0845)!.Fits);
        Assert.Null(Seating.Fit(0.0837, null));
        // the jump: the lands less the length measured the same way; negative is into the lands
        Assert.Equal(0.0005, Seating.Jump(SeatingTools.Overall, 0.0840, 0.0835, null)!.Value, 15);
        Assert.Equal(-0.0002, Seating.Jump(SeatingTools.Comparator, 0.0570, 0.0835, 0.0572)!.Value, 15);
        Assert.Null(Seating.Jump(SeatingTools.Comparator, 0.0570, 0.0835, null));
    }

    [Fact]
    public void The_lands_are_the_newest_lands_check_in_the_log_of_the_barrel_the_load_is_shot_in()
    {
        var link = LoadLinks.Of("/loads/a.grtload", new LoadIdentity("284", "B", "P", "a"));
        var barrel = new Barrel { Id = "b", Name = "Krieger" };
        barrel.Events.Add(new BarrelEvent { Id = "1", Kind = BarrelEvent.Lands, Date = "2026-06-01", LengthM = 0.0850 });
        barrel.Events.Add(new BarrelEvent { Id = "2", Kind = BarrelEvent.Fired, Date = "2026-07-01", Rounds = 300 });
        barrel.Events.Add(new BarrelEvent { Id = "3", Kind = BarrelEvent.Lands, Date = "2026-08-01", LengthM = 0.0853 });
        var f = new RifleFile { Rifles = [new Rifle { Id = "r", Barrels = [barrel] }] };
        Assert.Null(Seating.Lands(f, link));
        RifleStore.Use(f, "b", link);
        var lands = Seating.Lands(f, link)!;
        Assert.Equal(("Krieger", "2026-08-01", 300, 0.0853), (lands.Barrel, lands.Date, lands.Rounds, lands.LengthM));
        Assert.Null(Seating.Lands(null, link));
    }

    [Fact]
    public void The_bullet_is_drawn_to_scale_from_the_lots_lengths_and_the_loads_tail_and_says_what_it_estimated()
    {
        var shape = BulletShape.Build(0.00717, 0.0393, 2, 0.0040, 0.00717, 0.0060, 0.0105, 0.0240, new BulletLabels("L", "B", "S", "D"))!;
        Assert.Equal(0.0393, shape.Length);
        Assert.Equal(0.00717, shape.Diameter);
        Assert.Equal(0.0393, shape.Body.Max(p => p.X), 12);
        Assert.Equal(0.00717 / 2, shape.Body.Max(p => p.Y), 12);
        Assert.False(shape.Estimated);
        Assert.Equal(0.0240, shape.DatumX);
        Assert.Equal(3, shape.Rows);
        // the nose falls from the full radius where the bearing surface ends to a narrow tip, never widening on the way
        var nose = shape.Body.Where(p => p.Y > 0 && p.X >= shape.BearingTo - 1e-12).OrderBy(p => p.X).ToList();
        Assert.Equal(0.00717 / 2, nose[0].Y, 12);
        Assert.True(nose[^1].Y < 0.00717 * 0.1);
        for (int i = 1; i < nose.Count; i++) Assert.True(nose[i].Y <= nose[i - 1].Y + 1e-12, $"widens at {nose[i].X}");
        // the boattail: the base narrower than the bearing surface
        Assert.Equal(0.0060 / 2, shape.Body.Where(p => p.X == 0).Max(p => p.Y), 12);
        Assert.Equal(0.0040, shape.BearingFrom, 12);
        // a flat base (GMP's tail type 0) is drawn at the full diameter
        Assert.Equal(0.00717 / 2, BulletShape.Build(0.00717, 0.0393, 0, 0, 0, 0, 0.0105, null)!.Body.Where(p => p.X == 0).Max(p => p.Y), 12);
        // a bearing surface not measured is estimated, and the drawing says so
        Assert.True(BulletShape.Build(0.00717, 0.0393, 1, 0.0040, 0.00717, 0.0060, null, null)!.Estimated);
        Assert.Null(BulletShape.Build(0.00717, 0, 1, 0, 0, 0, null, null));
    }

    // ── the sheet ──────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet : IDisposable
    {
        public readonly BulletsViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("bullets-sheet"));
        public readonly List<string> Said = [], Problems = [];
        public readonly ConcurrentQueue<Action> Posted = new();
        public LoadSession? Load;
        public RifleFile? Rifles;
        public Sheet(bool load = true, Action<Sheet>? before = null, UnitSet? units = null)
        {
            if (load) Load = OpenCopy(Posted);
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.CurrentLoad = () => Load;
            Vm.RiflesData = () => Rifles;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.Post = a => Posted.Enqueue(a);
            before?.Invoke(this);
            Vm.Open(units ?? UnitSet.Metric);
        }
        public BulletLot Lot => BulletLots.Find(Vm.Data!, Vm.SelectedId)!;
        public void Dispose() => Load?.Dispose();
    }

    [Fact]
    public void A_new_lot_is_named_after_the_loads_bullet_and_bullets_are_added_as_typed_in_the_shown_units()
    {
        using var sheet = new Sheet(units: UnitSet.Imperial);
        var vm = sheet.Vm;
        Assert.True(vm.NoLots);
        vm.NewLot();
        Assert.True(vm.HasSelected);
        string bullet = sheet.Lot.Bullet;
        Assert.False(string.IsNullOrWhiteSpace(bullet));
        Assert.Equal(bullet, sheet.Lot.Name);
        Assert.Equal("2026-12-06", sheet.Lot.Date);
        Assert.Equal("gr", vm.WeightUnit);
        Assert.Equal("in", vm.LengthUnit);
        (vm.NewWeight, vm.NewBto, vm.NewLength) = ("144.1", "0.9450", "1.5470");
        vm.AddPiece();
        var p = Assert.Single(sheet.Lot.Pieces);
        Assert.Equal(1, p.No);
        Assert.Equal(144.1 * Gr, p.WeightKg!.Value, 12);
        Assert.Equal(0.9450 * Inch, p.BtoM!.Value, 12);
        Assert.Null(p.BearingM);
        Assert.Equal(1.5470 * Inch, p.LengthM!.Value, 12);
        Assert.Equal("", vm.NewWeight);
        Assert.Single(vm.Pieces);
        // a measurement that does not read keeps the bullet out and says why
        (vm.NewWeight, vm.NewBto) = ("heavy", "");
        Assert.True(vm.NewWeightBad);
        vm.AddPiece();
        Assert.Single(sheet.Lot.Pieces);
        Assert.Contains(Loc.T("Bullets.PieceNotRead"), sheet.Said);
        (vm.NewWeight, vm.NewBto, vm.NewBearing, vm.NewLength) = ("", "", "", "");
        vm.AddPiece();
        Assert.Contains(Loc.T("Bullets.PieceEmpty"), sheet.Said);
        // undo takes the bullet back out, delete removes it
        vm.NewWeight = "144.3";
        vm.AddPiece();
        Assert.Equal(2, sheet.Lot.Pieces.Count);
        Assert.Equal(2, sheet.Lot.Pieces[1].No);
        vm.Undo();
        Assert.Single(sheet.Lot.Pieces);
        vm.DeletePiece(vm.Pieces[0]);
        Assert.Empty(sheet.Lot.Pieces);
    }

    [Fact]
    public void The_sort_shows_stats_a_histogram_and_groups_and_follows_the_measure_and_the_group_width()
    {
        using var sheet = new Sheet(load: false);
        var vm = sheet.Vm;
        vm.NewLot();
        Assert.Equal(Loc.F("Bullets.NewLotName", 1), sheet.Lot.Name);
        foreach (var w in new[] { "11.66", "11.68", "11.70", "11.67", "11.71" }) { vm.NewWeight = w; vm.NewBto = "24.1"; vm.AddPiece(); }
        Assert.Equal(5, sheet.Lot.Pieces.Count);
        Assert.True(vm.HasHistogram);
        Assert.False(vm.Histogram.Pressure);
        Assert.Equal(5, vm.Histogram.Bins.Counts.Sum());
        Assert.Equal("g", vm.MeasureUnit);
        Assert.StartsWith(Loc.F("Bullets.PiecesShort", 5).Split(':')[0], vm.StatsText);
        vm.BinText = "0.02";
        vm.ApplyBin();
        Assert.Equal(0.02, vm.Histogram.Bins.Width, 9);
        Assert.Equal(5, vm.Groups.Count == 0 ? 0 : vm.Histogram.Bins.Counts.Sum());
        Assert.All(vm.Groups, g => Assert.EndsWith("g", g.Range));
        vm.PickMeasure(BulletMeasure.Bearing);
        Assert.False(vm.HasHistogram);
        Assert.Equal(Loc.T("Bullets.NoStats"), vm.StatsText);
        vm.PickMeasure(BulletMeasure.Bto);
        Assert.Equal("mm", vm.MeasureUnit);
        Assert.True(vm.Measures.Single(m => m.Measure == BulletMeasure.Bto).On);
        vm.BinText = "wide";
        Assert.True(vm.BinBad);
    }

    [Fact]
    public void The_open_loads_lengths_the_comparator_reading_the_magazine_and_the_jump_are_shown_and_the_tools_commit_as_one_step()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        var s = Seating.Read(sheet.Load!.Doc.Snapshot());
        Assert.True(vm.HasLoad && vm.CanPlan);
        Assert.Contains(Format.In(s.OalM, Format.UnitOf(Fields.Oal, UnitSet.Metric), 3), vm.OalText);
        Assert.Equal(Loc.T("Bullets.NoMagazine"), vm.MagazineFitText);
        Assert.Equal(Loc.T("Bullets.NoBarrel"), vm.LandsText);
        vm.NewLot();
        vm.NewBto = "24.00";
        vm.AddPiece();
        // the cbto from the lot's base to ogive when the load has none of its own
        double cbto = s.CbtoM ?? Seating.CbtoAt(s, s.DepthM, s.BbtoM ?? 0.024)!.Value;
        Assert.Contains(Format.In(cbto, Format.UnitOf(Fields.Oal, UnitSet.Metric), 3), vm.CbtoText);
        // offset and magazine typed: one undo step
        vm.OffsetText = "-25.4";
        vm.MagazineText = Format.Editable(Format.In(s.OalM - 0.0005, Format.UnitOf(Fields.Oal, UnitSet.Metric), 2));
        vm.Name = "Box 1";
        Assert.True(vm.HasDraft);
        Assert.True(vm.Commit());
        Assert.Equal(-0.0254, vm.Data!.Tools.ComparatorOffsetM!.Value, 12);
        Assert.Equal("Box 1", sheet.Lot.Name);
        Assert.True(vm.MagazineTooLong);
        Assert.Contains(Format.In(cbto - 0.0254, Format.UnitOf(Fields.Oal, UnitSet.Metric), 3), vm.ReadingText);
        vm.Undo();
        Assert.Null(vm.Data!.Tools.ComparatorOffsetM);
        Assert.Null(vm.Data.Tools.MagazineM);
        Assert.NotEqual("Box 1", sheet.Lot.Name);
        vm.Redo();
        // a magazine length that does not read stays in its box, marked, and is not written
        vm.MagazineText = "long";
        Assert.True(vm.MagazineBad);
        Assert.False(vm.Commit());
        Assert.Equal("long", vm.MagazineText);
        Assert.NotNull(vm.Data.Tools.MagazineM);
        vm.MagazineText = "";
        Assert.True(vm.Commit());
        Assert.Null(vm.Data.Tools.MagazineM);

        // the barrel log's lands, measured as an overall length: the jump
        var link = LoadLinks.For(sheet.Load!)!;
        var barrel = new Barrel { Id = "b", Name = "Krieger" };
        barrel.Events.Add(new BarrelEvent { Id = "l", Kind = BarrelEvent.Lands, Date = "2026-11-30", LengthM = s.OalM + 0.0004 });
        sheet.Rifles = new RifleFile { Rifles = [new Rifle { Id = "r", Barrels = [barrel] }] };
        RifleStore.Use(sheet.Rifles, "b", link);
        vm.Close();
        vm.Open(UnitSet.Metric);
        Assert.Contains("Krieger", vm.LandsText);
        Assert.Equal(Loc.F("Bullets.Jump", "0.400 mm"), vm.JumpText);
        // measured on the comparator, the jump needs the CBTO; with it, it is the lands less the CBTO
        vm.PickLandsKind(SeatingTools.Comparator);
        Assert.Equal(SeatingTools.Comparator, vm.Data.Tools.LandsAs);
        Assert.True(vm.LandsKinds.Single(k => k.Kind == SeatingTools.Comparator).On);
        Assert.Equal(Loc.F("Bullets.Jump", Format.In(s.OalM + 0.0004 - cbto, Format.UnitOf(Fields.Oal, UnitSet.Metric), 3) + " mm"), vm.JumpText);
        // lands nearer than the CBTO: into the lands
        barrel.Events[0].LengthM = cbto - 0.0002;
        vm.Close();
        vm.Open(UnitSet.Metric);
        Assert.Equal(Loc.F("Bullets.IntoLands", "0.200 mm"), vm.JumpText);
    }

    [Fact]
    public void The_planner_runs_a_seating_ladder_through_GMPs_engine_shows_every_step_and_picks_none()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        string before = sheet.Load!.Doc.Snapshot().ToString();
        var s = Seating.Read(sheet.Load.Doc.Snapshot());
        var unit = Format.UnitOf(Fields.Oal, UnitSet.Metric);
        // the default range: from 1 mm shorter to half a millimetre longer than the load
        Assert.Equal(Format.Editable(Format.In(s.OalM - 0.001, unit)), vm.FromText);
        Assert.Equal(Format.Editable(Format.In(s.OalM + 0.0005, unit)), vm.ToText);
        Assert.Equal("11", vm.StepsText);
        vm.MagazineText = Format.Editable(Format.In(s.OalM, unit));
        vm.RunPlanNow();
        Assert.True(vm.HasSteps);
        Assert.InRange(vm.Steps.Count, 11, 12);
        var own = Assert.Single(vm.Steps, r => r.Own);
        Assert.Equal(Loc.T("Bullets.OwnStep"), own.OwnText);
        Assert.All(vm.Steps, r => Assert.True(r.Ran));
        Assert.All(vm.Steps, r => Assert.Contains(Loc.T("Bullets.StepSpoken").Split(':')[0], r.Spoken));
        Assert.Contains(vm.Steps, r => r.TooLong);
        Assert.Contains(vm.Steps, r => !r.TooLong);
        // the pressures are GMP's for each step, in GMP's units
        foreach (var (row, step) in vm.Steps.Zip(vm.Plan.Steps))
        {
            Assert.Equal(Format.Pressure(step.PressureBar, UnitSet.Metric), row.Pressure);
            Assert.Equal(Format.Milliseconds(step.BarrelTimeMs), row.Time);
            // A step over the pressure limit is marked, and only such a step
            Assert.Equal(step.Point.Sim.Level == PressureLevel.Over, row.Over);
            Assert.Equal(row.Over ? Loc.T("Ladder.OverLimitTitle") : "", row.OverText);
        }
        // the load is left as it was: the planner never seats the bullet for the user
        Assert.Equal(before, sheet.Load.Doc.Snapshot().ToString());
        Assert.False(sheet.Load.Changed);

        // a range that does not read says how to type it
        vm.StepsText = "1";
        Assert.True(vm.StepsBad);
        vm.RunPlanNow();
        Assert.Equal(Loc.F("Bullets.PlanNotRead", Seating.MostSteps), vm.PlanNote);
    }

    [Fact]
    public async Task The_planner_runs_off_the_UI_thread_and_the_newest_run_wins()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.StepsText = "5";
        vm.RunPlan();
        Assert.True(vm.Busy);
        Assert.Equal(Loc.T("Bullets.Running"), vm.PlanNote);
        vm.StepsText = "7";
        vm.RunPlan();
        await vm.Running.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        while (sheet.Posted.TryDequeue(out var a)) a();
        Assert.False(vm.Busy);
        Assert.InRange(vm.Steps.Count, 7, 8);
    }

    [Fact]
    public void Without_a_load_the_sheet_says_how_to_get_one_and_the_drawing_waits()
    {
        using var sheet = new Sheet(load: false);
        var vm = sheet.Vm;
        Assert.False(vm.HasLoad);
        Assert.False(vm.CanPlan);
        Assert.Equal(Loc.T("Bullets.NoLoad"), vm.LoadNote);
        Assert.False(vm.HasDrawing);
        Assert.Equal(Loc.T("Bullets.DrawingNoLoad"), vm.DrawingNote);
    }

    [Fact]
    public void With_a_load_the_bullet_is_drawn_from_the_lots_means_and_the_drawing_says_where_its_sizes_came_from()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        Assert.True(vm.HasDrawing);
        Assert.StartsWith(Loc.T("Bullets.DrawingFromLoad"), vm.DrawingNote);
        vm.NewLot();
        (vm.NewBto, vm.NewBearing, vm.NewLength) = ("20.0", "8.0", "34.0");
        vm.AddPiece();
        Assert.Equal(0.034, vm.Outline!.Length, 12);
        Assert.Equal(0.020, vm.Outline.DatumX!.Value, 12);
        Assert.StartsWith(Loc.T("Bullets.DrawingMeasured"), vm.DrawingNote);
        Assert.False(vm.Outline.Estimated);
    }

    [Fact]
    public void Deleting_a_lot_says_undo_brings_it_back_and_it_does()
    {
        using var sheet = new Sheet(load: false);
        var vm = sheet.Vm;
        vm.NewLot();
        vm.NewLot();
        Assert.Equal(2, vm.Lots.Count);
        vm.DeleteLot();
        Assert.Single(vm.Lots);
        Assert.Contains(Loc.T("Bullets.Deleted"), sheet.Said);
        vm.Undo();
        Assert.Equal(2, vm.Lots.Count);
    }

    [Fact]
    public void A_damaged_file_opens_with_what_still_reads_and_says_where_the_damaged_copy_is()
    {
        var store = new SideStore(TestHome.NewFolder("bullets-damaged"));
        File.WriteAllText(store.PathOf(BulletLots.Name), "{ \"schema\": 1, \"lots\": [ { \"id\": \"l\", \"name\": \"Kept\", \"pieces\": [ { \"no\": 1, \"weightKg\": \"x\" }, { \"no\": 2, \"weightKg\": 0.0117 } ] }, 7 ] }");
        using var sheet = new Sheet(load: false, before: s => s.Vm.Store = () => store);
        var vm = sheet.Vm;
        Assert.False(string.IsNullOrEmpty(vm.FileNote));
        Assert.Contains(vm.FileNote, sheet.Problems);
        Assert.Equal("Kept", Assert.Single(vm.Lots).Title);
        Assert.Equal(2, vm.Pieces.Count);
        Assert.Single(Directory.GetFiles(store.Folder, "*.damaged-*"));
    }

    [Fact]
    public void Bullets_opens_from_the_search_box_closes_with_Escape_and_a_draft_asks_before_quitting()
    {
        var shell = TestHome.Shell();
        shell.Bullets.Store = () => new SideStore(TestHome.NewFolder("shell-bullets"));
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Bullets.NewLotAction");
        shell.Palette.Items.First(i => i.Title == Loc.T("Bullets.NewLotAction")).Run();
        Assert.True(shell.Bullets.IsOpen);
        Assert.True(shell.Bullets.HasSelected);
        Assert.True(shell.AnyOverlay);
        shell.Bullets.Name = "typed, not left";
        Assert.True(shell.MustAskToQuit);
        Assert.True(shell.Escape());
        Assert.False(shell.Bullets.IsOpen);
        Assert.Equal("typed, not left", shell.Bullets.Data!.Lots[0].Name);   // closing writes the draft
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Bullets.Title");
        Assert.Contains(shell.Palette.Items, i => i.Title == Loc.T("Bullets.Title"));
    }

    [Fact]
    public void Every_key_made_from_a_name_exists_and_the_store_names_the_file()
    {
        foreach (var m in Enum.GetValues<BulletMeasure>()) Assert.True(Loc.Has("Bullets.Measure." + m), m.ToString());
        foreach (var k in SeatingTools.LandsKinds) Assert.True(Loc.Has("Bullets.LandsAs." + k), k);
        Assert.True(Loc.Has("Store.Kind." + BulletLots.Name));
        Assert.Contains("bullets.json.damaged-1", SideBook<BulletFile>.NoticeFor(BulletLots.Name, SideProblem.FromBak, "/d/bullets.json.damaged-1"));
    }

    // ── words ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_sheets_words_are_never_load_advice_and_say_model_estimate_where_they_show_the_engine()
    {
        var en = Loc.Texts("en");
        var keys = en.Keys.Where(k => k.StartsWith("Bullets.", StringComparison.Ordinal) || k == "Store.Kind.bullets").ToList();
        Assert.True(keys.Count > 100);
        var banned = new Regex(@"\b(safe|safer|best|recommend\w*|optimal|optimum|ideal|better|good|CUP|GRT)\b", RegexOptions.IgnoreCase);
        Assert.DoesNotContain(keys, k => banned.IsMatch(en[k]));
        foreach (var k in new[] { "Bullets.PlanIntro", "Bullets.StepSpoken", "Bullets.ModelEstimate" })
            Assert.Contains("model estimate", en[k], StringComparison.OrdinalIgnoreCase);
        // the bullets block is one run in every language file
        foreach (var code in Loc.Languages.Select(l => l.Code))
        {
            var file = File.ReadAllLines(Path.Combine(LangFolder(), code + ".json"));
            int first = Array.FindIndex(file, l => l.Contains("\"Bullets.", StringComparison.Ordinal));
            int last = Array.FindLastIndex(file, l => l.Contains("\"Bullets.", StringComparison.Ordinal) || l.Contains("\"Store.Kind.bullets\"", StringComparison.Ordinal));
            Assert.True(first > 0, code);
            Assert.All(file[first..(last + 1)], l => Assert.Matches("\"(Bullets\\.|Store\\.Kind\\.bullets)", l));
        }
    }

    static string LangFolder()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) return Path.Combine(d.FullName, "src", "Ogive", "Lang");
        throw new DirectoryNotFoundException("src/Ogive/Lang");
    }
}
