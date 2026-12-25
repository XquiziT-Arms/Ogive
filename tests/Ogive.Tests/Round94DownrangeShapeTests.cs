using System.Xml.Linq;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.BulletDrag;
using Ogive.Features.Card;
using Ogive.Features.Downrange;
using Xunit;
using Ext = Grt.Engine.Exterior;
using SpreadStore = Ogive.Core.Store.Spreads;

namespace Ogive.Tests;

/// <summary>Downrange flies the bullet's own drag curve from its kept shape (McCoy's MC DRAG, the bullet
/// drag sheet's) as a fourth drag choice, Shape. The curve's retardation is ½·ρ·v²·Cd·A/m, flat beyond McDrag's Mach 0.5
/// to 4; a curve built from G1 flies as GMP's own G1; with no kept shape the sheet says how to keep one; the choice is kept
/// in downrange.json and Auto, G1 and G7 fly exactly as before the Shape choice.</summary>
[Collection("Language")]
public sealed class Round94DownrangeShapeTests
{
    static int _copies;

    /// <summary>A scratch copy of the first GMP example whose bullet has a BC (the load).</summary>
    static LoadSession OpenCopy()
    {
        string example = GmpLoads.Examples.First(e => LoadBc.Of(XDocument.Load(GmpLoads.Path_(e))) is { } b && (b.G1 > 0 || b.G7 > 0));
        string path = Path.Combine(TestHome.NewFolder("r94-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example), path);
        return LoadSession.Open(path);
    }

    /// <summary>The shape kept for the test load's bullet: a 16 mm secant nose (RT/R 0.5) to a 1.6 mm meplat, as the sheet
    /// test keeps it.</summary>
    const double NoseM = 0.016, MeplatM = 0.0016, RtR = 0.5;

    static void KeepShape(SideStore store, LoadSession load, double noseM = NoseM)
    {
        var bullet = DragBullet.Of(load.Doc)!;
        Assert.True(BulletLots.Open(store).Change(f => BulletLots.SetShape(f, bullet.Name, bullet.DiameterM, noseM, MeplatM, RtR, "2026-12-25"), out _));
    }

    sealed class Sheet : IDisposable
    {
        public readonly DownrangeViewModel Vm = new();
        public readonly SideStore Store;
        public LoadSession? Load;
        public Sheet(LoadSession? load, SideStore? store = null, Action<SideStore, LoadSession?>? before = null)
        {
            Loc.Use("en");
            Load = load;
            Store = store ?? new SideStore(TestHome.NewFolder("r94-sheet"));
            before?.Invoke(Store, load);
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.RunWork = work => Task.FromResult(work());
            Vm.Open(UnitSet.Metric);
        }
        public LoadDownrange? Stored => SideStore.ReadOne(DownrangeStore.Kind, Store.PathOf(DownrangeStore.Name)) is { } f && Load != null && LoadLinks.For(Load) is { } link
            ? DownrangeStore.LoadOf(f, link) : null;
        public void Choose(string id) => Vm.ChooseDrag(Vm.DragChoices.Single(c => c.Id == id));
        public void Dispose() { Vm.Close(); Load?.Dispose(); }
    }

    // ── the drag model ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_retardation_is_half_rho_v_squared_Cd_A_over_m_held_flat_beyond_the_curve()
    {
        double[] machs = [0.5, 1.0, 2.0, 4.0], cds = [0.20, 0.40, 0.30, 0.25];
        const double mass = 0.00933, d = 0.00671;
        var drag = new ShapeDrag(machs, cds, mass, d);
        var air = new Ext.Atmosphere(288.15, 101325.0);
        double area = Math.PI * d * d / 4;
        double Hand(double mach, double cd)
        {
            double v = mach * air.SpeedOfSound;
            return 0.5 * air.Density * v * v * cd * area / mass;
        }
        foreach (var (mach, cd) in new[]
        {
            (0.2, 0.20), (0.5, 0.20),   // below the curve: held at Mach 0.5's
            (0.75, 0.30), (1.0, 0.40), (1.5, 0.35), (3.0, 0.275), (4.0, 0.25),
            (4.8, 0.25),                // above it: held at Mach 4's
        })
        {
            Assert.Equal(cd, drag.Cd(mach), 12);
            double got = drag.Retardation(mach * air.SpeedOfSound, air);
            Assert.Equal(Hand(mach, cd), got, 9);
            Assert.True(Math.Abs(got - Hand(mach, cd)) <= 1e-12 * Hand(mach, cd), $"Mach {mach}: {got} vs {Hand(mach, cd)}");
        }
        Assert.Equal(0.5, drag.MinMach);
        Assert.Equal(4.0, drag.MaxMach);
        Assert.Throws<ArgumentException>(() => new ShapeDrag([1.0, 0.5], [0.3, 0.2], mass, d));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ShapeDrag(machs, cds, 0, d));
    }

    [Fact]
    public void A_curve_built_from_G1_flies_as_GMPs_own_G1()
    {
        // GMP's G1: π/8·ρ·v²·Cd_G1(M)/BC_SI. The same retardation from ½·ρ·v²·Cd·(π·d²/4)/m needs Cd = Cd_G1·(m/d²)/BC_SI,
        // the G1 curve times the bullet's form factor. GMP's G1 table has its points every 0.025 Mach from 0 to 5, so a
        // curve sampled there is the table itself.
        const double bc = 0.45, mass = 0.0108, d = 0.00782;
        double bcSi = bc * 703.0696;   // lb/in² to kg/m², as GMP's StandardDrag
        var machs = Enumerable.Range(0, 201).Select(i => i * 0.025).ToArray();
        var cds = machs.Select(m => Ext.StandardDrag.G1Table.Cd(m) * mass / (d * d) / bcSi).ToArray();
        var curve = new ShapeDrag(machs, cds, mass, d);
        var state = DownrangeStore.ToState(DownrangeStore.FromState(DownrangeStore.Defaults(false)), false) with
        {
            TemperatureC = 8, PressurePa = 92000, HumidityPct = 40, WindSpeedMs = 4, WindDirectionDeg = 90,
            ZeroRangeM = 100, RangeStartM = 0, RangeStepM = 50, RangeMaxM = 1500,
        };
        var ranges = Downrange.Ranges(state)!;
        var g1 = Downrange.Solve(new DownrangeShot(state, DragKind.G1, bc, 850, mass), ranges)!;
        var shape = Downrange.Solve(new DownrangeShot(state, DragKind.Shape, 0, 850, mass, null, curve), ranges)!;
        Assert.Equal(g1.Solution.Rows.Count, shape.Solution.Rows.Count);
        Assert.Equal(g1.Solution.ZeroAngleRad, shape.Solution.ZeroAngleRad, 12);
        for (int i = 0; i < g1.Solution.Rows.Count; i++)
        {
            var (a, b) = (g1.Solution.Rows[i], shape.Solution.Rows[i]);
            Assert.Equal(a.RangeM, b.RangeM);
            Assert.True(Math.Abs(a.DropM - b.DropM) < 1e-6, $"{a.RangeM} m drop: {a.DropM} vs {b.DropM}");
            Assert.True(Math.Abs(a.WindM - b.WindM) < 1e-6, $"{a.RangeM} m wind: {a.WindM} vs {b.WindM}");
            Assert.True(Math.Abs(a.Velocity - b.Velocity) < 1e-6, $"{a.RangeM} m velocity: {a.Velocity} vs {b.Velocity}");
            Assert.True(Math.Abs(a.TimeOfFlight - b.TimeOfFlight) < 1e-9, $"{a.RangeM} m time: {a.TimeOfFlight} vs {b.TimeOfFlight}");
        }
        Assert.Equal(g1.Transonic, shape.Transonic);
        Assert.True(g1.Solution.Rows[^1].Velocity < 343);   // the test reaches the subsonic part of the table too
    }

    [Fact]
    public void A_shape_McDrag_refuses_gives_no_curve()
    {
        var ok = new McDragInput(6.71, 5.3, 2.4, 0.5, 0.9, 0.75, 0.24, 1, BoundaryLayer.LaminarTurbulent);
        var curve = ShapeDrag.From(ok, 0.00933);
        Assert.NotNull(curve);
        Assert.Equal(McDrag.Machs.Length, McDrag.Table(ok)!.Count);
        Assert.Equal(McDrag.Table(ok)![5].Cd0, curve!.Cd(McDrag.Table(ok)![5].Mach), 12);
        Assert.Equal(0.0671 / 10, curve.DiameterM, 12);
        Assert.Null(ShapeDrag.From(ok with { Nose = 0 }, 0.00933));
        Assert.Null(ShapeDrag.From(ok, 0));
    }

    // ── one builder for the sheet and Downrange ──────────────────────────────────────────────────────────────────

    [Fact]
    public void The_drag_sheet_and_Downrange_build_the_same_shape()
    {
        using var session = OpenCopy();
        var book = BulletLots.Open(new SideStore(TestHome.NewFolder("r94-same")));
        var vm = new BulletDragViewModel();
        Loc.Use("en");
        vm.Open(() => session, () => book, UnitSet.Metric);
        vm.NoseText = Format.Number(16, 1);
        vm.MeplatText = Format.Number(1.6, 1);
        vm.RtrText = Format.Number(0.5, 1);
        vm.Save();
        var note = Assert.Single(book.Data.Shapes);
        var bullet = DragBullet.Of(session.Doc)!;
        Assert.Same(note, bullet.NoteIn(book.Data));
        var input = bullet.Kept(note)!;
        Assert.Equal(BoundaryLayer.LaminarTurbulent, input.Layer);   // the sheet's default
        var table = McDrag.Table(input)!;
        Assert.Equal(table.Count, vm.Rows.Count);
        for (int i = 0; i < table.Count; i++)
            Assert.Equal(table[i].Cd0.ToString("0.000", Loc.Culture), vm.Rows[i].Cd);
        var curve = ShapeDrag.From(input, bullet.MassKg)!;
        foreach (var r in table) Assert.Equal(r.Cd0, curve.Cd(r.Mach), 12);
        Assert.False(string.IsNullOrWhiteSpace(Loc.T("BulletDrag.DownrangeHint")));
        Assert.Contains("Shape", Loc.T("BulletDrag.DownrangeHint"));
        vm.Close();
    }

    [Fact]
    public void A_kept_shape_needs_a_nose_and_sizes_the_bullet_can_have()
    {
        using var session = OpenCopy();
        var b = DragBullet.Of(session.Doc)!;
        BulletShapeNote Note(double? nose, double? meplat = null, double? rtr = null) =>
            new() { Bullet = b.Name, DiameterM = b.DiameterM, NoseM = nose, MeplatM = meplat, RtR = rtr, Date = "2026-12-25" };
        Assert.Null(b.Kept(Note(null)));
        Assert.Null(b.Kept(Note(b.LengthM)));                       // longer than the bullet
        Assert.Null(b.Kept(Note(0.016, b.DiameterM)));              // a meplat as wide as the bullet
        Assert.Null(b.Kept(Note(0.016, 0, 1.5)));                   // RT/R above 1
        var sharp = b.Kept(Note(0.016))!;                           // no meplat: a point; no RT/R: tangent
        Assert.Equal(0, sharp.Meplat);
        Assert.Equal(1, sharp.RtR);
        Assert.Equal(b.LengthM / b.DiameterM, sharp.Length, 12);
        Assert.Equal(b.TailM / b.DiameterM, sharp.BoatTail, 12);
    }

    // ── Downrange ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Shape_flies_the_kept_shape_without_the_BC()
    {
        using var sheet = new Sheet(OpenCopy(), before: (store, load) => KeepShape(store, load!));
        var vm = sheet.Vm;
        Assert.Equal(4, vm.DragChoices.Count);
        Assert.Equal("Shape", vm.DragChoices[3].Title);
        Assert.True(vm.BcUsed);
        var g7 = vm.Result!;
        sheet.Choose(DownrangeViewModel.Shape);
        var r = vm.Result;
        Assert.NotNull(r);
        Assert.True(vm.HasResult);
        Assert.Equal(DragKind.Shape, r!.Shot.Kind);
        Assert.NotNull(r.Shot.Shape);
        Assert.False(vm.BcUsed);
        Assert.StartsWith(Loc.T("Downrange.BcShape"), vm.BcNote);
        Assert.Equal("", vm.Bc.Placeholder);
        Assert.Equal("", vm.ResultNote);
        // the curve is the kept shape's, for the shot's mass and the load's diameter
        var bullet = DragBullet.Of(sheet.Load!.Doc)!;
        var input = bullet.Kept(bullet.NoteIn(BulletLots.Open(sheet.Store).Data)!)!;
        Assert.Equal(input, r.Shot.Shape!.Input);
        Assert.Equal(r.Shot.MassKg, r.Shot.Shape.MassKg);
        Assert.Equal(bullet.DiameterM, r.Shot.Shape.DiameterM, 12);
        var direct = Downrange.Solve(r.Shot, Downrange.Ranges(r.Shot.Conditions)!)!;
        Assert.Equal(direct.Solution.Rows.Select(x => x.DropM), r.Solution.Rows.Select(x => x.DropM));
        // a different curve from the G7 BC's, but the same bullet: within reason of it
        Assert.Equal(g7.Solution.Rows.Count, r.Solution.Rows.Count);
        Assert.NotEqual(g7.Solution.Rows[^1].DropM, r.Solution.Rows[^1].DropM);
        Assert.InRange(r.Solution.Rows[^1].DropM / g7.Solution.Rows[^1].DropM, 0.7, 1.4);
        // a typed BC is kept but not used
        sheet.Choose(DownrangeViewModel.G7);
        vm.Bc.Text = "0.300";
        Assert.True(vm.Commit());
        sheet.Choose(DownrangeViewModel.Shape);
        Assert.Equal(0.3, sheet.Stored!.Bc, 9);
        Assert.Equal(direct.Solution.Rows.Select(x => x.DropM), vm.Result!.Solution.Rows.Select(x => x.DropM));
    }

    [Fact]
    public void Without_a_kept_shape_Shape_says_how_to_keep_one()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        sheet.Choose(DownrangeViewModel.Shape);
        Assert.Null(vm.Result);
        Assert.False(vm.HasResult);
        Assert.Empty(vm.Lines);
        Assert.Equal(Loc.T("Downrange.NoShape"), vm.ResultNote);
        Assert.Contains("Bullet drag from shape", vm.ResultNote);
        Assert.Contains("Keep these sizes", vm.ResultNote);
        Assert.False(vm.BcUsed);
        Assert.Null(vm.Sheet());
        Assert.True(vm.DragChoices[3].On);   // still listed and chosen
    }

