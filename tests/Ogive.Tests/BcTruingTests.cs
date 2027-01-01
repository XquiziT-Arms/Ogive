using System.Xml.Linq;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Downrange;
using Xunit;

namespace Ogive.Tests;

/// <summary>BC truing. The drag the Downrange sheet flies (a G1 or G7 BC, or a scale on the bullet's shape curve) is
/// found back from speeds at two or more distances, or from drops past the zero; impossible inputs are refused with a
/// reason; a value kept is stored with the load's downrange inputs marked trued (date, method, points) and is a fifth drag
/// choice; with nothing trued, everything flies and is stored exactly as before.</summary>
[Collection("Language")]
public sealed class BcTruingTests
{
    static BallisticCalcState Air(double windMs = 3, double windFrom = 90) =>
        DownrangeStore.ToState(DownrangeStore.FromState(DownrangeStore.Defaults(false)), false) with
        {
            ZeroRangeM = 100, SightHeightM = 0.05, TemperatureC = 8, PressurePa = 97000, HumidityPct = 40,
            WindSpeedMs = windMs, WindDirectionDeg = windFrom, RangeStartM = 0, RangeStepM = 100, RangeMaxM = 1000,
        };

    static DownrangeShot G1Shot(double bc = 0.48) => new(Air(), DragKind.G1, bc, 850, 0.0097);
    static DownrangeShot G7Shot(double bc = 0.29) => new(Air(), DragKind.G7, bc, 830, 0.0113);

    static ShapeDrag Curve() => new([0.5, 0.9, 1.0, 1.2, 2.0, 3.0], [0.16, 0.19, 0.36, 0.34, 0.28, 0.24], 0.0113, 0.00782);
    static DownrangeShot ShapeShot(double scale = 1.0) => new(Air(), DragKind.Shape, 0, 830, 0.0113, null, Curve(), scale);

    /// <summary>Speeds at <paramref name="far"/> flown flat from <paramref name="near"/> (where the first chronograph is) at
    /// the true drag: what a second chronograph or a radar would read.</summary>
    static List<TruingPoint> Speeds(DownrangeShot truth, double nearM, params double[] far)
    {
        var offsets = far.Select(r => r - nearM).ToList();
        var flown = Downrange.Fly(Downrange.Integrator(truth), truth.MuzzleVelocity, 0, offsets);
        return [new(nearM, truth.MuzzleVelocity), .. far.Select((r, i) => new TruingPoint(r, flown[i].Speed))];
    }

    /// <summary>Drops of the zeroed trajectory at the true drag: come-ups (rad) or distances under the line of sight (m).</summary>
    static List<TruingPoint> Drops(DownrangeShot truth, bool angular, params double[] ranges)
    {
        var rows = Downrange.Solve(truth, ranges)!.Solution.Rows;
        return rows.Select(r => new TruingPoint(r.RangeM, angular ? r.ElevationMil * BcTruing.MilRad : -r.DropM)).ToList();
    }

    static void Near(double expected, double actual, double rel = 1e-6) =>
        Assert.True(Math.Abs(actual - expected) <= rel * Math.Abs(expected), $"expected {expected}, got {actual}");

    // ── round trips ──────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(DragKind.G1, 0.48, 0.30)]
    [InlineData(DragKind.G1, 0.48, 0.90)]
    [InlineData(DragKind.G7, 0.29, 0.20)]
    [InlineData(DragKind.G7, 0.29, 0.45)]
    public void One_far_speed_gives_the_bc_back(DragKind kind, double truth, double start)
    {
        var real = kind == DragKind.G7 ? G7Shot(truth) : G1Shot(truth);
        var points = Speeds(real, 3, 603);
        var o = BcTruing.FromSpeeds(real with { Bc = start, MuzzleVelocity = 1 }, points);
        Assert.True(o.Ok, o.Problem.ToString());
        Near(truth, o.Result!.Value);
        Assert.True(o.Result.Rms < 1e-6);
        Assert.Equal(points[1].Value, o.Result.Fitted[1], 6);
        Assert.Equal(points[0].Value, o.Result.Fitted[0]);
    }

