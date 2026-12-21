using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Bullets;
using Ogive.Features.Cast;
using Ogive.Features.DbChange;
using Ogive.Features.Equipment;
using Ogive.Features.Handguns;
using Ogive.Features.Lessons;
using Ogive.Features.Paper;
using Ogive.Features.RangeHands;
using Ogive.Features.SecondOpinion;
using Ogive.Features.Traces;
using Xunit;
using Changes = Ogive.Core.DbChange;
using EquipStore = Ogive.Core.Store.Equipment;

namespace Ogive.Tests;

/// <summary>Data area: the caps that were dropped or unreachable (A2, A3), the writes that were lost or left
/// half done (A4, A5, A6), GMP's own grain (A7), the database-change choices (B1, B3) and the shown numbers (W-02 to W-04).</summary>
[Collection("Language")]
public class Round76DataTests
{
    static readonly DateOnly Day = new(2026, 12, 6);
    static int _copies;

    static string CopyOf(int example, string folder)
    {
        string path = Path.Combine(TestHome.NewFolder(folder), $"r76 load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[example]), path);
        return path;
    }

    // ── A2: the scale's check past its cap ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void A2_the_check_past_a_scales_cap_is_refused_with_the_cap_and_the_sheet_never_says_logged()
    {
        Loc.Use("en");
        var store = new SideStore(TestHome.NewFolder("r76-equip"));
        var said = new List<string>();
        var problems = new List<string>();
        var vm = new EquipmentViewModel
        {
            Store = () => store, Today = () => Day, CurrentLoad = () => null, Say = said.Add,
            SayProblem = (t, _) => problems.Add(t), RunWork = work => Task.FromResult(work()),
        };
        vm.Open(UnitSet.Imperial, null);
        Assert.True(vm.IsScaleTab);
        vm.New();
        vm.Fields.Single(f => f.Id == "check").Text = "771.6";
        Assert.True(vm.Commit());

        // one short of the cap, written from outside the sheet
        string path = store.PathOf(EquipStore.Name);
        var file = SideStore.ReadOne(EquipStore.Kind, path)!;
        var scale = Assert.Single(file.Scales);
        for (int i = 0; i < EquipStore.ListMax - 1; i++)
            scale.Checks.Add(new ScaleCheck { Id = EquipStore.NewId(), Date = "2026-11-01", ReadKg = 771.6 * Units.Grain });
        store.Write(EquipStore.Kind, file);
        SideStore.Replaced(path);

        // the last one that fits is logged
        said.Clear();
        vm.CheckDateText = "2026-12-05";
        vm.CheckReadText = "771.7";
        vm.AddCheck();
        Assert.Empty(problems);
        Assert.StartsWith(Loc.F("Equip.Scale.Logged", "").Trim(), Assert.Single(said));
        Assert.Equal(EquipStore.ListMax, SideStore.ReadOne(EquipStore.Kind, path)!.Scales.Single().Checks.Count);
        string full = Loc.F("Equip.Scale.Full", Format.Number(EquipStore.ListMax, 0));
        Assert.Contains(full, vm.ScaleState);

        // the 501st is refused with the cap named; nothing says it was logged and the file is as it was
        said.Clear();
        byte[] before = File.ReadAllBytes(path);
        vm.CheckDateText = "2026-12-06";
        vm.CheckReadText = "772.4";
        vm.AddCheck();
        Assert.Equal([full], problems);
        Assert.Empty(said);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.DoesNotContain(SideStore.ReadOne(EquipStore.Kind, path)!.Scales.Single().Checks, c => c.Date == "2026-12-06");
    }

    // ── A3: the traces file cap ──────────────────────────────────────────────────────────────────────────────────

    static TraceRecord Trace(int samples, Func<int, double> time, Func<int, double> reading, string name = "trace", string note = "", string label = "")
        => new()
        {
            Id = PressureTraces.NewId(), Name = name, Source = name + ".csv", Imported = "2026-12-06", ChargeKg = 0.00291600001234567,
            Note = note, ReadingLabel = label,
            TimeMs = Enumerable.Range(0, samples).Select(time).ToList(), Reading = Enumerable.Range(0, samples).Select(reading).ToList(),
        };

    static LoadLink OtherLoad(string folder, int i, string text = "") => new()
    {
        Path = Path.Combine(folder, $"other {i}{text}.grtload"), Caliber = "c" + text, Bullet = "b" + text, Powder = "p" + text,
        FileName = "other " + i + text, Fingerprint = $"r76-other-{i}",
    };

    [Fact]
    public void A3_a_traces_file_at_its_cap_with_every_trace_at_its_largest_reads_back_under_16_MiB()
    {
        // the largest trace an import can make: TraceCsv.MaxPoints samples, each value six figures at its longest
        // (a negative three-digit exponent), names, note and label at their longest in characters JSON escapes
        string wide = new('中', PressureTraces.MaxNote);
        var f = new PressureTraceFile();
        string folder = Path.Combine(TestHome.NewFolder("r76-traces-big"), new string('中', 100));
        for (int l = 0; f.Loads.Sum(x => x.Traces.Count) < PressureTraces.MaxInFile; l++)
        {
            var load = new LoadTraces { Load = OtherLoad(folder, l, new string('中', 100)) };
            while (load.Traces.Count < PressureTraces.MaxPerLoad && f.Loads.Sum(x => x.Traces.Count) + load.Traces.Count < PressureTraces.MaxInFile)
                load.Traces.Add(Trace(TraceCsv.MaxPoints, i => TraceCsv.Round6((100001 + i) * 1e-305), i => TraceCsv.Round6(-(100001 + i) * 1e-305),
                    wide[..PressureTraces.MaxName], wide, wide[..TraceCsv.MaxHeader]));
            load.Traces[0].Id = new string('f', 64);
            f.Loads.Add(load);
        }
        PressureTraces.Tidy(f);
        Assert.Equal(PressureTraces.MaxInFile, PressureTraces.Count(f));
        Assert.Equal("-1.00001E-300", JsonSerializer.Serialize(f.Loads[0].Traces[0].Reading[0], SideStore.Json));

        // as written, and with Windows line ends (two bytes a line), within the store's limit
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(f, SideStore.Json);
        long lines = body.Count(b => b == (byte)'\n');
        long windows = Environment.NewLine == "\n" ? body.LongLength + lines : body.LongLength;
        Assert.True(windows <= SideStore.MaxBytes, $"{windows} bytes");

        var store = new SideStore(TestHome.NewFolder("r76-traces-store"));
        store.Write(PressureTraces.Kind, f);
        var read = store.Read(PressureTraces.Kind);
        Assert.Equal(SideProblem.None, read.Problem);
        Assert.False(read.TooBig);
        Assert.Equal(PressureTraces.MaxInFile, PressureTraces.Count(read.Data));
    }

    static string Csv(int seed)
    {
        var sb = new StringBuilder("Time (us),CH1 (mV)\n");
        for (int i = 0; i < 200; i++)
            sb.Append(i.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append((Math.Sin(i / 30.0) * 100 + seed).ToString("R", CultureInfo.InvariantCulture)).Append('\n');
        string path = Path.Combine(TestHome.NewFolder("r76-traces-csv"), $"trace {seed}.csv");
        File.WriteAllText(path, sb.ToString());
        return path;
    }

    [Fact]
    public async Task A3_the_trace_past_the_files_cap_gets_the_file_cap_message_not_the_per_load_one()
    {
        Loc.Use("en");
        var store = new SideStore(TestHome.NewFolder("r76-traces-full"));
        string folder = TestHome.NewFolder("r76-traces-others");
        var f = new PressureTraceFile();
        for (int l = 0; PressureTraces.Count(f) < PressureTraces.MaxInFile - 1; l++)
        {
            var load = new LoadTraces { Load = OtherLoad(folder, l) };
            while (load.Traces.Count < PressureTraces.MaxPerLoad && PressureTraces.Count(f) + load.Traces.Count < PressureTraces.MaxInFile - 1)
                load.Traces.Add(Trace(TraceCsv.MinSamples, i => i * 0.01, i => i));
            f.Loads.Add(load);
        }
        store.Write(PressureTraces.Kind, f);

        using var session = LoadSession.Open(CopyOf(2, "r76-traces-load"));
        var said = new List<string>();
        var problems = new List<string>();
        var vm = new TracesViewModel
        {
            Store = () => store, CurrentLoad = () => session, Say = said.Add, SayProblem = (t, _) => problems.Add(t),
            RunWork = work => Task.FromResult(work()), ReadWork = work => Task.FromResult(work()),
        };
        vm.Open(UnitSet.Metric);
        try
        {
            string charge = Format.Editable(Format.Charge(0.0029, UnitSet.Metric));
            // the last one that fits is kept
            await vm.ImportFrom(Csv(1));
            Assert.True(vm.IsImporting, string.Join(" | ", problems));
            vm.ImportCharge = charge;
            Assert.True(vm.CanAdd);
            vm.AddTrace();
            Assert.Equal(PressureTraces.MaxInFile, PressureTraces.Count(SideStore.ReadOne(PressureTraces.Kind, store.PathOf(PressureTraces.Name))!));

            // the next is refused with the file's cap, never the per-load one (this load holds one trace)
            string fileFull = Loc.F("Traces.FileFull", Format.Number(PressureTraces.MaxInFile, 0));
            Assert.Equal(fileFull, vm.LibraryNote);
            said.Clear();
            await vm.ImportFrom(Csv(2));
            vm.ImportCharge = charge;
            Assert.False(vm.CanAdd);
            vm.AddTrace();
            Assert.Contains(fileFull, said);
            Assert.DoesNotContain(Loc.F("Traces.LibraryFull", PressureTraces.MaxPerLoad), said);
            Assert.Equal(PressureTraces.MaxInFile, PressureTraces.Count(SideStore.ReadOne(PressureTraces.Kind, store.PathOf(PressureTraces.Name))!));
        }
        finally { vm.Close(); }
    }

    // ── A4: Range hands writes the cool-down on Close ───────────────────────────────────────────────────────────

    sealed class QuietVoice : IVoice
    {
        public VoiceCheck Check(CultureInfo culture) => new(VoiceGap.None, "Quiet");
        public void Speak(string text, CultureInfo culture, int rate) { }
        public void Stop() { }
        public void Dispose() { }
    }

    [Fact]
    public void A4_closing_range_hands_after_typing_a_cool_down_writes_it()
    {
        Loc.Use("en");
        using var session = LoadSession.Open(CopyOf(0, "r76-hands-load"));
        var store = new SideStore(TestHome.NewFolder("r76-hands"));
        var vm = new RangeHandsViewModel
        {
            Store = () => store, MakeVoice = () => new QuietVoice(), Now = () => new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero),
            CurrentLoad = () => session, Say = _ => { }, SayProblem = (_, _) => { },
        };
        vm.Open(UnitSet.Metric);
        vm.CoolShotText = "1:30";
        vm.CoolStringText = "240";
        vm.Close();
        var saved = store.Read(RangeHandsStore.Kind).Data;
        Assert.Equal((90, 240), (saved.CoolShotS, saved.CoolStringS));

        // a length that does not read keeps the one saved
        vm.Open(UnitSet.Metric);
        vm.CoolShotText = "soon";
        vm.Close();
        Assert.Equal(90, store.Read(RangeHandsStore.Kind).Data.CoolShotS);
    }

    // ── A5, A6: the cast sheet's two files ──────────────────────────────────────────────────────────────────────

    sealed class CastSheet
    {
        public readonly CastViewModel Vm = new();
        public readonly BulletsViewModel Bullets = new();
        public readonly SideStore Store = new(TestHome.NewFolder("r76-cast"));
        public readonly List<string> Said = [], Problems = [];
        public CastSheet()
        {
            Loc.Use("en");
            Bullets.Store = () => Store;
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.CurrentLoad = () => null;
            Vm.BulletBook = () => Bullets.Book;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.Open(UnitSet.Imperial);
        }
        public CastFile OnDisk => new SideStore(Store.Folder).Read(CastLog.Kind).Data;
        public BulletFile BulletsOnDisk => new SideStore(Store.Folder).Read(BulletLots.Kind).Data;
        /// <summary>Every write of the file holding <paramref name="key"/> fails, as a full disk would.</summary>
        public void Fail(string key) => Store.BodyWriter = (s, body) =>
        {
            if (Encoding.UTF8.GetString(body).Contains($"\"{key}\"", StringComparison.Ordinal)) throw new IOException("disk full");
            s.Write(body);
        };
    }

    [Fact]
    public void A5_an_undo_that_cannot_be_written_keeps_its_marker_so_the_next_undo_acts_on_the_same_file()
    {
        var sheet = new CastSheet();
        var vm = sheet.Vm;
        vm.NewCast();
        vm.Mix = "Lyman #2";
        vm.Commit();
        vm.NewWeight = "405.2";
        vm.AddWeight();   // bullets: the lot, cast: its link, bullets: the weight
        Assert.Single(sheet.BulletsOnDisk.Lots.Single().Pieces);
        vm.Mix = "Lyman #3";
        vm.Commit();      // cast: the mix
        Assert.Equal("Lyman #3", sheet.OnDisk.Casts.Single().Mix);

        sheet.Fail("casts");
        vm.Undo();
        Assert.Contains(Loc.T("Cast.NotWritten"), sheet.Problems);
        Assert.Equal("Lyman #3", sheet.OnDisk.Casts.Single().Mix);
        sheet.Store.BodyWriter = null;

        // the next undo takes back the mix (the step that failed), not the weight in the other file
        vm.Undo();
        Assert.Equal("Lyman #2", sheet.OnDisk.Casts.Single().Mix);
        Assert.Single(sheet.BulletsOnDisk.Lots.Single().Pieces);
        vm.Undo();
        Assert.Empty(sheet.BulletsOnDisk.Lots.Single().Pieces);
    }

    [Fact]
    public void A6_a_link_that_cannot_be_written_takes_back_the_lot_just_made_and_leaves_no_empty_lot()
    {
        var sheet = new CastSheet();
        var vm = sheet.Vm;
        vm.NewCast();
        vm.Mix = "Lyman #2";
        vm.Commit();
        sheet.Fail("casts");
        vm.NewWeight = "405.2";
        vm.AddWeight();
        Assert.Contains(Loc.T("Cast.NotWritten"), sheet.Problems);
        Assert.Empty(sheet.BulletsOnDisk.Lots);
        Assert.Equal("", sheet.OnDisk.Casts.Single().BulletLot);
        Assert.Empty(sheet.Bullets.Data!.Lots);

        // with the disk back, the next try makes one lot, not a second
        sheet.Store.BodyWriter = null;
        vm.AddWeight();
        var lot = Assert.Single(sheet.BulletsOnDisk.Lots);
        Assert.Single(lot.Pieces);
        Assert.Equal(lot.Id, sheet.OnDisk.Casts.Single().BulletLot);
    }

    // ── A7: GMP's grain ─────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(42.5)]
    [InlineData(41.8)]
    [InlineData(5.3)]
    public void A7_a_charge_read_from_a_groups_name_uses_GMPs_grain(double grains)
    {
        double load = UnitCatalog.Grain.ToBase(grains);
        Assert.Equal(UnitCatalog.Grain.ToBase(grains), GroupLadder.ChargeFromName($"{grains.ToString(CultureInfo.InvariantCulture)} gr", load, true));
        Assert.Equal(UnitCatalog.Gram.ToBase(2.75), GroupLadder.ChargeFromName("2.75 g", UnitCatalog.Gram.ToBase(2.8), false));
    }

    // ── B1, B3: database-change choices ─────────────────────────────────────────────────────────────────────────

    static readonly Settings EngineSettings = new();

    static string DbFolder(string loadPath, Func<UserEntry, UserEntry?> powder)
    {
        var doc = GrtLoadFile.Open(loadPath);
        string folder = TestHome.NewFolder("r76-dbchange-db");
        foreach (var table in Changes.Tables)
        {
            var entry = DbEntry.EntryFromLoad(table, doc);
            var rows = table == "propellant" ? (powder(entry) is { } p ? [p] : []) : new[] { entry };
            UserDb.WriteFile(table, rows.Select(r => r.With("id", "1")), Path.Combine(folder, table + ".xml"));
        }
        return folder;
    }

    static UserEntry Hotter(UserEntry e) =>
        e.With("Qex", (double.Parse(e.Get("Qex"), CultureInfo.InvariantCulture) * 1.03).ToString("R", CultureInfo.InvariantCulture));

    sealed record Db(string Load, string OldFolder, ReloadingDb Now, SideStore Store, DbChangeViewModel Vm, List<string> Problems, List<string> Said);

    static Db MakeDb(SideStore? store = null)
    {
        Loc.Use("en");
        string load = CopyOf(0, "r76-dbchange-loads");
        string oldFolder = DbFolder(load, e => e), newFolder = DbFolder(load, Hotter);
        var now = ReloadingDb.Open(newFolder);
        Assert.True(now.Available, now.Reason);
        store ??= new SideStore(TestHome.NewFolder("r76-dbchange-store"));
        var problems = new List<string>();
        var said = new List<string>();
        var vm = new DbChangeViewModel
        {
            Database = () => now, LoadPaths = () => [load], Settings = () => EngineSettings, Store = () => store,
            RunWork = work => Task.FromResult(work()), SayProblem = (t, _) => problems.Add(t), Say = said.Add,
            Now = () => new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc),
        };
        return new(load, oldFolder, now, store, vm, problems, said);
    }