    [Fact]
    public void A_kept_shape_the_bullet_cannot_have_says_so()
    {
        using var sheet = new Sheet(OpenCopy(), before: (store, load) => KeepShape(store, load!, noseM: 0.05));   // 50 mm: longer than the bullet
        sheet.Choose(DownrangeViewModel.Shape);
        Assert.Null(sheet.Vm.Result);
        Assert.Equal(Loc.T("Downrange.ShapeRefused"), sheet.Vm.ResultNote);
        Assert.Contains("Keep these sizes", sheet.Vm.ResultNote);
    }

    [Fact]
    public void A_shape_outside_the_fit_flies_with_the_sheets_caution()
    {
        // a blunt 4 mm nose: shorter than a caliber, so outside the method's fit
        using var sheet = new Sheet(OpenCopy(), before: (store, load) => KeepShape(store, load!, noseM: 0.004));
        sheet.Choose(DownrangeViewModel.Shape);
        Assert.NotNull(sheet.Vm.Result);
        Assert.Contains(Loc.T("BulletDrag.NoseOutside"), sheet.Vm.BcNote);
    }

    [Fact]
    public void The_choice_is_kept_and_reopens()
    {
        var store = new SideStore(TestHome.NewFolder("r94-keep"));
        string path;
        using (var sheet = new Sheet(OpenCopy(), store, (s, load) => KeepShape(s, load!)))
        {
            sheet.Choose(DownrangeViewModel.G7);
            sheet.Choose(DownrangeViewModel.Shape);
            Assert.Equal(DownrangeStore.Shape, sheet.Stored!.Drag);
            Assert.Equal("shape", DownrangeStore.Shape);
            Assert.Contains("\"shape\"", File.ReadAllText(store.PathOf(DownrangeStore.Name)));
            path = sheet.Load!.Path!;
            Assert.True(sheet.Vm.CanUndo);
            sheet.Vm.Undo();
            Assert.Equal(DownrangeStore.G7, sheet.Stored!.Drag);
            Assert.True(sheet.Vm.BcUsed);
            sheet.Vm.Redo();
            Assert.False(sheet.Vm.BcUsed);
            Assert.Equal(DownrangeStore.Shape, sheet.Stored!.Drag);
        }
        using (var again = new Sheet(LoadSession.Open(path), store))
        {
            Assert.True(again.Vm.DragChoices.Single(c => c.Id == DownrangeViewModel.Shape).On);
            Assert.Equal(DragKind.Shape, again.Vm.Result!.Shot.Kind);
            Assert.False(again.Vm.BcUsed);
        }
    }