    [Fact]
    public void Several_speeds_in_any_order_give_the_bc_back_by_least_squares()
    {
        var real = G7Shot(0.305);
        var points = Speeds(real, 0, 300, 600, 900);
        points.Reverse();
        var o = BcTruing.FromSpeeds(real with { Bc = 0.2 }, points);
        Assert.True(o.Ok);
        Near(0.305, o.Result!.Value);
        // with noise the fit sits between what each point alone gives
        var noisy = points.Select((p, i) => p with { Value = p.Value + (i == 0 ? 2 : i == 1 ? -2 : 0) }).ToList();
        var n = BcTruing.FromSpeeds(real, noisy);
        Assert.True(n.Ok);
        var alone = noisy.Take(3).Select(p => BcTruing.FromSpeeds(real, [p, noisy[3]]).Result!.Value).ToList();
        Assert.InRange(n.Result!.Value, alone.Min(), alone.Max());
        Assert.True(n.Result.Rms > 0);
    }

    [Fact]
    public void A_muzzle_speed_and_a_downrange_speed_of_the_zeroed_trajectory_give_the_bc_back_closely()
    {
        var real = G1Shot(0.51);
        var rows = Downrange.Solve(real, [0, 800])!.Solution.Rows;
        var o = BcTruing.FromSpeeds(real with { Bc = 0.3 }, [new(0, rows[0].Velocity), new(800, rows[1].Velocity)]);
        Near(0.51, o.Result!.Value, 1e-3);   // the zeroed path is a hair longer than the flat one
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Drops_give_the_bc_back(bool angular)
    {
        var real = G7Shot(0.29);
        var one = BcTruing.FromDrops(real with { Bc = 0.5 }, Drops(real, angular, 800), angular);
        Assert.True(one.Ok, one.Problem.ToString());
        Near(0.29, one.Result!.Value);
        var several = BcTruing.FromDrops(real with { Bc = 0.15 }, Drops(real, angular, 300, 600, 900), angular);
        Near(0.29, several.Result!.Value);
        Assert.True(several.Result.Rms < 1e-6);
    }

    [Fact]
    public void A_shape_curve_trues_a_drag_scale_by_speeds_and_by_drops()
    {
        var real = ShapeShot(1.12);
        var s = BcTruing.FromSpeeds(ShapeShot(), Speeds(real, 2, 500, 800));
        Assert.True(s.Ok, s.Problem.ToString());
        Near(1.12, s.Result!.Value);
        var d = BcTruing.FromDrops(ShapeShot(0.6), Drops(real, true, 700), true);
        Near(1.12, d.Result!.Value);
    }

    [Fact]
    public void Drop_units_convert_both_ways()
    {
        foreach (var u in new[] { TruingDropUnit.Moa, TruingDropUnit.Mil, TruingDropUnit.Inch, TruingDropUnit.Cm })
            Assert.Equal(7.25, BcTruing.DropFromBase(BcTruing.DropToBase(7.25, u), u), 12);
        Assert.Equal(Math.PI / 10800, BcTruing.DropToBase(1, TruingDropUnit.Moa), 15);
        Assert.Equal(0.001, BcTruing.DropToBase(1, TruingDropUnit.Mil), 15);
        Assert.Equal(0.0254, BcTruing.DropToBase(1, TruingDropUnit.Inch), 15);
        Assert.Equal(0.01, BcTruing.DropToBase(1, TruingDropUnit.Cm), 15);
        Assert.True(BcTruing.Angular(TruingDropUnit.Moa) && BcTruing.Angular(TruingDropUnit.Mil));
        Assert.False(BcTruing.Angular(TruingDropUnit.Inch) || BcTruing.Angular(TruingDropUnit.Cm));
    }

    // ── refused ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Impossible_speeds_are_refused_with_the_row()
    {
        var shot = G1Shot();
        Assert.Equal(TruingProblem.TooFew, BcTruing.FromSpeeds(shot, [new(0, 850)]).Problem);
        Assert.Equal(TruingProblem.TooFew, BcTruing.FromSpeeds(shot, []).Problem);
        var same = BcTruing.FromSpeeds(shot, [new(0, 850), new(600, 600), new(600, 610)]);
        Assert.Equal((TruingProblem.SameRange, 2), (same.Problem, same.Point));
        var faster = BcTruing.FromSpeeds(shot, [new(600, 600), new(0, 850), new(900, 860)]);
        Assert.Equal((TruingProblem.NotSlower, 2), (faster.Problem, faster.Point));
        var bad = BcTruing.FromSpeeds(shot, [new(0, 850), new(double.NaN, 600)]);
        Assert.Equal((TruingProblem.BadPoint, 1), (bad.Problem, bad.Point));
        Assert.Equal(TruingProblem.BadPoint, BcTruing.FromSpeeds(shot, [new(0, 850), new(600, -5)]).Problem);
        // barely slower a kilometre out: no BC up to the largest gives it
        var far = BcTruing.FromSpeeds(shot, [new(0, 850), new(1000, 849)]);
        Assert.Equal((TruingProblem.NoSolution, 1), (far.Problem, far.Point));
        // stopped short: no BC down to the smallest slows it that much
        Assert.Equal(TruingProblem.NoSolution, BcTruing.FromSpeeds(shot, [new(0, 850), new(50, 100)]).Problem);
        Assert.Equal(TruingProblem.NoShot, BcTruing.FromSpeeds(shot with { MassKg = 0 }, [new(0, 850), new(600, 600)]).Problem);
    }

    [Fact]
    public void Impossible_drops_are_refused_with_the_row()
    {
        var shot = G7Shot();
        Assert.Equal(TruingProblem.TooFew, BcTruing.FromDrops(shot, [], true).Problem);
        var inside = BcTruing.FromDrops(shot, [new(600, 0.004), new(100, 0.0001)], true);
        Assert.Equal((TruingProblem.InsideZero, 1), (inside.Problem, inside.Point));
        var above = BcTruing.FromDrops(shot, [new(600, -0.004)], true);
        Assert.Equal((TruingProblem.NotBelow, 0), (above.Problem, above.Point));
        var same = BcTruing.FromDrops(shot, [new(600, 0.004), new(600, 0.005)], true);
        Assert.Equal(TruingProblem.SameRange, same.Problem);
        Assert.Equal(TruingProblem.BadPoint, BcTruing.FromDrops(shot, [new(600, 2)], true).Problem);
        // 1 MOA of come-up at 800 m: no BC flies that flat
        var flat = BcTruing.FromDrops(shot, [new(800, BcTruing.DropToBase(1, TruingDropUnit.Moa))], true);
        Assert.Equal((TruingProblem.NoSolution, 0), (flat.Problem, flat.Point));
        Assert.Equal(TruingProblem.NoShot, BcTruing.FromDrops(shot with { MuzzleVelocity = 0 }, [new(600, 0.004)], true).Problem);
    }

    // ── the drag scale ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_drag_scale_of_one_flies_exactly_as_before_and_two_as_half_the_bc()
    {
        var ranges = Downrange.Ranges(Air())!;
        var plain = Downrange.Solve(new DownrangeShot(Air(), DragKind.G1, 0.48, 850, 0.0097), ranges)!;
        var one = Downrange.Solve(new DownrangeShot(Air(), DragKind.G1, 0.48, 850, 0.0097, null, null, 1.0), ranges)!;
        Assert.Equal(plain.Solution.Rows, one.Solution.Rows);
        Assert.Equal(plain.Solution.ZeroAngleRad, one.Solution.ZeroAngleRad);
        Assert.Equal(1.0, Downrange.Inputs(plain.Shot, ranges).DragScale);
        var doubled = Downrange.Solve(G1Shot(0.48) with { DragScale = 2 }, ranges)!;
        var half = Downrange.Solve(G1Shot(0.24), ranges)!;
        for (int i = 0; i < half.Solution.Rows.Count; i++)
            Assert.Equal(half.Solution.Rows[i].DropM, doubled.Solution.Rows[i].DropM, 9);
    }

    // ── stored ───────────────────────────────────────────────────────────────────────────────────────────────────

    static TruedDrag Kept() => new()
    {
        Drag = DownrangeStore.G7, Value = 0.301, Method = DownrangeStore.Drops, Date = "2027-01-01", Unit = "mil", MuzzleVelocity = 842.5,
        Points = [new() { RangeM = 600, Value = 0.0051 }, new() { RangeM = 900, Value = 0.0093 }], Day = "day-1",
    };

    [Fact]
    public void A_trued_drag_is_stored_read_back_and_copied()
    {
        var store = new SideStore(TestHome.NewFolder("bctruing-store"));
        var rec = DownrangeStore.FromState(DownrangeStore.Defaults(false));
        rec.Load = new LoadLink { Path = "/loads/a.grtload" };
        rec.Trued = Kept();
        rec.Drag = DownrangeStore.Trued;
        store.Write(DownrangeStore.Kind, new DownrangeFile { Loads = [rec] });
        var back = store.Read(DownrangeStore.Kind).Data.Loads.Single();
        Assert.Equal(DownrangeStore.Trued, back.Drag);
        var t = back.Trued!;
        Assert.Equal((DownrangeStore.G7, 0.301, DownrangeStore.Drops, "2027-01-01", "mil", 842.5, "day-1"),
            (t.Drag, t.Value, t.Method, t.Date, t.Unit, t.MuzzleVelocity, t.Day));
        Assert.Equal([600.0, 900.0], t.Points.Select(p => p.RangeM));
        Assert.Equal([0.0051, 0.0093], t.Points.Select(p => p.Value));
        var copy = DownrangeStore.Copy(back);
        Assert.NotSame(back.Trued, copy.Trued);
        Assert.NotSame(back.Trued!.Points, copy.Trued!.Points);
        Assert.Equal(0.301, copy.Trued.Value);
    }

    [Fact]
    public void A_broken_trued_drag_is_dropped_and_trued_without_one_is_auto()
    {
        var f = new DownrangeFile();
        foreach (var (path, trued) in new (string, TruedDrag?)[]
        {
            ("/a", new TruedDrag { Drag = "g5", Value = 0.3, Method = DownrangeStore.Speeds }),
            ("/b", new TruedDrag { Drag = DownrangeStore.G1, Value = -1, Method = DownrangeStore.Speeds }),
            ("/c", new TruedDrag { Drag = DownrangeStore.Shape, Value = 30, Method = DownrangeStore.Speeds }),
            ("/d", new TruedDrag { Drag = DownrangeStore.G1, Value = 0.4, Method = "guess" }),
            ("/e", null),
        })
        {
            var r = DownrangeStore.FromState(DownrangeStore.Defaults(false));
            r.Load = new LoadLink { Path = path };
            r.Trued = trued;
            r.Drag = DownrangeStore.Trued;
            f.Loads.Add(r);
        }
        var ok = DownrangeStore.FromState(DownrangeStore.Defaults(false));
        ok.Load = new LoadLink { Path = "/f" };
        ok.Trued = new TruedDrag { Drag = DownrangeStore.Shape, Value = 1.1, Method = DownrangeStore.Drops, Unit = "furlong", MuzzleVelocity = -3,
            Points = [.. Enumerable.Range(1, 20).Select(i => new TruedPoint { RangeM = i * 100, Value = 0.001 * i }), new() { RangeM = double.NaN }] };
        f.Loads.Add(ok);
        DownrangeStore.Tidy(f);
        foreach (var l in f.Loads.Take(5)) { Assert.Null(l.Trued); Assert.Equal("", l.Drag); }
        var t = f.Loads[5].Trued!;
        Assert.Equal(("moa", 0.0, DownrangeStore.MaxPoints, "", ""), (t.Unit, t.MuzzleVelocity, t.Points.Count, t.Date, t.Day));
    }

    [Fact]
    public void A_file_with_a_broken_part_keeps_its_trued_drag()
    {
        string folder = TestHome.NewFolder("bctruing-salvage");
        var store = new SideStore(folder);
        var rec = DownrangeStore.FromState(DownrangeStore.Defaults(false));
        rec.Load = new LoadLink { Path = "/loads/a.grtload" };
        rec.Trued = Kept();
        rec.Drag = DownrangeStore.Trued;
        store.Write(DownrangeStore.Kind, new DownrangeFile { Loads = [rec] });
        string file = store.PathOf(DownrangeStore.Name);
        string text = File.ReadAllText(file);
        Assert.Contains("\"trued\"", text);
        File.WriteAllText(file, text.Replace("\"zeroRangeM\": 100", "\"zeroRangeM\": \"broken\""));
        var back = store.Read(DownrangeStore.Kind).Data.Loads.Single();
        Assert.Equal(0.301, back.Trued!.Value);
        Assert.Equal(DownrangeStore.Trued, back.Drag);
    }

    [Fact]
    public void Nothing_trued_writes_no_trued_part()
    {
        var store = new SideStore(TestHome.NewFolder("bctruing-none"));
        var rec = DownrangeStore.FromState(DownrangeStore.Defaults(false));
        rec.Load = new LoadLink { Path = "/loads/a.grtload" };
        store.Write(DownrangeStore.Kind, new DownrangeFile { Loads = [rec] });
        Assert.DoesNotContain("trued", File.ReadAllText(store.PathOf(DownrangeStore.Name)));
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────────

    static int _copies;

    static LoadSession OpenCopy()
    {
        string example = GmpLoads.Examples.First(e => LoadBc.Of(XDocument.Load(GmpLoads.Path_(e))) is { } b && (b.G1 > 0 || b.G7 > 0));
        string path = Path.Combine(TestHome.NewFolder("bctruing-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example), path);
        return LoadSession.Open(path);
    }

    sealed class Sheet : IDisposable
    {
        public readonly DownrangeViewModel Vm = new();
        public readonly SideStore Store;
        public readonly LoadSession Load;
        public Sheet()
        {
            Loc.Use("en");
            Load = OpenCopy();
            Store = new SideStore(TestHome.NewFolder("bctruing-sheet"));
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.RunWork = work => Task.FromResult(work());
            Vm.Open(UnitSet.Metric);
        }
        public LoadDownrange? Stored => SideStore.ReadOne(DownrangeStore.Kind, Store.PathOf(DownrangeStore.Name)) is { } f && LoadLinks.For(Load) is { } link
            ? DownrangeStore.LoadOf(f, link) : null;
        public void Dispose() { Vm.Close(); Load.Dispose(); }
    }

    static string Typed(double v) => v.ToString("0.0###", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void The_sheet_finds_keeps_flies_undoes_and_removes_a_trued_bc()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        Assert.NotNull(vm.Result);
        var before = vm.Result!;
        Assert.Equal(4, vm.DragChoices.Count);   // Trued is listed only once there is one
        Assert.False(vm.HasTrued);
        Assert.Equal(1.0, before.Shot.DragScale);

        // speeds a chronograph and a radar read for a BC 8 % under the load's
        double truth = Math.Round(before.Shot.Bc * 0.92, 4);
        var points = Speeds(before.Shot with { Bc = truth }, 0, 700);
        vm.TruingRows[0].Range = "0"; vm.TruingRows[0].Value = Typed(points[0].Value);
        vm.TruingRows[2].Range = "700"; vm.TruingRows[2].Value = Typed(points[1].Value);
        vm.FindTruing();
        Assert.True(vm.CanKeepTruing, vm.TruingText);
        Assert.StartsWith("Found: ", vm.TruingText);
        Assert.NotEqual("", vm.TruingRows[2].Model);
        Assert.Null(sheet.Stored?.Trued);   // finding keeps nothing

        vm.KeepTruing();
        var kept = sheet.Stored!.Trued!;
        Assert.Equal(DownrangeStore.Trued, sheet.Stored!.Drag);
        Assert.Equal(DownrangeStore.Speeds, kept.Method);
        Assert.Equal(DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), kept.Date);
        Near(truth, kept.Value, 1e-3);
        Assert.Equal(2, kept.Points.Count);
        Assert.Equal(5, vm.DragChoices.Count);
        Assert.True(vm.DragChoices[4].Id == DownrangeViewModel.Trued && vm.DragChoices[4].On && vm.DragChoices[4].Title == "Trued");
        Assert.True(vm.HasTrued);
        Assert.False(vm.BcUsed);
        Assert.Contains("Trued from your measured speeds", vm.BcNote);
        Assert.Equal(kept.Value, vm.Result!.Shot.Bc);
        Assert.Equal(before.Shot.Kind, vm.Result.Shot.Kind);
        Assert.Contains("trued", string.Join(" ", vm.Conditions()));

        // Auto flies the load's BC again, the trued one stays listed
        vm.ChooseDrag(vm.DragChoices[0]);
        Assert.Equal(before.Solution.Rows, vm.Result!.Solution.Rows);
        Assert.Equal(5, vm.DragChoices.Count);
        Assert.False(vm.DragChoices[4].On);
        vm.ChooseDrag(vm.DragChoices[4]);
        Assert.Equal(kept.Value, vm.Result!.Shot.Bc);

        // the load keeps its own BC
        Assert.Equal(before.Shot.Bc, DownrangeViewModel.DragOf(DownrangeStore.FromState(DownrangeStore.Defaults(false)), LoadBc.Of(sheet.Load.Doc.Snapshot())).Bc);

        vm.RemoveTruing();
        Assert.Null(sheet.Stored!.Trued);
        Assert.Equal("", sheet.Stored!.Drag);
        Assert.Equal(4, vm.DragChoices.Count);
        Assert.Equal(before.Solution.Rows, vm.Result!.Solution.Rows);
        vm.Undo();
        Assert.NotNull(sheet.Stored!.Trued);
        Assert.Equal(5, vm.DragChoices.Count);
        Assert.True(vm.DragChoices[4].On);
    }

    [Fact]
    public void The_sheet_trues_from_drops_and_says_why_it_cannot()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        var shot = vm.Result!.Shot;
        vm.ChooseTruingMethod(vm.TruingMethods[1]);
        Assert.True(vm.ByDrops);
        vm.ChooseTruingUnit(vm.TruingUnits[1]);   // mil
        Assert.Equal("Drop mil", vm.TruingValueHead);
        var drops = Drops(shot with { Bc = shot.Bc * 1.05 }, true, 600);
        vm.TruingRows[0].Range = "600"; vm.TruingRows[0].Value = (drops[0].Value / BcTruing.MilRad).ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture);
        vm.FindTruing();
        Assert.True(vm.CanKeepTruing, vm.TruingText);
        Assert.Contains("Found: ", vm.TruingText);
        vm.KeepTruing();
        var t = sheet.Stored!.Trued!;
        Assert.Equal((DownrangeStore.Drops, "mil"), (t.Method, t.Unit));
        Assert.Equal(shot.MuzzleVelocity, t.MuzzleVelocity);
        Near(shot.Bc * 1.05, t.Value, 1e-4);
        Assert.Contains("Trued from your measured drops", vm.BcNote);

        vm.TruingRows[0].Range = "50";
        vm.FindTruing();
        Assert.Contains("inside the zero", vm.TruingText);
        Assert.False(vm.CanKeepTruing);
        vm.TruingRows[0].Range = "600"; vm.TruingRows[0].Value = "-1";
        vm.FindTruing();
        Assert.Contains("below the line of sight", vm.TruingText);
        vm.TruingRows[0].Value = "x";
        vm.FindTruing();
        Assert.StartsWith("Row 1 does not read", vm.TruingText);
        vm.TruingRows[0].Range = vm.TruingRows[0].Value = "";
        vm.FindTruing();
        Assert.Equal("Type the drop at one range at least.", vm.TruingText);
        vm.ChooseTruingMethod(vm.TruingMethods[0]);
        vm.TruingRows[0].Range = "0"; vm.TruingRows[0].Value = "800";
        vm.TruingRows[1].Range = "300"; vm.TruingRows[1].Value = "810";
        vm.FindTruing();
        Assert.Contains("Row 2: the speed further out", vm.TruingText);
    }

    [Fact]
    public void Without_truing_the_sheet_stores_and_flies_as_before()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.ChooseDrag(vm.DragChoices[2]);
        Assert.Equal(DownrangeStore.G7, sheet.Stored!.Drag);
        Assert.DoesNotContain("trued", File.ReadAllText(sheet.Store.PathOf(DownrangeStore.Name)));
        Assert.Equal(1.0, vm.Result?.Shot.DragScale ?? 1.0);
        Assert.Equal(4, vm.DragChoices.Count);
    }

