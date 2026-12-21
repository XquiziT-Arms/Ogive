using Ogive.Core;
using Ogive.Core.Store;
using Xunit;

namespace Ogive.Tests;

/// <summary>Bundles carry a load's rifle and workups (with range mode's shots not landed yet), and
/// backups carry rifles.json, workups.json and range mode's journals, a journal there now never overwritten.</summary>
public class Round24IntegrationTests
{
    static (SideStore Store, string Load, LoadLink Link) Filled(string name)
    {
        var store = new SideStore(TestHome.NewFolder(name));
        string load = Path.Combine(TestHome.NewFolder(name + "-load"), "Load.grtload");
        File.Copy(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"), load);
        var link = LoadLinks.Of(load, LoadLinks.Read(load)!);
        Assert.True(RangePlans.Open(store).Change(f => f.Plans.Add(new RangePlan { Id = "plan1", Name = "Ladder", Load = link }), out _));
        Assert.True(RangeDays.Open(store).Change(f => f.Days.Add(new RangeDay { Id = "day1", Date = "2026-12-05", Place = "Range" }), out _));
        Assert.True(Rifles.Open(store).Change(f =>
        {
            f.Rifles.Add(new Rifle { Id = "rifle1", Name = "Rifle", Barrels = [new Barrel { Id = "barrel1", Name = "Barrel" }] });
            f.Rifles.Add(new Rifle { Id = "rifle2", Name = "Other rifle", Barrels = [new Barrel { Id = "barrel2", Name = "Other" }] });
            f.Uses.Add(new BarrelUse { Barrel = "barrel1", Load = link });
        }, out _));
        Assert.True(Workups.Open(store).Change(f => f.Workups.Add(new Workup
        {
            Id = "workup1", Name = "Workup", Created = "2026-12-05", Load = link, Plan = "plan1", Barrel = "barrel1",
            Strings = [new WorkupString { Id = "s1", MassKg = 0.0028, Day = "day1", Shots = [new WorkupShot { VelocityMs = 850 }] }],
        }), out _));
        return (store, load, link);
    }

    static RangeJournalState Journal(LoadLink link, double velocity) => new()
    {
        Seq = 1, Workup = "workup1", Name = "Workup", Load = link,
        Strings = [new RangeJournalString { Id = "s1", MassKg = 0.0028, Shots = [new WorkupShot { VelocityMs = velocity }] }],
    };

    [Fact]
    public void A_bundle_carries_the_rifle_and_workups_with_range_mode_shots_and_gathering_writes_nothing()
    {
        var (src, load, link) = Filled("r24-bundle");
        RangeJournal.Append(src, Journal(link, 860));
        string journal = RangeJournal.PathOf(src, "workup1");
        byte[] journalBytes = File.ReadAllBytes(journal);
        byte[] workupsBytes = File.ReadAllBytes(src.PathOf(Workups.Name));

        var c = Bundles.Gather(src, File.ReadAllBytes(load), load, LoadLinks.Read(load)!);
        Assert.Equal(journalBytes, File.ReadAllBytes(journal));   // the journal stays for the Workup guide to land
        Assert.Equal(workupsBytes, File.ReadAllBytes(src.PathOf(Workups.Name)));
        Assert.Equal("rifle1", Assert.Single(c.Rifles.Rifles).Id);   // only the rifle the load is shot in
        Assert.Equal("Load.grtload", Assert.Single(c.Rifles.Uses).Load.Path);
        var w = Assert.Single(c.Workups.Workups);
        Assert.Equal("Load.grtload", w.Load.Path);
        Assert.Equal([850.0, 860.0], w.Strings.SelectMany(s => s.Shots).Select(x => x.VelocityMs!.Value));
        Assert.Contains(c.Days.Days, d => d.Id == "day1");   // a workup's string names its day

        string bundle = Path.Combine(TestHome.NewFolder("r24-bundles"), "B" + Bundles.Extension);
        Bundles.Write(c, bundle);
        // the store it goes into has another rifle under barrel1's id: the bundle's barrel comes in under a new id
        var dst = new SideStore(TestHome.NewFolder("r24-bundle-dst"));
        Assert.True(Rifles.Open(dst).Change(f => f.Rifles.Add(new Rifle { Id = "mine", Name = "Mine", Barrels = [new Barrel { Id = "barrel1", Name = "Mine" }] }), out _));
        var read = Bundles.Read(bundle, dst.Folder, out var problem);
        Assert.True(read != null, problem);
        string dest = Path.Combine(TestHome.NewFolder("r24-imported"), read!.FileName);
        var changed = Bundles.Import(dst, read, dest);
        Assert.Contains(Rifles.Name, changed);
        Assert.Contains(Workups.Name, changed);
        var rifles = dst.Read(Rifles.Kind).Data;
        var rifle = Assert.Single(rifles.Rifles, r => r.Id == "rifle1");
        string barrel = Assert.Single(rifle.Barrels).Id;
        Assert.NotEqual("barrel1", barrel);
        Assert.Equal("barrel1", Assert.Single(Rifles.Find(rifles, "mine")!.Barrels).Id);   // the rifle already here is kept as it is
        var use = Assert.Single(rifles.Uses);
        Assert.Equal((barrel, Path.GetFullPath(dest)), (use.Barrel, use.Load.Path));
        var imported = Assert.Single(dst.Read(Workups.Kind).Data.Workups);
        Assert.Equal((Path.GetFullPath(dest), "plan1", barrel), (imported.Load.Path, imported.Plan, imported.Barrel));
        Assert.Equal(2, imported.Strings.Sum(s => s.Shots.Count));
        Assert.Equal("day1", Assert.Single(imported.Strings).Day);
        Assert.True(Bundles.Taken(dst, dest));
    }

    [Fact]
    public void A_backup_holds_rifles_workups_and_journals_and_a_restore_keeps_a_journal_there_now()
    {
        var (store, _, link) = Filled("r24-backup");
        RangeJournal.Append(store, Journal(link, 860));
        string journal = RangeJournal.PathOf(store, "workup1");
        string path = Backups.Make(store, new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc))!;
        var parts = Backups.Check(path, out var problem);
        Assert.True(parts != null, problem);
        var names = parts!.Select(p => p.Name).ToList();
        Assert.Contains(Rifles.Name + ".json", names);
        Assert.Contains(Workups.Name + ".json", names);
        Assert.Contains(RangeJournal.Folder + "/workup1" + RangeJournal.Extension, names);

        // a journal gone comes back
        File.Delete(journal);
        Assert.NotNull(Backups.Restore(store, path, out problem));
        Assert.Equal(860, Assert.Single(Assert.Single(RangeJournal.Read(journal)!.Strings).Shots).VelocityMs);

        // a journal there now holds shots taken since: it is kept
        var later = Journal(link, 870);
        later.Seq = 2;
        RangeJournal.Append(store, later);
        byte[] now = File.ReadAllBytes(journal);
        Assert.NotNull(Backups.Restore(store, path, out problem));
        Assert.Equal(now, File.ReadAllBytes(journal));
    }
}