    [Fact]
    public void Old_and_unknown_drag_values_read_as_before()
    {
        LoadDownrange R(string drag, string p) => new() { Load = new() { Path = p }, Drag = drag };
        var f = new DownrangeFile { Loads = [R("", "/a"), R("g1", "/b"), R("g7", "/c"), R("shape", "/d"), R("g9", "/e"), R("Shape", "/f")] };
        DownrangeStore.Tidy(f);
        Assert.Equal(["", "g1", "g7", "shape", "", ""], f.Loads.Select(l => l.Drag));
        var load = new LoadBc(0.5, 0.25);
        Assert.Equal((DragKind.G7, 0.25), DownrangeViewModel.DragOf(R("", "/a"), load));
        Assert.Equal((DragKind.G1, 0.5), DownrangeViewModel.DragOf(R("g1", "/a"), load));
        Assert.Equal((DragKind.G7, 0.25), DownrangeViewModel.DragOf(R("g7", "/a"), load));
        Assert.Equal((DragKind.Shape, 0.0), DownrangeViewModel.DragOf(R("shape", "/a"), load));
    }

    // Downrange on the load (6.5 CM 144 H4350, metric defaults) with G1/G7 drag, captured before the Shape choice: the zero angle,
    // then each row's range, drop, wind, velocity, time and energy. Auto is the G7 one (the load has both BCs).
    // [g1] G1 0.655 note=
    static readonly double[][] BaseG1 =
    [
        [0.0011135211392223417],
        [100,6.308087663331463E-10,0,787.4787294367588,0.1233961110532157,2893.196031961267],
        [200,-0.12025596235418315,0,742.4773373035007,0.2541781244210311,2571.974161924086],
        [300,-0.4186608477708118,0,698.955464761257,0.39299512877950915,2279.288012837981],
        [400,-0.9181118218132449,0,656.8706325955554,0.5405817814214818,2013.0746903986785],
        [500,-1.6452184383323363,0,616.2458503673604,0.697765095183065,1771.77354474302],
        [600,-2.6310109368147327,0,577.1617524179292,0.8654577229188375,1554.1584131264842],
        [700,-3.9117420104784753,0,539.724742430029,1.0446547430565232,1359.0794709926085],
        [800,-5.5297766003317825,0,504.10026929474776,1.2364159667415682,1185.5887123475147],
        [900,-7.534504547324126,0,470.4932738450106,1.4418274606109158,1032.7781359293144],
        [1000,-9.983165714808457,0,439.15198122285364,1.6619434036687446,899.7666455407089],
    ];
    // [g7] G7 0.336 note=
    static readonly double[][] BaseG7 =
    [
        [0.0011128959914136934],
        [100,6.295073004536356E-10,0,788.4350798955377,0.12331875846113219,2900.2275602556165],
        [200,-0.1198669843442359,0,744.217915535437,0.2538676604384788,2584.04717579212],
        [300,-0.4170406465700863,0,701.4331352144935,0.3922778214555462,2295.4759796545045],
        [400,-0.9138238902369826,0,660.1375190346866,0.5392411886795184,2033.1481717170007],
        [500,-1.6359921672527793,0,620.3137601176793,0.6955191903880561,1795.242111260999],
        [600,-2.613453970172973,0,581.8189129358706,0.8619838253348189,1579.340840776498],
        [700,-3.881168604371591,0,544.5097180520534,1.039661637234577,1383.28436208684],
        [800,-5.480352255158976,0,508.306553380956,1.2297598983678089,1205.4566990731882],
        [900,-7.460015399037334,0,473.1636481626341,1.433700602863786,1044.5348638973028],
        [1000,-9.878923492581773,0,439.11864723841023,1.6531433997475933,899.6300565221446],
    ];