    static async Task<DbChangeRow> Checked(Db s)
    {
        s.Vm.OpenWith(UnitSet.Metric, Changes.Picked(s.OldFolder));
        await s.Vm.Working;
        return Assert.Single(s.Vm.Rows);
    }

    [Fact]
    public async Task B1_a_choice_past_the_cap_pushes_out_the_oldest_and_is_kept_itself()
    {
        var store = new SideStore(TestHome.NewFolder("r76-dbchange-full"));
        var file = new DbChangeFile();
        for (int i = 0; i < DbChanges.MaxChoices; i++)
            file.Choices.Add(new DbChoice { Id = $"old{i}", Choice = DbChoice.Pinned, Load = new LoadLink { Path = $"/old/{i}.grtload" } });
        store.Write(DbChanges.Kind, file);

        var s = MakeDb(store);
        var row = await Checked(s);
        s.Vm.Pin(row);
        Assert.Empty(s.Problems);
        var choices = DbChanges.Open(store).Data.Choices;
        Assert.Equal(DbChanges.MaxChoices, choices.Count);
        Assert.DoesNotContain(choices, c => c.Id == "old0");
        Assert.Equal("old1", choices[0].Id);
        Assert.Equal(Path.GetFullPath(s.Load), Path.GetFullPath(choices[^1].Load.Path));
        Assert.Equal(DbChoice.Pinned, choices[^1].Choice);
    }