    [Fact]
    public void Every_language_has_the_new_words()
    {
        string[] keys =
        [
            "Downrange.DragTrued", "Downrange.TruingCaps", "Downrange.TruingIntro", "Downrange.TruingFor", "Downrange.TruingForShape",
            "Downrange.TruingBySpeeds", "Downrange.TruingByDrops", "Downrange.TruingDistance", "Downrange.TruingDrop", "Downrange.TruingModel",
            "Downrange.TruingMv", "Downrange.TruingMvHint", "Downrange.TruingDropsWarn", "Downrange.TruingFind", "Downrange.TruingKeep",
            "Downrange.TruingKeepTip", "Downrange.TruingRemove", "Downrange.TruingFound", "Downrange.TruingRowBad", "Downrange.TruingTwoSpeeds",
            "Downrange.TruingOneDrop", "Downrange.TruingSameRange", "Downrange.TruingNotSlower", "Downrange.TruingInsideZero",
            "Downrange.TruingNotBelow", "Downrange.TruingNoBc", "Downrange.TruingNoScale", "Downrange.TruingNoMv", "Downrange.TruingKept",
            "Downrange.TruingRemoved", "Downrange.BcTruedSpeeds", "Downrange.BcTruedDrops", "Downrange.TruedShape", "Downrange.TruedKind",
            "Downrange.CondShotShapeTrued", "HelpR1338.downrange.Truing",
        ];
        // the sentences: translated in every language (a short label may be the same word)
        string[] sentences = [.. keys.Where(k => k is not ("Downrange.DragTrued" or "Downrange.TruingBySpeeds" or "Downrange.TruingByDrops"
            or "Downrange.TruingModel" or "Downrange.TruingMv" or "Downrange.TruingDistance" or "Downrange.TruingDrop" or "Downrange.TruedKind"
            or "Downrange.TruingFind" or "Downrange.TruingKeep"))];
        string dir = Path.Combine(AppContext.BaseDirectory, "Lang");
        if (!Directory.Exists(dir)) dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/Ogive/Lang"));
        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        var en = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "en.json"))).RootElement;
        foreach (var file in files)
        {
            var d = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file)).RootElement;
            bool english = Path.GetFileName(file) == "en.json";
            foreach (var k in keys)
            {
                string t = d.GetProperty(k).GetString()!;
                Assert.False(string.IsNullOrWhiteSpace(t), $"{file}: {k}");
                Assert.DoesNotContain("GRT", t);
                if (!english && sentences.Contains(k)) Assert.NotEqual(en.GetProperty(k).GetString(), t);
            }
            Assert.Contains("{3}", d.GetProperty("Downrange.CondShotShapeTrued").GetString());
            Assert.Contains("MC DRAG", d.GetProperty("Downrange.CondShotShapeTrued").GetString());
        }
    }

    [Fact]
    public void The_downrange_help_page_tells_of_truing()
    {
        var page = HelpPages.All.Single(p => p.Id == "downrange");
        Assert.Contains("HelpR1338.downrange.Truing", page.Extra);
    }
}