    [Fact]
    public void Auto_G1_and_G7_fly_exactly_as_in_13_28()
    {
        using var sheet = new Sheet(OpenCopy(), before: (store, load) => KeepShape(store, load!));
        foreach (var (id, expected, kind) in new[] { (DownrangeViewModel.Auto, BaseG7, "G7"), (DownrangeViewModel.G1, BaseG1, "G1"), (DownrangeViewModel.G7, BaseG7, "G7") })
        {
            sheet.Choose(DownrangeViewModel.Shape);   // through Shape and back: nothing of it stays
            sheet.Choose(id);
            var r = sheet.Vm.Result!;
            Assert.Equal(kind, r.Shot.Kind.ToString());
            Assert.Null(r.Shot.Shape);
            Assert.True(sheet.Vm.BcUsed);
            Assert.Equal(expected[0][0], r.Solution.ZeroAngleRad);
            Assert.Equal(expected.Length - 1, r.Solution.Rows.Count);
            for (int i = 0; i < r.Solution.Rows.Count; i++)
            {
                var row = r.Solution.Rows[i];
                Assert.Equal(expected[i + 1], new[] { row.RangeM, row.DropM, row.WindM, row.Velocity, row.TimeOfFlight, row.EnergyJ });
            }
            Assert.Contains($"{kind} BC", sheet.Vm.Sheet()!.Conditions[0]);
        }
    }

