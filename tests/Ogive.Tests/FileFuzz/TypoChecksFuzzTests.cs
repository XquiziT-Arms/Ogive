using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Typo;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged typo-checks.json never stops Ogive and is never written over. Whatever is on
/// disk, the store reads something usable (no nulls, known kinds and fields, stamps in length, one mark per flag, one
/// record per load), keeps the damaged file renamed beside it, the typo check opens on it, and what it then writes reads
/// back as a good file.</summary>
public class TypoChecksFuzzTests
{
    static TypoChecksFile Good()
    {
        var f = new TypoChecksFile { Schema = TypoChecks.Schema };
        for (int i = 0; i < 3; i++)
            f.Loads.Add(new TypoLoadChecks
            {
                Load = LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B ünï", "P", "load " + i)),
                Marks =
                [
                    new() { Kind = TypoKinds.Decimal, Section = Fields.CaseLength.Section, Name = Fields.CaseLength.Name, Stamp = "4.9|0.0488" + i, Date = "2026-12-0" + (i + 1) },
                    new() { Kind = TypoKinds.Grain, Section = Fields.Charge.Section, Name = Fields.Charge.Name, Stamp = "41.5|1.6", Date = "2026-12-06" },
                    new() { Kind = TypoKinds.Lands, Section = Fields.Oal.Section, Name = Fields.Oal.Name, Stamp = "72|0|oal|71.9", Date = "" },
                ],
            });
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(TypoChecksFile f, string what)
    {
        Assert.NotNull(f.Loads);
        Assert.Equal(f.Loads.Count, f.Loads.Select(l => l.Load.Path).Distinct(BrassLots.PathComparer).Count());
        foreach (var l in f.Loads)
        {
            Assert.NotNull(l); Assert.NotNull(l.Load);
            Assert.False(string.IsNullOrEmpty(l.Load.Path), what);
            Assert.NotNull(l.Load.Caliber); Assert.NotNull(l.Load.Bullet); Assert.NotNull(l.Load.Powder); Assert.NotNull(l.Load.FileName);
            Assert.NotNull(l.Marks);
            Assert.NotEmpty(l.Marks);
            Assert.True(l.Marks.Count <= TypoChecks.MaxMarks, what);
            Assert.Equal(l.Marks.Count, l.Marks.Select(m => m.Key).Distinct().Count());
            foreach (var m in l.Marks)
            {
                Assert.NotNull(m); Assert.NotNull(m.Date);
                Assert.Contains(m.Kind, TypoKinds.All);
                Assert.Contains(Fields.All, d => d.Section == m.Section && d.Name == m.Name);
                Assert.InRange(m.Stamp.Length, 1, TypoChecks.MaxStamp);
            }
            _ = TypoChecks.MarksOf(f, l.Load);
        }
    }

    static TypoFlag Flag(string stamp = "after") => new(TypoKinds.Decimal, Fields.BulletWeight, stamp);

    [Fact]
    public void Every_damaged_side_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("typo-fuzz"));
            string file = store.PathOf(TypoChecks.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<TypoChecksFile> book;
            try { book = TypoChecks.Open(store); }
            catch (Exception e) { Assert.Fail($"{name}: open threw {e.GetType().Name}: {e.Message}"); return; }
            AssertUsable(book.Data, name);
            Assert.False(book.ReadOnly, name);
            var kept = Directory.GetFiles(store.Folder, bytes.LongLength > SideStore.MaxBytes ? "*.too-big-*" : "*.damaged-*");
            if (book.Problem == SideProblem.None)
            {
                fine++;
                Assert.Empty(kept);
                Assert.Null(book.Notice);
            }
            else
            {
                damaged++;
                Assert.True(book.Problem is SideProblem.Salvaged or SideProblem.Empty, $"{name}: {book.Problem}");
                Assert.Equal(bytes, File.ReadAllBytes(Assert.Single(kept)));
                Assert.Contains(Path.GetFileName(book.DamagedCopy), book.Notice, StringComparison.Ordinal);
            }
            // whatever came out writes and reads back as a good file
            var link = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("C", "B", "P", "after"));
            Assert.True(book.Change(f => TypoChecks.Set(f, link, Flag(), true, "2026-12-06"), out var problem), $"{name}: {problem}");
            var back = store.Read(TypoChecks.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.True(TypoChecks.IsChecked(TypoChecks.MarksOf(back.Data, link), Flag()), name);
            Assert.False(TypoChecks.IsChecked(TypoChecks.MarksOf(back.Data, link), Flag("changed")), name);
            Assert.True(book.Undo(), name);
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void A_damaged_main_file_with_a_good_bak_always_opens_the_bak()
    {
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Bytes(good).Take(20))
        {
            var store = new SideStore(TestHome.NewFolder("typo-fuzz-bak"));
            string file = store.PathOf(TypoChecks.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = TypoChecks.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(3, book.Data.Loads.Count);
            Assert.All(book.Data.Loads, l => Assert.Equal(3, l.Marks.Count));
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void Marks_out_of_range_are_dropped_and_a_broken_record_keeps_its_good_parts()
    {
        var store = new SideStore(TestHome.NewFolder("typo-fuzz-range"));
        string longStamp = new('x', TypoChecks.MaxStamp + 1);
        File.WriteAllText(store.PathOf(TypoChecks.Name), $$"""
            {"schema":1,"loads":[
              {"load":{"path":"/a.grtload"},"marks":[
                {"kind":"decimal","section":"caliber","name":"caselen","stamp":"1"},
                {"kind":"cannon","section":"caliber","name":"caselen","stamp":"2"},
                {"kind":"decimal","section":"nowhere","name":"caselen","stamp":"3"},
                {"kind":"decimal","section":"caliber","name":"caselen","stamp":"4","date":"2026-12-06"},
                {"kind":"range","section":"caliber","name":"oal","stamp":""},
                {"kind":"range","section":"caliber","name":"oal","stamp":"{{longStamp}}"},
                {"kind":"range","section":"caliber","name":"oal","stamp":7},
                null]},
              {"load":{"path":"/b.grtload"},"marks":[{"kind":"limit","section":"caliber","name":"pMaxZul","stamp":"x"}]},
              {"load":{"path":"/B.grtload"},"marks":[{"kind":"low","section":"propellant","name":"mc","stamp":"y"}]},
              {"load":{"path":""},"marks":[{"kind":"low","section":"propellant","name":"mc","stamp":"z"}]},
              {"load":{"path":"/c.grtload"},"marks":[]},
              {"load":null,"marks":null},
              null
            ]}
            """);
        var book = TypoChecks.Open(store);
        AssertUsable(book.Data, "range");
        var a = TypoChecks.MarksOf(book.Data, new LoadLink { Path = "/a.grtload" });
        // the last mark of a flag wins; unknown kinds and fields, empty and over-long stamps are dropped
        var m = Assert.Single(a);
        Assert.Equal(("decimal", "4", "2026-12-06"), (m.Kind, m.Stamp, m.Date));
        Assert.DoesNotContain(book.Data.Loads, l => l.Load.Path is "" or "/c.grtload");
        Assert.True(book.Data.Loads.Count is 2 or 3);   // /b and /B are one load where paths ignore case
    }

    [Fact]
    public void The_typo_check_opens_on_every_damaged_file_and_says_so_once()
    {
        var good = GoodBytes();
        string path = Path.Combine(TestHome.NewFolder("typo-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var session = LoadSession.Open(path);
        session.SetBase(Fields.CaseLength, session.GetBase(Fields.CaseLength) / 10);
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("typo-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(TypoChecks.Name), bytes);
            var problems = new List<string>();
            var vm = new TypoViewModel { Store = () => store, CurrentLoad = () => session, Today = () => new DateOnly(2026, 12, 6), SayProblem = (t, _) => problems.Add(t) };
            try
            {
                vm.OpenSheet(UnitSet.Metric);
                vm.SetUnits(UnitSet.Imperial);
                vm.Relocalize();
                Assert.Single(vm.Open);
                vm.Mark(vm.Open[0], true);
                Assert.Single(vm.Checked);
                vm.Mark(vm.Checked[0], false);
            }
            catch (Exception e) when (e is not Xunit.Sdk.XunitException) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, $"{name}: {string.Join(" | ", problems)}");
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