    [Fact]
    public async Task B1_undo_of_a_use_of_the_new_data_whose_choice_is_gone_restores_from_its_hash()
    {
        var s = MakeDb();
        byte[] before = File.ReadAllBytes(s.Load);
        var row = await Checked(s);
        s.Vm.Accept(row);
        Assert.NotEqual(before, File.ReadAllBytes(s.Load));
        // the choice is pushed out of the file (as the cap does) by another sheet
        Assert.True(DbChanges.Open(s.Store).Change(f => f.Choices.Clear()));
        SideStore.Replaced(s.Store.PathOf(DbChanges.Name));
        s.Vm.Undo();
        Assert.Empty(s.Problems);
        Assert.Equal(before, File.ReadAllBytes(s.Load));
        Assert.False(s.Vm.CanUndo);
        Assert.Single(s.Vm.Rows);
    }

    [Fact]
    public async Task B1_undo_whose_choice_and_history_copy_are_both_gone_says_why_and_leaves_the_file()
    {
        var s = MakeDb();
        var row = await Checked(s);
        s.Vm.Accept(row);
        var choice = Assert.Single(DbChanges.Open(s.Store).Data.Choices);
        byte[] written = File.ReadAllBytes(s.Load);
        File.Delete(LoadHistory.BlobPath(s.Store, choice.BeforeHash));
        Assert.True(DbChanges.Open(s.Store).Change(f => f.Choices.Clear()));
        SideStore.Replaced(s.Store.PathOf(DbChanges.Name));
        s.Vm.Undo();
        Assert.Equal([Loc.T("DbChange.UndoMissing")], s.Problems);
        Assert.Equal(written, File.ReadAllBytes(s.Load));
        Assert.True(s.Vm.CanUndo);
    }

