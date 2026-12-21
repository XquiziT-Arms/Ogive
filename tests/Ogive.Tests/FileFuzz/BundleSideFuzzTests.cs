using System.Text.Json;
using Ogive.Core;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>Every kind of side file run through the damaged-file corpus, with and
/// without a good .bak beside it, and with the main file deleted. What a bundle peeks (<see cref="SideStore.Peek{T}"/>) is
/// always what the sheets read (<see cref="SideStore.Read{T}"/>): the same records and the same problem, and peeking
/// never renames, restores or writes anything. A bundle gathered over damaged files never throws, never changes a file,
/// and names every file that was not whole. The kinds without a .bak test before (downrange, explorer, load history,
/// Your data settings) get one here.</summary>
public class BundleSideFuzzTests
{
    const int Variants = 40;

    /// <summary>A store with records in every bundle kind for one load, and the other kinds written once.</summary>
    static (SideStore Store, string Load) Filled(string name)
    {
        var store = new SideStore(TestHome.NewFolder(name));
        string load = Path.Combine(TestHome.NewFolder(name + "-load"), "Load.grtload");
        File.Copy(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"), load);
        var link = LoadLinks.Of(load, LoadLinks.Read(load)!);
        Assert.True(BrassLots.Open(store).Change(f =>
        {
            f.Lots.Add(new BrassLot { Id = "lotA", Name = "Lot A", Cartridge = "6.5 Test", Count = 50 });
            f.Uses.Add(new BrassUse { Lot = "lotA", Load = link });
        }, out _));
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "plan1", Name = "Ladder", Load = link }), out _));
        Assert.True(RangeDays.Open(store).Change(f => f.Days.Add(new RangeDay { Id = "day1", Date = "2026-12-05", Place = "Range", Load = link }), out _));
        Assert.True(StringDays.Open(store).Change(f => f.Loads.Add(new LoadStringDays { Load = link, Strings = [new StringDay { Sheet = "S", Charge = 1, MassKg = 0.0028, Day = "day1" }] }), out _));
        Assert.True(Spreads.Open(store).Change(f => f.Loads.Add(new LoadSpreads { Load = link, Day = "day1" }), out _));
        Assert.True(Explorer.Open(store).Change(f => f.Loads.Add(new LoadExplorer { Load = link, Ceiling = 4e8 }), out _));
        Assert.True(DownrangeStore.Open(store).Change(f => f.Loads.Add(new LoadDownrange { Load = link, ZeroRangeM = 100, Day = "day1" }), out _));
        // The rifle it is shot in and a workup of it
        Assert.True(Rifles.Open(store).Change(f =>
        {
            f.Rifles.Add(new Rifle { Id = "rifle1", Name = "Rifle", Barrels = [new Barrel { Id = "barrel1", Name = "Barrel" }] });
            f.Uses.Add(new BarrelUse { Barrel = "barrel1", Load = link });
        }, out _));
        Assert.True(Workups.Open(store).Change(f => f.Workups.Add(new Workup
        {
            Id = "workup1", Name = "Workup", Created = "2026-12-05", Load = link, Plan = "plan1", Barrel = "barrel1",
            Strings = [new WorkupString { Id = "s1", MassKg = 0.0028, Day = "day1", Shots = [new WorkupShot { VelocityMs = 850 }] }],
        }), out _));
        store.Write(Stock.Kind, new StockFile());
        store.Write(LoadHistory.Kind, new HistoryFile());
        store.Write(Backups.Kind, new YourDataFile());
        return (store, load);
    }

    static Dictionary<string, byte[]> Snapshot(string folder) =>
        Directory.GetFiles(folder).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);

    static void AssertSame(Dictionary<string, byte[]> before, string folder, string what)
    {
        var after = Snapshot(folder);
        Assert.True(before.Keys.Order().SequenceEqual(after.Keys.Order()), $"{what}: files were renamed, set aside or made");
        foreach (var (name, bytes) in before) Assert.True(bytes.AsSpan().SequenceEqual(after[name]), $"{what}: {name} was changed");
    }

    static string Json<T>(T data) => JsonSerializer.Serialize(data, SideStore.Json);

    /// <summary>Peek agrees with Read on every damaged variant of the kind's file, and leaves the folder as it was.</summary>
    static int Check<T>(SideKind<T> kind) where T : SideDoc, new()
    {
        byte[] good = File.ReadAllBytes(Filled("fuzz-good-" + kind.Name).Store.PathOf(kind.Name));
        int damaged = 0;
        foreach (var (variant, bytes) in Corpus.Bytes(good).Take(Variants).Prepend(("deleted", null!)))
            foreach (bool bak in new[] { false, true })
            {
                string what = $"{kind.Name}, {variant}, {(bak ? "with" : "without")} a good .bak";
                var store = new SideStore(TestHome.NewFolder("fuzz-peek-" + kind.Name));
                string file = store.PathOf(kind.Name);
                if (bytes != null) File.WriteAllBytes(file, bytes);
                if (bak) File.WriteAllBytes(SideStore.BakOf(file), good);
                var before = Snapshot(store.Folder);

                var (data, problem, fromBak) = store.Peek(kind);
                AssertSame(before, store.Folder, what + " (peek)");
                var read = store.Read(kind);
                Assert.True(read.Problem == problem, $"{what}: peek says {problem}, read says {read.Problem}");
                Assert.True(Json(read.Data) == Json(data), $"{what}: peek and read hold different records");
                Assert.Equal(problem is SideProblem.FromBak or SideProblem.Restored || problem == SideProblem.Unreadable && bak, fromBak);
                if (bak && problem != SideProblem.None)
                {
                    damaged++;
                    Assert.True(problem is SideProblem.FromBak or SideProblem.Restored, $"{what}: {problem}");
                    Assert.Equal(Json(SideStore.ReadOne(kind, SideStore.BakOf(file))), Json(data));   // the last good copy, whole
                    Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
                }
            }
        return damaged;
    }

    [Fact]
    public void Every_kind_of_side_file_peeks_as_the_sheets_read_it_and_peeking_changes_nothing()
    {
        var damaged = new Dictionary<string, int>
        {
            [BrassLots.Name] = Check(BrassLots.Kind), [RangePlans.Name] = Check(RangePlans.Kind), [RangeDays.Name] = Check(RangeDays.Kind),
            [StringDays.Name] = Check(StringDays.Kind), [Spreads.Name] = Check(Spreads.Kind), [Explorer.Name] = Check(Explorer.Kind),
            [DownrangeStore.Name] = Check(DownrangeStore.Kind), [Stock.Name] = Check(Stock.Kind), [LoadHistory.Name] = Check(LoadHistory.Kind),
            [Backups.Name] = Check(Backups.Kind), [Rifles.Name] = Check(Rifles.Kind), [Workups.Name] = Check(Workups.Kind),
        };
        foreach (var (kind, n) in damaged) Assert.True(n > Variants / 2, $"{kind}: only {n} variants were damaged with a .bak");
    }

    [Fact]
    public void A_bundle_gathered_over_damaged_files_never_throws_never_changes_a_file_and_names_each_one()
    {
        string[] kinds = [BrassLots.Name, RangePlans.Name, RangeDays.Name, StringDays.Name, Spreads.Name, Explorer.Name, DownrangeStore.Name,
            Rifles.Name, Workups.Name];
        var (source, sourceLoad) = Filled("fuzz-gather-src");
        var whole = Gather(source, sourceLoad);
        Assert.Empty(whole.Gaps);
        foreach (string kind in kinds) Assert.True(Count(whole, kind) > 0, $"the whole store gathers no {kind}");
        int named = 0;
        foreach (string kind in kinds)
        {
            byte[] good = File.ReadAllBytes(source.PathOf(kind));
            foreach (var (variant, bytes) in Corpus.Bytes(good).Take(Variants))
            {
                string what = $"{kind}, {variant}";
                var (store, load) = Filled("fuzz-gather");
                File.WriteAllBytes(store.PathOf(kind), bytes);
                var before = Snapshot(store.Folder);
                var c = Gather(store, load);
                AssertSame(before, store.Folder, what);
                var problem = ProblemOf(store, kind);
                if (problem == SideProblem.None) Assert.Empty(c.Gaps);
                else
                {
                    named++;
                    var gap = Assert.Single(c.Gaps);
                    Assert.Equal((kind, problem), (gap.Kind, gap.Problem));
                }
                // the other kinds' records still come whole (the days follow the records that name them, so are left out)
                foreach (string other in kinds.Where(k => k != kind && k != RangeDays.Name))
                    Assert.True(Count(c, other) == Count(whole, other), $"{what}: {other} lost records");
                // and what was gathered writes and reads back as a bundle
                string bundle = Path.Combine(TestHome.NewFolder("fuzz-gather-out"), "B" + Bundles.Extension);
                Bundles.Write(c, bundle);
                Assert.True(Bundles.Read(bundle, TestHome.NewFolder("fuzz-gather-read"), out var why) != null, $"{what}: {why}");
            }
        }
        Assert.True(named > Variants, $"only {named} damaged files were named");
    }

    static BundleContent Gather(SideStore store, string load) => Bundles.Gather(store, File.ReadAllBytes(load), load, LoadLinks.Read(load)!);

    static SideProblem ProblemOf(SideStore store, string kind) => kind switch
    {
        BrassLots.Name => store.Peek(BrassLots.Kind).Problem,
        RangePlans.Name => store.Peek(RangePlans.Kind).Problem,
        RangeDays.Name => store.Peek(RangeDays.Kind).Problem,
        StringDays.Name => store.Peek(StringDays.Kind).Problem,
        Spreads.Name => store.Peek(Spreads.Kind).Problem,
        Explorer.Name => store.Peek(Explorer.Kind).Problem,
        DownrangeStore.Name => store.Peek(DownrangeStore.Kind).Problem,
        Rifles.Name => store.Peek(Rifles.Kind).Problem,
        Workups.Name => store.Peek(Workups.Kind).Problem,
        _ => throw new ArgumentException(kind),
    };

    static int Count(BundleContent c, string kind) => kind switch
    {
        BrassLots.Name => c.Brass.Lots.Count,
        RangePlans.Name => c.Plans.Plans.Count,
        RangeDays.Name => c.Days.Days.Count,
        StringDays.Name => c.Strings.Loads.Count,
        Spreads.Name => c.Spreads.Loads.Count,
        Explorer.Name => c.Explorer.Loads.Count,
        DownrangeStore.Name => c.Downrange.Loads.Count,
        Rifles.Name => c.Rifles.Rifles.Count,
        Workups.Name => c.Workups.Workups.Count,
        _ => throw new ArgumentException(kind),
    };
}
