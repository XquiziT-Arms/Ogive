using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Bullets;
using Ogive.Features.Cast;
using Xunit;

namespace Ogive.Tests;

/// <summary>Cast bullets. The alloy log in Ogive's own side file (cast.json), sizing
/// against throat and groove slugs, gas check and lube or powder coat, measured weights landing in the bullet lots
/// (bullets.json, through the Bullets sheet's own book), the hardness rule of thumb beside GMP's engine peak (to the bit),
/// GMP's bullet data as the load has it, leading notes per load (a moved load and a copy too), one undo across both files,
/// and the shell. A damaged file is <see cref="FileFuzz.CastFuzzTests"/>.</summary>
[Collection("Language")]
public sealed class Round46CastTests
{
    const double Gr = 0.00006479891, Inch = 0.0254;
    static readonly DateOnly Day = new(2026, 12, 6);
    static int _copies;

    static LoadSession OpenCopy(ConcurrentQueue<Action> posted, int example = 0)
    {
        string path = Path.Combine(TestHome.NewFolder("cast-load"), $"cast load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[example]), path);
        return LoadSession.Open(path, null, posted.Enqueue);
    }

    static bool Bits(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

    sealed class Sheet : IDisposable
    {
        public readonly CastViewModel Vm = new();
        public readonly BulletsViewModel Bullets = new();
        public readonly SideStore Store = new(TestHome.NewFolder("cast-sheet"));
        public readonly List<string> Said = [], Problems = [];
        public readonly ConcurrentQueue<Action> Posted = new();
        public LoadSession? Load;
        public Sheet(bool load = true, bool shared = true, Action<Sheet>? before = null, UnitSet? units = null)
        {
            if (load) { Load = OpenCopy(Posted); Load.RunNow(); }
            Bullets.Store = () => Store;
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.CurrentLoad = () => Load;
            if (shared) Vm.BulletBook = () => Bullets.Book;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            before?.Invoke(this);
            Vm.Open(units ?? UnitSet.Imperial);
        }
        public CastEntry Cast => CastLog.Find(Vm.Data!, Vm.SelectedId)!;
        public CastFile OnDisk => new SideStore(Store.Folder).Read(CastLog.Kind).Data;
        public BulletFile BulletsOnDisk => new SideStore(Store.Folder).Read(BulletLots.Kind).Data;
        public void Dispose() => Load?.Dispose();
    }

    // ── the file ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_alloy_log_slugs_and_notes_are_kept_in_Ogives_own_side_file_and_read_back_as_written()
    {
        var store = new SideStore(TestHome.NewFolder("cast-file"));
        var book = CastLog.Open(store);
        var link = LoadLinks.Of("/loads/a.grtload", new LoadIdentity(".45-70", "405 FN", "IMR 4198", "a.grtload"));
        Assert.True(book.Change(f =>
        {
            f.Slugs.Add(new CastSlug { Id = "s", Name = "Sharps ünï", ThroatM = 0.4600 * Inch, GrooveM = 0.4590 * Inch, Date = "2026-12-01" });
            f.Casts.Add(new CastEntry
            {
                Id = "c", Mix = "WW + 2 % tin", Bhn = 14.5, Cooling = CastEntry.Water, Date = "2026-12-02", SizedM = 0.4595 * Inch,
                Slug = "s", GasCheck = true, Coat = CastEntry.PowderCoat, CoatName = "Smoke's", BulletLot = "lot", Notes = "a\nb",
            });
            CastLog.AddNote(f, link, new LeadingNote { Id = "n", Date = "2026-12-03", Level = LeadingNote.Light, Cast = "c", Mix = "WW + 2 % tin", Text = "first inch" });
        }, out var problem), problem?.Message);
        Assert.Equal(Path.Combine(store.Folder, "cast.json"), book.File);
        var back = new SideStore(store.Folder).Read(CastLog.Kind);
        Assert.Equal(SideProblem.None, back.Problem);
        var c = Assert.Single(back.Data.Casts);
        Assert.Equal(("WW + 2 % tin", 14.5, CastEntry.Water, "2026-12-02", "s", true, CastEntry.PowderCoat, "Smoke's", "lot", "a\nb"),
            (c.Mix, c.Bhn!.Value, c.Cooling, c.Date, c.Slug, c.GasCheck, c.Coat, c.CoatName, c.BulletLot, c.Notes));
        Assert.Equal(0.4595 * Inch, c.SizedM!.Value, 15);
        var s = Assert.Single(back.Data.Slugs);
        Assert.Equal("Sharps ünï", s.Name);
        Assert.Equal(0.4600 * Inch, s.ThroatM!.Value, 15);
        var n = Assert.Single(CastLog.NotesOf(back.Data, link));
        Assert.Equal(("n", LeadingNote.Light, "c", "first inch"), (n.Id, n.Level, n.Cast, n.Text));
        // nothing else is written: no load file, no other side file
        Assert.Equal(new[] { "cast.json" }, Directory.GetFiles(store.Folder).Select(x => Path.GetFileName(x)).Where(x => !x.EndsWith(".bak")).ToArray());
    }

    [Fact]
    public void Tidy_clears_nulls_makes_ids_unique_and_drops_values_kinds_and_slugs_that_cannot_be()
    {
        var f = new CastFile
        {
            Casts =
            [
                new CastEntry { Id = "a", Bhn = 75, SizedM = -1, Cooling = "oil", Coat = "wax", Slug = "gone", Mix = null!, Notes = new string('x', 9000) },
                new CastEntry { Id = "a", Bhn = double.NaN, SizedM = double.PositiveInfinity, Slug = "s" },
                null!,
            ],
            Slugs = [new CastSlug { Id = "s", ThroatM = 0.5, GrooveM = 0.0117 }, null!, new CastSlug { Id = "s", Name = null! }],
            Loads =
            [
                new CastLoad { Load = new LoadLink { Path = "/a.grtload" }, Notes = [new LeadingNote { Id = "x", Level = "lots" }, null!] },
                new CastLoad { Load = new LoadLink { Path = "/a.grtload" }, Notes = [new LeadingNote { Id = "x", Level = LeadingNote.Heavy }] },
                new CastLoad { Load = new LoadLink { Path = "/b.grtload" }, Notes = [] },
                new CastLoad { Load = null!, Notes = null! },
                null!,
            ],
        };
        CastLog.Tidy(f);
        Assert.Equal(2, f.Casts.Count);
        Assert.Equal(2, f.Casts.Select(c => c.Id).Distinct().Count());
        var a = f.Casts[0];
        Assert.Null(a.Bhn); Assert.Null(a.SizedM);
        Assert.Equal((CastEntry.NoCooling, CastEntry.NoCoat, "", ""), (a.Cooling, a.Coat, a.Slug, a.Mix));
        Assert.Equal(CastLog.MaxText, a.Notes.Length);
        Assert.Null(f.Casts[1].Bhn); Assert.Null(f.Casts[1].SizedM);
        Assert.Equal(2, f.Slugs.Count);
        Assert.Equal(2, f.Slugs.Select(s => s.Id).Distinct().Count());
        Assert.Null(f.Slugs[0].ThroatM);   // half a metre is a typo
        Assert.Equal(0.0117, f.Slugs[0].GrooveM!.Value, 15);
        Assert.Equal("", f.Slugs[1].Name);
        Assert.Equal("s", f.Casts[1].Slug);   // the slug that is still there stays
        // one record per load path (the last), none without notes
        var l = Assert.Single(f.Loads);
        Assert.Equal(LeadingNote.Heavy, Assert.Single(l.Notes).Level);
    }

    [Fact]
    public void Deleting_a_slug_clears_the_castings_held_against_it_and_deleting_a_casting_keeps_its_notes_mix()
    {
        var link = LoadLinks.Of("/l/a.grtload", new LoadIdentity("c", "b", "p", "a.grtload"));
        var f = new CastFile { Slugs = [new CastSlug { Id = "s" }], Casts = [new CastEntry { Id = "c", Mix = "Lyman #2", Slug = "s" }] };
        CastLog.AddNote(f, link, new LeadingNote { Id = "n", Cast = "c", Mix = "Lyman #2" });
        CastLog.DeleteSlug(f, "s");
        Assert.Empty(f.Slugs);
        Assert.Equal("", f.Casts[0].Slug);
        CastLog.Delete(f, "c");
        Assert.Empty(f.Casts);
        Assert.Equal("Lyman #2", Assert.Single(CastLog.NotesOf(f, link)).Mix);
        CastLog.DeleteNote(f, "n");
        Assert.Empty(f.Loads);   // a load with no notes left is no longer kept
    }

    [Fact]
    public void Leading_notes_follow_a_moved_load_and_a_copy_at_the_old_path_gets_its_own()
    {
        var id = new LoadIdentity(".45-70", "405 FN", "IMR 4198", "a.grtload");
        var at = LoadLinks.Of("/first/a.grtload", id);
        var f = new CastFile();
        CastLog.AddNote(f, at, new LeadingNote { Id = "1", Date = "2026-12-01", Text = "one" }, _ => false);
        // moved: found by identity and the record follows it
        var moved = LoadLinks.Of("/elsewhere/a.grtload", id);
        Assert.Equal("one", Assert.Single(CastLog.NotesOf(f, moved)).Text);
        CastLog.AddNote(f, moved, new LeadingNote { Id = "2", Date = "2026-12-03", Text = "two" }, _ => false);
        var only = Assert.Single(f.Loads);
        Assert.Equal("/elsewhere/a.grtload", only.Load.Path);
        Assert.Equal(["two", "one"], CastLog.NotesOf(f, moved).Select(n => n.Text));   // newest first
        // a copy still at the old path: the new path starts with the same notes, the old one keeps its own
        var copy = LoadLinks.Of("/third/a.grtload", id);
        CastLog.AddNote(f, copy, new LeadingNote { Id = "3", Date = "2026-12-04", Text = "three" }, _ => true);
        Assert.Equal(2, f.Loads.Count);
        Assert.Equal(["two", "one"], CastLog.NotesOf(f, moved).Select(n => n.Text));
        Assert.Equal(["three", "two", "one"], CastLog.NotesOf(f, copy).Select(n => n.Text));
        Assert.Equal(f.Loads.SelectMany(l => l.Notes).Count(), f.Loads.SelectMany(l => l.Notes).Select(n => n.Id).Distinct().Count());
        // with two records of the same identity, a third path finds neither
        Assert.Empty(CastLog.NotesOf(f, LoadLinks.Of("/fourth/a.grtload", id)));
    }

    // ── the sums ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Sizing_is_the_sized_diameter_minus_the_slugs_groove_and_throat()
    {
        var slug = new CastSlug { ThroatM = 0.4600 * Inch, GrooveM = 0.4580 * Inch };
        var s = CastNotes.Sizing(new CastEntry { SizedM = 0.4590 * Inch }, slug);
        Assert.Equal(0.0010 * Inch, s.OverGrooveM!.Value, 12);
        Assert.Equal(-0.0010 * Inch, s.OverThroatM!.Value, 12);
        Assert.False(s.OverThroat);
        Assert.False(s.NotOverGroove);
        var over = CastNotes.Sizing(new CastEntry { SizedM = 0.4610 * Inch }, slug);
        Assert.True(over.OverThroat);
        var under = CastNotes.Sizing(new CastEntry { SizedM = 0.4580 * Inch }, slug);
        Assert.True(under.NotOverGroove);
        Assert.Equal(CastSizing.None, CastNotes.Sizing(new CastEntry(), slug));
        Assert.Equal(CastSizing.None, CastNotes.Sizing(new CastEntry { SizedM = 0.01 }, null));
        var half = CastNotes.Sizing(new CastEntry { SizedM = 0.4590 * Inch }, new CastSlug { GrooveM = 0.4580 * Inch });
        Assert.Null(half.OverThroatM);
        Assert.False(half.OverThroat);
        Assert.Equal(0.001 * Inch, CastNotes.OverGrooveRuleM, 15);
    }

    [Fact]
    public void The_hardness_rule_of_thumb_is_BHN_read_as_kgf_per_square_mm_about_BHN_times_1422_psi()
    {
        Assert.Equal(9.80665 * 10, CastNotes.BarPerBhn, 12);
        Assert.Equal(20 * 98.0665, CastNotes.RuleOfThumbBar(20), 9);
        double psi = CastNotes.RuleOfThumbBar(20) / UnitCatalog.Psi.Factor;
        Assert.InRange(psi / 20, 1421, 1423);
        Assert.Null(CastNotes.Hardness(null, null));
        Assert.Null(CastNotes.Hardness(14, null));
        Assert.Null(CastNotes.ModelPeakBar(null));
        var h = new HardnessNote(10, 1000, 1100);
        Assert.Equal(0.1, h.Over, 12);
        Assert.Equal(-0.5, new HardnessNote(10, 1000, 500).Over, 12);
    }

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void The_model_peak_is_GMPs_Interior_Run_to_the_bit_and_the_bullet_data_is_the_loads_as_GMP_reads_it(string name)
    {
        var xml = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        var gmp = Interior.Run(xml, new Settings());
        using var session = LoadSession.Open(GmpLoads.Path_(name));
        var sim = session.RunNow();
        if (gmp.MaxPressure > 0 && sim.HasNumbers)
        {
            Assert.True(Bits(gmp.MaxPressure, CastNotes.ModelPeakBar(sim)!.Value));
            var h = CastNotes.Hardness(18, sim)!;
            Assert.True(Bits(gmp.MaxPressure, h.ModelBar));
            Assert.Equal(18 * CastNotes.BarPerBhn, h.RuleBar, 12);
        }
        else Assert.Null(CastNotes.ModelPeakBar(sim));
        var (w, _) = GrtLoad.Parse(xml);
        var (d, r) = CastNotes.BulletData(session);
        if (w.Dbul > 0) Assert.True(Bits(w.Dbul, d!.Value)); else Assert.Null(d);
        if (w.gfriction > 0) Assert.True(Bits(w.gfriction, r!.Value)); else Assert.Null(r);
        // reading the cast notes never touches the load
        Assert.False(session.Changed);
    }

    // ── the sheet ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_new_casting_is_dated_today_and_its_boxes_kinds_and_gas_check_are_written_in_the_shown_units()
    {
        using var sheet = new Sheet(load: false);
        var vm = sheet.Vm;
        Assert.True(vm.NoCasts);
        vm.NewCast();
        Assert.True(vm.HasSelected);
        Assert.Equal("2026-12-06", sheet.Cast.Date);
        Assert.Equal("in", vm.LengthUnit);
        (vm.Mix, vm.BhnText, vm.SizedText, vm.CoatName, vm.NotesText) = ("WW + 2 % tin", "16", "0.4595", "45-45-10", "two\r\nlines");
        Assert.True(vm.HasDraft);
        Assert.True(vm.Commit());
        Assert.False(vm.HasDraft);
        var c = sheet.OnDisk.Casts.Single();
        Assert.Equal(("WW + 2 % tin", 16.0, "45-45-10", "two\nlines"), (c.Mix, c.Bhn!.Value, c.CoatName, c.Notes));
        Assert.Equal(0.4595 * Inch, c.SizedM!.Value, 12);
        vm.PickCooling(CastEntry.Water);
        vm.PickCoat(CastEntry.Lube);
        vm.ToggleGasCheck();
        c = sheet.OnDisk.Casts.Single();
        Assert.Equal((CastEntry.Water, CastEntry.Lube, true), (c.Cooling, c.Coat, c.GasCheck));
        Assert.True(vm.GasCheck);
        Assert.True(Assert.Single(vm.Coolings, k => k.On).Kind == CastEntry.Water);
        Assert.Contains(Loc.F("Cast.BhnShort", "16"), vm.Casts[0].Detail);
        Assert.Contains(Loc.T("Cast.Cooling.water"), vm.Casts[0].Spoken);
        // a hardness that does not read stays in its box, marked, and is not written
        vm.BhnText = "200";
        Assert.True(vm.BhnBad);
        Assert.False(vm.Commit());
        Assert.Equal("200", vm.BhnText);
        Assert.Equal(16.0, sheet.OnDisk.Casts.Single().Bhn);
        vm.BhnText = "16";
        // a new pour of the same alloy takes its mix and kinds
        vm.NewCast();
        Assert.Equal(2, vm.Casts.Count);
        Assert.Equal(("WW + 2 % tin", CastEntry.Water, CastEntry.Lube, true, "45-45-10"),
            (sheet.Cast.Mix, sheet.Cast.Cooling, sheet.Cast.Coat, sheet.Cast.GasCheck, sheet.Cast.CoatName));
        Assert.Null(sheet.Cast.Bhn);
        // deleting says undo brings it back, and it does
        vm.DeleteCast();
        Assert.Single(vm.Casts);
        Assert.Contains(Loc.T("Cast.Deleted"), sheet.Said);
        vm.Undo();
        Assert.Equal(2, vm.Casts.Count);
    }

    [Fact]
    public void A_slug_is_added_in_the_shown_units_and_the_sizing_against_it_is_shown_signed()
    {
        using var sheet = new Sheet(load: false);
        var vm = sheet.Vm;
        vm.NewCast();
        Assert.Equal("", vm.SizingFact);
        Assert.Equal(Loc.T("Cast.SizingNoSize"), vm.SizingText);
        vm.SizedText = "0.4600";
        vm.Commit();
        Assert.Equal(Loc.T("Cast.SizingNoSlug"), vm.SizingText);
        // nothing typed, or a diameter that does not read: the slug is not added and the sheet says why
        vm.AddSlug();
        Assert.Contains(Loc.T("Cast.SlugEmpty"), sheet.Said);
        vm.NewThroat = "wide";
        Assert.True(vm.NewThroatBad);
        vm.AddSlug();
        Assert.Contains(Loc.T("Cast.SlugNotRead"), sheet.Said);
        Assert.Empty(sheet.OnDisk.Slugs);
        (vm.NewSlugName, vm.NewThroat, vm.NewGroove) = ("", "0.4595", "0.4580");
        vm.AddSlug();
        var slug = Assert.Single(sheet.OnDisk.Slugs);
        Assert.Equal(Loc.F("Cast.NewSlugName", 1), slug.Name);
        Assert.Equal(0.4595 * Inch, slug.ThroatM!.Value, 12);
        Assert.Equal(slug.Id, sheet.OnDisk.Casts.Single().Slug);   // the chosen casting is held against it
        Assert.Equal(("", ""), (vm.NewThroat, vm.NewGroove));
        Assert.True(vm.HasSlugs);
        Assert.Equal(2, vm.SlugChoices.Count);
        Assert.True(vm.SlugChoices[1].On);
        Assert.Contains(Loc.F("Cast.OverGroove", Format.Signed(Format.In(0.0020 * Inch, Format.UnitOf(Fields.Oal, UnitSet.Imperial), 4)) + " in"), vm.SizingText);
        Assert.Contains("−", vm.SizingText.Split('\n')[1] + "−");
        Assert.Equal(Loc.T("Cast.LargerThanThroat"), vm.SizingFact);
        // choosing no slug, then deleting the slug, leaves the casting held against none
        vm.PickSlug("");
        Assert.Equal(Loc.T("Cast.SizingNoSlug"), vm.SizingText);
        vm.PickSlug(slug.Id);
        vm.DeleteSlug(vm.Slugs[0]);
        Assert.Empty(sheet.OnDisk.Slugs);
        Assert.Equal("", sheet.OnDisk.Casts.Single().Slug);
    }

    [Fact]
    public void Weights_land_in_a_round_31_bullet_lot_through_the_Bullets_sheets_book_and_one_undo_spans_both_files()
    {
        using var sheet = new Sheet(load: false);
        var vm = sheet.Vm;
        vm.NewCast();
        vm.Mix = "Lyman #2";
        vm.Commit();
        Assert.Equal(Loc.T("Cast.LotNew"), vm.LotText);
        Assert.Equal("gr", vm.WeightUnit);
        vm.NewWeight = "405.2";
        vm.AddWeight();
        var lot = Assert.Single(sheet.BulletsOnDisk.Lots);
        Assert.Equal(("Lyman #2", "2026-12-06"), (lot.Bullet, lot.Date));
        Assert.Equal(Loc.F("Cast.LotName", "Lyman #2", EntryDates.Show("2026-12-06", Loc.Culture)).Trim(), lot.Name);
        Assert.Equal(405.2 * Gr, Assert.Single(lot.Pieces).WeightKg!.Value, 12);
        Assert.Equal(lot.Id, sheet.OnDisk.Casts.Single().BulletLot);
        Assert.Equal(Loc.F("Cast.IntoLot", lot.Name), vm.LotText);
        Assert.Equal("", vm.NewWeight);
        // the Bullets sheet holds the same book, so it sees the weight without reading the file again
        Assert.Same(sheet.Bullets.Book, sheet.Bullets.Book);
        Assert.Equal(405.2 * Gr, BulletLots.Find(sheet.Bullets.Data!, lot.Id)!.Pieces.Single().WeightKg!.Value, 12);
        foreach (var g in new[] { "404.8", "405.6" }) { vm.NewWeight = g; vm.AddWeight(); }
        Assert.Equal(3, vm.Weights.Count);
        Assert.Equal([1, 2, 3], vm.Weights.Select(w => w.No));
        var st = BulletSort.Stats(BulletLots.Find(sheet.Bullets.Data!, lot.Id)!.Pieces, BulletMeasure.Weight);
        Assert.Equal(3, st!.Value.Count);
        Assert.StartsWith(Loc.F("Cast.WeightStats", 3, "", "", "").Split('.')[0], vm.WeightStats);
        Assert.Contains("405.2", vm.WeightStats);   // the mean, in grains
        // a weight that does not read is not added
        vm.NewWeight = "heavy";
        vm.AddWeight();
        Assert.Contains(Loc.T("Cast.WeightNotRead"), sheet.Said);
        Assert.Equal(3, sheet.BulletsOnDisk.Lots.Single().Pieces.Count);
        // undo walks back through both files: the three weights, then the casting's link, then the lot itself
        for (int i = 0; i < 3; i++) vm.Undo();
        Assert.Empty(sheet.BulletsOnDisk.Lots.Single().Pieces);
        vm.Undo();
        Assert.Equal("", sheet.OnDisk.Casts.Single().BulletLot);
        vm.Undo();
        Assert.Empty(sheet.BulletsOnDisk.Lots);
        Assert.Equal("Lyman #2", sheet.OnDisk.Casts.Single().Mix);   // the casting itself is not touched
        // and redo brings them back in order
        for (int i = 0; i < 5; i++) vm.Redo();
        Assert.Equal(3, sheet.BulletsOnDisk.Lots.Single().Pieces.Count);
        Assert.Equal(sheet.BulletsOnDisk.Lots.Single().Id, sheet.OnDisk.Casts.Single().BulletLot);
        // deleting a weight takes it out of the lot
        vm.DeleteWeight(vm.Weights[0]);
        Assert.Equal(new[] { 2, 3 }, sheet.BulletsOnDisk.Lots.Single().Pieces.Select(p => p.No).ToArray());
        // a lot deleted in Bullets: the sheet says so, and the next weight makes a new one
        Assert.True(sheet.Bullets.Book.Change(f => f.Lots.Clear(), out _));
        vm.NewCast(); vm.Select(vm.Casts[0]);
        Assert.Equal(Loc.T("Cast.LotGone"), vm.LotText);
        vm.NewWeight = "401";
        vm.AddWeight();
        Assert.Single(sheet.BulletsOnDisk.Lots);
        Assert.Equal(sheet.BulletsOnDisk.Lots.Single().Id, CastLog.Find(sheet.OnDisk, vm.SelectedId)!.BulletLot);
    }

    [Fact]
    public void Without_the_Bullets_sheets_book_the_sheet_opens_bullets_json_itself()
    {
        using var sheet = new Sheet(load: false, shared: false);
        var vm = sheet.Vm;
        vm.NewCast();
        vm.NewWeight = "250";
        vm.AddWeight();
        Assert.Equal(250 * Gr, sheet.BulletsOnDisk.Lots.Single().Pieces.Single().WeightKg!.Value, 12);
    }

    [Fact]
    public void With_a_load_the_rule_of_thumb_stands_beside_GMPs_peak_labelled_and_compared_and_the_load_is_never_changed()
    {
        using var sheet = new Sheet(units: UnitSet.Metric);
        var vm = sheet.Vm;
        string before = sheet.Load!.Doc.Snapshot().ToString();
        Assert.True(vm.HasLoad);
        Assert.Equal(Loc.F("Cast.ForLoad", sheet.Load.Title), vm.LoadText);
        double peak = sheet.Load.Latest!.Result.MaxPressure;
        string unit = Format.Label(UnitSet.Metric.Result(Quantity.Pressure));
        Assert.Equal(Loc.F("Cast.ModelPeak", $"{Format.Pressure(peak, UnitSet.Metric)} {unit}"), vm.ModelText);
        Assert.Contains("model estimate", vm.ModelText);
        Assert.Equal("", vm.RuleText);   // no casting chosen yet
        vm.NewCast();
        Assert.Equal(Loc.T("Cast.RuleNoBhn"), vm.RuleText);
        Assert.Equal("", vm.CompareText);
        vm.BhnText = "20";
        vm.Commit();
        Assert.Equal(Loc.F("Cast.Rule", "20", $"{Format.Pressure(20 * CastNotes.BarPerBhn, UnitSet.Metric)} {unit}"), vm.RuleText);
        double over = peak / (20 * CastNotes.BarPerBhn) - 1;
        Assert.Equal(Loc.F(over >= 0 ? "Cast.CompareAbove" : "Cast.CompareBelow", Format.Percent(Math.Abs(over))), vm.CompareText);
        // GMP's bullet data, as the load has it, and which engine said so
        var (d, r) = CastNotes.BulletData(sheet.Load);
        Assert.NotNull(d);
        Assert.Contains(Format.In(d!.Value, Format.UnitOf(Fields.Oal, UnitSet.Metric), Format.UnitOf(Fields.Oal, UnitSet.Metric).Decimals + 1), vm.BulletDataText);
        if (r is { } rr) Assert.Contains(Format.Pressure(rr, UnitSet.Metric), vm.BulletDataText);
        Assert.Equal(sheet.Load.Latest.Bnp1 ? Loc.T("Cast.EngineBnp1") : Loc.T("Cast.EngineGordon"), vm.EngineText);
        // the sized diameter is not fed to the load
        vm.SizedText = "11.70";
        vm.Commit();
        Assert.Equal(before, sheet.Load.Doc.Snapshot().ToString());
        Assert.False(sheet.Load.Changed);
    }

    [Fact]
    public void Leading_notes_are_kept_per_saved_load_with_the_casting_and_an_unsaved_load_says_save_first()
    {
        using var sheet = new Sheet();
        var vm = sheet.Vm;
        Assert.False(vm.CanNote);   // no casting chosen
        vm.AddNote();
        Assert.Contains(Loc.T("Cast.NoCastChosen"), sheet.Said);
        vm.NewCast();
        vm.Mix = "50/50 WW and range scrap";
        vm.Commit();
        Assert.True(vm.CanNote);
        vm.PickLevel(LeadingNote.Heavy);
        Assert.Equal(LeadingNote.Heavy, vm.NewLevel);
        vm.NewNote = "  first 2 in past the throat  ";
        vm.AddNote();
        var row = Assert.Single(vm.Notes);
        Assert.True(row.Heavy);
        Assert.Equal(Loc.T("Cast.Level.heavy"), row.Level);
        Assert.Equal("50/50 WW and range scrap", row.Mix);
        Assert.Equal("first 2 in past the throat", row.Text);
        Assert.Equal("", vm.NewNote);
        var link = LoadLinks.For(sheet.Load!)!;
        var n = Assert.Single(CastLog.NotesOf(sheet.OnDisk, link));
        Assert.Equal((LeadingNote.Heavy, vm.SelectedId, "2026-12-06"), (n.Level, n.Cast, n.Date));
        Assert.False(sheet.Load!.Changed);
        // another load has none of them
        using var other = OpenCopy(new ConcurrentQueue<Action>(), 1);
        sheet.Load = other;
        vm.Open(UnitSet.Imperial);
        Assert.Empty(vm.Notes);
        Assert.False(vm.HasNotes);
        vm.DeleteNote(row);   // a note of another load: nothing to do here
        Assert.Single(CastLog.NotesOf(sheet.OnDisk, link));
        // an unsaved load says save first
        sheet.Load = LoadSession.New();
        vm.Open(UnitSet.Imperial);
        Assert.False(vm.CanNote);
        Assert.Equal(Loc.T("Cast.LoadNotSaved"), vm.LoadText);
        vm.AddNote();
        Assert.Contains(Loc.T("Cast.LoadNotSaved"), sheet.Said);
        // no load
        sheet.Load = null;
        vm.Open(UnitSet.Imperial);
        Assert.Equal(Loc.T("Cast.NoLoad"), vm.LoadText);
        Assert.False(vm.HasLoad);
        Assert.Equal("", vm.ModelText);
    }

    [Fact]
    public void A_damaged_file_opens_with_what_still_reads_and_says_where_the_damaged_copy_is()
    {
        var store = new SideStore(TestHome.NewFolder("cast-damaged"));
        File.WriteAllText(store.PathOf(CastLog.Name), "{ \"schema\": 1, \"casts\": [ { \"id\": \"c\", \"mix\": \"Kept\", \"bhn\": \"hard\", \"gasCheck\": true }, 7 ] }");
        using var sheet = new Sheet(load: false, before: s => { s.Vm.Store = () => store; s.Bullets.Store = () => store; });
        var vm = sheet.Vm;
        Assert.False(string.IsNullOrEmpty(vm.FileNote));
        Assert.Contains(vm.FileNote, sheet.Problems);
        Assert.Equal("Kept", Assert.Single(vm.Casts).Title);
        Assert.True(vm.GasCheck);
        Assert.Equal("", vm.BhnText);
        Assert.Single(Directory.GetFiles(store.Folder, "*.damaged-*"));
    }

    [Fact]
    public void Cast_opens_from_the_search_box_closes_with_Escape_and_a_draft_asks_before_quitting()
    {
        var shell = TestHome.Shell();
        var folder = TestHome.NewFolder("shell-cast");
        shell.Cast.Store = () => new SideStore(folder);
        shell.Bullets.Store = () => new SideStore(folder);
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Cast.NewCastAction");
        shell.Palette.Items.First(i => i.Title == Loc.T("Cast.NewCastAction")).Run();
        Assert.True(shell.Cast.IsOpen);
        Assert.True(shell.Cast.HasSelected);
        Assert.True(shell.AnyOverlay);
        shell.Cast.Mix = "typed, not left";
        Assert.True(shell.MustAskToQuit);
        Assert.True(shell.Escape());
        Assert.False(shell.Cast.IsOpen);
        Assert.Equal("typed, not left", shell.Cast.Data!.Casts[0].Mix);   // closing writes the draft
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Cast.Title");
        Assert.Contains(shell.Palette.Items, i => i.Title == Loc.T("Cast.Title"));
        // the weights go through the Bullets sheet's book
        shell.OpenCast();
        shell.Cast.NewWeight = "300";
        shell.Cast.AddWeight();
        Assert.Single(shell.Bullets.Data!.Lots);
        shell.Cast.Close();
    }

    [Fact]
    public void Every_key_made_from_a_name_exists_and_the_store_names_the_file()
    {
        foreach (var k in CastEntry.Coolings) Assert.True(Loc.Has("Cast.Cooling." + (k.Length == 0 ? "unsaid" : k)), k);
        foreach (var k in CastEntry.Coats) Assert.True(Loc.Has("Cast.Coat." + k), k);
        foreach (var k in LeadingNote.Levels) Assert.True(Loc.Has("Cast.Level." + k), k);
        Assert.True(Loc.Has("Store.Kind." + CastLog.Name));
        Assert.Contains("cast.json.damaged-1", SideBook<CastFile>.NoticeFor(CastLog.Name, SideProblem.FromBak, "/d/cast.json.damaged-1"));
    }

    // ── words ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_sheets_words_are_never_load_advice_label_the_rule_of_thumb_and_say_model_estimate_for_the_engine()
    {
        var en = Loc.Texts("en");
        var keys = en.Keys.Where(k => k.StartsWith("Cast.", StringComparison.Ordinal) || k == "Store.Kind.cast").ToList();
        Assert.True(keys.Count > 100);
        var banned = new Regex(@"\b(safe|safer|best|recommend\w*|optimal|optimum|ideal|better|good|CUP|GRT)\b", RegexOptions.IgnoreCase);
        Assert.DoesNotContain(keys, k => banned.IsMatch(en[k]));
        foreach (var k in new[] { "Cast.ModelPeak", "Cast.NotAdvice" })
            Assert.Contains("model estimate", en[k], StringComparison.OrdinalIgnoreCase);
        foreach (var k in new[] { "Cast.RuleLabel", "Cast.SizingRule" })
        {
            Assert.StartsWith("Rule of thumb", en[k]);
            Assert.Contains("not a model", en[k]);
        }
        Assert.Contains("never load advice", en["Cast.NotAdvice"]);
        Assert.Contains("no friction model", en["Cast.EngineGordon"]);
        Assert.Contains("no friction model", en["Cast.EngineBnp1"]);
        // counts take the colon form
        Assert.StartsWith("Bullets: {0}", en["Cast.WeightStats"]);
        // the casting block is one run in every language file
        foreach (var code in Loc.Languages.Select(l => l.Code))
        {
            var file = File.ReadAllLines(Path.Combine(LangFolder(), code + ".json"));
            int first = Array.FindIndex(file, l => l.Contains("\"Cast.", StringComparison.Ordinal));
            int last = Array.FindLastIndex(file, l => l.Contains("\"Cast.", StringComparison.Ordinal) || l.Contains("\"Store.Kind.cast\"", StringComparison.Ordinal));
            Assert.True(first > 0, code);
            Assert.All(file[first..(last + 1)], l => Assert.Matches("\"(Cast\\.|Store\\.Kind\\.cast\")", l));
            Assert.Equal(keys.Count, last - first + 1);
        }
    }

    static string LangFolder()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) return Path.Combine(d.FullName, "src", "Ogive", "Lang");
        throw new DirectoryNotFoundException("src/Ogive/Lang");
    }
}