    // ── the card ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_card_and_PDF_say_the_shape_curve_instead_of_a_BC()
    {
        using var sheet = new Sheet(OpenCopy(), before: (store, load) => KeepShape(store, load!));
        var vm = sheet.Vm;
        sheet.Choose(DownrangeViewModel.Shape);
        var card = vm.Sheet()!;
        string line = card.Conditions[0];
        Assert.Equal("Zero 100 m · sight height 38.1 mm · drag from the bullet's shape (MC DRAG) · bullet 9.331 g", line);
        Assert.DoesNotContain("BC", line);
        Assert.Equal(3, card.Conditions.Count);
        foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
        {
            var texts = DownrangePdf.PageTexts(card, paper);
            Assert.Contains(texts, t => t.Contains("MC DRAG"));
            Assert.DoesNotContain(texts, t => t.Contains("GRT"));
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(DownrangePdf.ToBytes(card, paper), 0, 4));
        }
    }

    [Fact]
    public async Task The_vertical_spread_runs_with_Shape()
    {
        using var sheet = new Sheet(OpenCopy(), before: (store, load) =>
        {
            KeepShape(store, load!);
            SpreadStore.Open(store).Change(f =>
            {
                var l = SpreadStore.For(f, LoadLinks.For(load!)!, () => 99);
                l.Charge = new() { On = true, Sd = 0.1 * 64.79891e-6 };
                l.Temperature = new() { On = true, Sd = 2 };
                l.Samples = 200;
                l.Seed = 99;
            }, out _);
        });
        var vm = sheet.Vm;
        sheet.Choose(DownrangeViewModel.Shape);
        Assert.True(vm.CanRunSpread, vm.SpreadSetup);
        await vm.RunSpread();
        Assert.True(vm.HasSpread, vm.SpreadNote);
        Assert.Equal(vm.Lines.Count, vm.SpreadLines.Count);
        // the same seed: the core numbers through the shape curve
        var rec = SpreadStore.LoadOf(SideStore.ReadOne(SpreadStore.Kind, sheet.Store.PathOf(SpreadStore.Name))!, LoadLinks.For(sheet.Load!)!)!;
        var mc = MonteCarlo.Run(sheet.Load!.Doc.Snapshot(), sheet.Load.Settings, SpreadStore.ToCore(rec), new McOptions(rec.Samples, rec.Seed, null), null, TestContext.Current.CancellationToken);
        var rows = Downrange.Spread(vm.Result!, Downrange.RanVelocities(mc), TestContext.Current.CancellationToken);
        Assert.Equal(DownrangeViewModel.F(UnitCatalog.Millimetre.FromBase(rows[^1].SdM), 1), vm.SpreadLines[^1].Sd);
        Assert.Equal(vm.SpreadLines.Count, vm.Sheet()!.SpreadRows.Count);
        // back to G7: a different flight, so the spread goes
        sheet.Choose(DownrangeViewModel.G7);
        Assert.False(vm.HasSpread);
    }

    // ── the words ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Every_language_has_the_new_words()
    {
        string[] keys = ["Downrange.DragShape", "Downrange.BcShape", "Downrange.NoShape", "Downrange.ShapeRefused", "Downrange.CondShotShape", "BulletDrag.DownrangeHint"];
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
                if (!english) Assert.NotEqual(en.GetProperty(k).GetString(), t);
            }
            Assert.Contains("{2}", d.GetProperty("Downrange.CondShotShape").GetString());
            Assert.DoesNotContain("{3}", d.GetProperty("Downrange.CondShotShape").GetString());
            Assert.Contains("MC DRAG", d.GetProperty("Downrange.CondShotShape").GetString());
        }
    }
}