    static string UpdateFile(string table, long id, int from, int to)
    {
        var set = new Grt.Delta.DeltaSet();
        var t = new Grt.Delta.TableDelta { Table = table };
        t.Upserts.Add(new Dictionary<string, object?> { ["id"] = id });
        set.Tables.Add(t);
        var manifest = new Grt.Delta.Manifest { FromVersion = from, ToVersion = to, PayloadSha256 = "", CreatedUtc = DateTimeOffset.UnixEpoch };
        string path = Path.Combine(TestHome.NewFolder("r76-dbchange-upd"), "update.grtupd");
        File.WriteAllBytes(path, Grt.Delta.GrtUpdPackage.Write(manifest, Grt.Delta.PayloadSerializer.Serialize(set), new byte[Grt.Delta.GrtUpdPackage.SignatureBytes]));
        return path;
    }

    [Fact]
    public async Task B3_an_entry_checked_against_an_update_file_says_it_cant_tell_what_the_load_held()
    {
        var s = MakeDb();
        s.Vm.Open(UnitSet.Metric);
        s.Vm.CheckUpdate(UpdateFile("propellant", 1, 11, 12));
        await s.Vm.Working;
        var row = Assert.Single(s.Vm.Rows);
        Assert.Equal(Loc.T("DbChange.CantTell"), row.Note);
        var part = Assert.Single(row.Item.Parts);
        Assert.True(part.CantTell);
        Assert.False(part.LoadHeldOld);
        Assert.DoesNotContain("GRT", Loc.T("DbChange.CantTell"));
    }

    // ── The handgun power factor ──────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(164.952, "165", "below", "0.05")]
    [InlineData(165.0, "165", "at", "")]
    [InlineData(130.2, "130", "above", "0.2")]
    public void W02_the_exact_factor_is_compared_with_the_exact_threshold_and_shown_with_GMPs_mask(double pf, string threshold, string side, string margin)
    {
        Loc.Use("en");
        using var session = LoadSession.Open(CopyOf(0, "r76-handguns-load"));
        var store = new SideStore(TestHome.NewFolder("r76-handguns"));
        var vm = new HandgunsViewModel { Store = () => store, CurrentLoad = () => session, Today = () => Day, Say = _ => { }, SayProblem = (_, _) => { } };
        vm.Open(UnitSet.Metric);
        try
        {
            double grains = Core.Downrange.MassKg(session.Doc.Snapshot()) / Units.Grain;
            double ms = pf * 1000 / grains * Units.Foot;
            vm.Velocity.Text = ms.ToString("R", CultureInfo.InvariantCulture);
            vm.Threshold.Text = threshold;
            Assert.True(vm.Commit());
            Assert.Equal(pf, vm.Pf!.Value, 6);
            Assert.Equal(Loc.F("Handguns.PfLine", vm.Pf.Value.ToString("0", Loc.Culture)), vm.PfText);
            string expect = side switch
            {
                "below" => Loc.F("Handguns.Below", margin, threshold),
                "above" => Loc.F("Handguns.Above", margin, threshold),
                _ => Loc.F("Handguns.AtThreshold", threshold),
            };
            Assert.Equal(expect, vm.MarginText);
        }
        finally { vm.Close(); }
    }

    // ── Muzzle velocity to a tenth in the six places ──────────────────────────────────────────────────────

    static void OneDecimal(string shown) => Assert.Matches(@"^-?[\d,]+\.\d$", shown);

    [Fact]
    public async Task W03_second_opinion_and_database_change_show_the_muzzle_velocity_to_a_tenth()
    {
        Loc.Use("en");
        var vm = new SecondOpinionViewModel { RunWork = work => Task.FromResult(work()) };
        var s = new LoadSession(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])), live: false);
        vm.CurrentLoad = () => s;
        vm.Open(UnitSet.Metric, false, 1, true, Path.Combine(TestHome.NewFolder("r76-second"), "bnp1-powders.json"));
        var line = vm.Lines[1];
        for (int i = 0; i < vm.Result!.Rows.Count; i++)
            if (vm.Result.Rows[i].HasNumbers)
            {
                Assert.Equal(Format.MuzzleVelocity(vm.Result.Rows[i].VelocityMs, UnitSet.Metric), line.Cells[i].Text);
                OneDecimal(line.Cells[i].Text);
            }

        var d = MakeDb();
        var row = await Checked(d);
        var saved = Simulation.Run(GrtLoadFile.Open(d.Load).Snapshot(), EngineSettings);
        Assert.Equal(Format.MuzzleVelocity(saved.Result.MuzzleVelocity, UnitSet.Metric), row.Results[0].Old);
        OneDecimal(row.Results[0].Old);
        OneDecimal(row.Results[0].New);
    }

    [Fact]
    public void W03_the_seating_planner_and_the_binder_page_show_the_muzzle_velocity_to_a_tenth()
    {
        Loc.Use("en");
        var posted = new ConcurrentQueue<Action>();
        using var session = LoadSession.Open(CopyOf(0, "r76-bullets-load"), null, posted.Enqueue);
        var vm = new BulletsViewModel
        {
            Store = () => new SideStore(TestHome.NewFolder("r76-bullets")), Today = () => Day, CurrentLoad = () => session,
            RiflesData = () => null, Say = _ => { }, SayProblem = (_, _) => { }, Post = posted.Enqueue,
        };
        vm.Open(UnitSet.Metric);
        vm.RunPlanNow();
        Assert.True(vm.HasSteps);
        foreach (var (r, step) in vm.Steps.Zip(vm.Plan.Steps).Where(x => x.First.Ran))
        {
            Assert.Equal(Format.MuzzleVelocity(step.VelocityMs, UnitSet.Metric), r.Velocity);
            OneDecimal(r.Velocity);
        }

        var sim = Simulation.Run(session.Doc.Snapshot(), session.Settings);
        var page = Binder.Page(session.Doc, session.Path!, session.Title, sim, UnitSet.Imperial, "", "", "Gordon's Reloading Tool");
        string v = page.Results.Single(r => r.Item1 == Loc.T("Paper.Binder.Velocity")).Item2;
        Assert.Equal(Format.MuzzleVelocity(sim.Result.MuzzleVelocity, UnitSet.Imperial) + " ft/s", v);
        OneDecimal(v[..^" ft/s".Length]);
    }

    [Fact]
    public async Task W03_the_lessons_readout_and_chart_name_show_the_muzzle_velocity_to_a_tenth()
    {
        Loc.Use("en");
        var vm = new LessonsViewModel { Work = work => Task.FromResult(work()) };
        vm.Open(UnitSet.Metric, "charge");
        await vm.Working;
        var sample = Lessons.RunSample();
        string v = Format.MuzzleVelocity(sample.Result.MuzzleVelocity, UnitSet.Metric);
        OneDecimal(v);
        Assert.Equal(v, vm.Readouts[0].Value);
        Assert.Contains(v, vm.ChartName);
    }

    // ── The verdict's words are the heads' ────────────────────────────────────────────────────────────────

    [Fact]
    public void W04_the_verdicts_name_each_BNP1_step_with_the_words_its_column_head_uses()
    {
        Loc.Use("en");
        var vm = new SecondOpinionViewModel { RunWork = work => Task.FromResult(work()) };
        var s = new LoadSession(GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[0])), live: false);
        vm.CurrentLoad = () => s;
        vm.Open(UnitSet.Metric, false, 1, true, Path.Combine(TestHome.NewFolder("r76-second"), "bnp1-powders.json"));
        var models = vm.Result!.Rows.Select(r => r.Model).ToList();
        Assert.Equal(models.Count, vm.Heads.Count);
        for (int i = 0; i < models.Count; i++)
        {
            if (!models[i].Bnp1) { Assert.Equal("Gordon's", SecondOpinionViewModel.NameOf(models[i])); continue; }
            string word = SecondOpinionViewModel.HeatText(models[i].HeatLoss);
            Assert.Equal(Loc.F("Second.HeatLoss0", word), vm.Heads[i].Sub);
            Assert.Equal(Loc.F("Second.Bnp1At0", word), SecondOpinionViewModel.NameOf(models[i]));
        }
        Assert.Equal("Kolbe at heat loss Full", SecondOpinionViewModel.NameOf(new OpinionModel(true, 1)));
        Assert.Equal("Kolbe at heat loss None", SecondOpinionViewModel.NameOf(new OpinionModel(true, 0)));
        Assert.Equal("Kolbe at heat loss 50 %", SecondOpinionViewModel.NameOf(new OpinionModel(true, 0.5)));
        Assert.All(vm.Lines.Where(l => l.Verdict.Contains("Kolbe")), l => Assert.DoesNotContain("heat loss 0 %", l.Verdict));
    }

    // ── the words ───────────────────────────────────────────────────────────────────────────────────────────────

    static string LangDir([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    [Fact]
    public void The_three_new_words_are_one_block_in_every_language_give_no_advice_and_keep_the_cap()
    {
        string[] mine = ["Equip.Scale.Full", "Traces.FileFull", "DbChange.CantTell"];
        var banned = new System.Text.RegularExpressions.Regex(@"\b(safe|best|recommend\w*|optimal|CUP|GRT)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        string dir = LangDir();
        var files = Directory.GetFiles(dir, "*.json");
        Assert.Equal(27, files.Length);
        foreach (var file in files)
        {
            var all = JsonDocument.Parse(File.ReadAllText(file)).RootElement.EnumerateObject().ToList();
            int at = all.FindIndex(p => p.Name == mine[0]);
            Assert.True(at >= 0, Path.GetFileName(file));
            Assert.Equal(mine, all.Skip(at).Take(mine.Length).Select(p => p.Name).ToArray());
            foreach (var p in all.Skip(at).Take(mine.Length))
            {
                string v = p.Value.GetString()!;
                Assert.False(string.IsNullOrWhiteSpace(v), $"{Path.GetFileName(file)} {p.Name}");
                Assert.False(banned.IsMatch(v), $"{Path.GetFileName(file)} {p.Name}");
                Assert.Equal(p.Name != "DbChange.CantTell", v.Contains("{0}"));
            }
        }
    }
}
