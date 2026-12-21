using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.DbChange;
using Xunit;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged db-changes.json never stops Ogive and is never written over. Whatever is on
/// disk, the store reads something usable (no nulls, ids of their own, a known choice, at most one entry per known table,
/// hashes proper or blank, results finite), keeps the damaged file renamed beside it, the Database changes sheet opens on
/// it, and what it then writes reads back as a good file.</summary>
public class DbChangesFuzzTests
{
    static readonly string H = new('a', 64);

    static DbChangeFile Good()
    {
        var f = new DbChangeFile { Schema = DbChanges.Schema };
        for (int i = 0; i < 4; i++)
            f.Choices.Add(new DbChoice
            {
                Id = "choice" + i, Choice = i % 2 == 0 ? DbChoice.Pinned : DbChoice.Accepted, Made = "2026-12-07T12:00:00.0000000Z",
                Load = LoadLinks.Of($"/loads/load ünï {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)),
                OldVersion = 11, NewVersion = 12,
                Parts = [new DbChoicePart { Table = "propellant", Key = "maker|powder ünï", Name = "Powder ünï", NewHash = H },
                         new DbChoicePart { Table = "projectile", Key = "maker|bullet", Name = "Bullet", NewHash = "removed" }],
                BeforeHash = i % 2 == 1 ? H : "", AfterHash = i % 2 == 1 ? new string('b', 64) : "",
                BeforeVersion = i % 2 == 1 ? "v1" : "", AfterVersion = i % 2 == 1 ? "v2" : "",
                OldVelocityMs = 850 + i, NewVelocityMs = 860 + i, OldPressureBar = 3800, NewPressureBar = 3900,
            });
        return f;
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static bool HashOk(string s) => s.Length == 0 || (s.Length == 64 && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'));

    static void AssertUsable(DbChangeFile f, string what)
    {
        Assert.NotNull(f.Choices);
        Assert.True(f.Choices.Count <= DbChanges.MaxChoices, what);
        Assert.Equal(f.Choices.Count, f.Choices.Select(c => c.Id).Distinct().Count());
        foreach (var c in f.Choices)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Id), what);
            Assert.Contains(c.Choice, new[] { DbChoice.Pinned, DbChoice.Accepted });
            Assert.NotNull(c.Made); Assert.NotNull(c.Load); Assert.NotNull(c.Load.Path); Assert.NotNull(c.Load.FileName);
            Assert.NotNull(c.Load.Caliber); Assert.NotNull(c.Load.Bullet); Assert.NotNull(c.Load.Powder); Assert.NotNull(c.Load.Fingerprint);
            Assert.True(c.OldVersion >= 0 && c.NewVersion >= 0, what);
            Assert.NotNull(c.Parts);
            Assert.True(c.Parts.Count <= DbChanges.MaxParts, what);
            Assert.Equal(c.Parts.Count, c.Parts.Select(p => p.Table).Distinct().Count());
            foreach (var p in c.Parts)
            {
                Assert.Contains(p.Table, Ogive.Core.DbChange.Tables);
                Assert.NotNull(p.Key); Assert.NotNull(p.Name);
                Assert.True(p.NewHash == "removed" || HashOk(p.NewHash), $"{what}: {p.NewHash}");
            }
            Assert.True(HashOk(c.BeforeHash) && HashOk(c.AfterHash), what);
            Assert.NotNull(c.BeforeVersion); Assert.NotNull(c.AfterVersion);
            foreach (var v in new[] { c.OldVelocityMs, c.NewVelocityMs, c.OldPressureBar, c.NewPressureBar })
                if (v is double d) Assert.True(double.IsFinite(d), what);
        }
    }

    [Fact]
    public void Every_damaged_side_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("dbchanges-fuzz"));
            string file = store.PathOf(DbChanges.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<DbChangeFile> book;
            try { book = DbChanges.Open(store); }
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
            var after = new DbChoice { Id = "after", Load = LoadLinks.Of("/loads/after.grtload", new LoadIdentity("C", "B", "P", "after")), Choice = DbChoice.Accepted };
            Assert.True(book.Change(f => f.Choices.Add(after), out var problem), $"{name}: {problem}");
            var back = store.Read(DbChanges.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Contains(back.Data.Choices, c => c.Id == "after" && c.Choice == DbChoice.Accepted);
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
            var store = new SideStore(TestHome.NewFolder("dbchanges-fuzz-bak"));
            string file = store.PathOf(DbChanges.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = DbChanges.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(4, book.Data.Choices.Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void Values_out_of_range_are_not_kept_and_a_broken_record_keeps_its_good_parts()
    {
        var store = new SideStore(TestHome.NewFolder("dbchanges-fuzz-range"));
        File.WriteAllText(store.PathOf(DbChanges.Name), $$"""
            {"schema":1,"choices":[
              {"id":"a","choice":"maybe","oldVersion":-4,"load":null,"parts":[{"table":"propellant","newHash":"zz"},{"table":"propellant","newHash":"{{H}}"},{"table":"bogus"},null],"beforeHash":"short","oldVelocityMs":850},
              {"id":"a","choice":"accepted","afterHash":"{{H}}","newPressureBar":3900},
              {"id":"b","oldVelocityMs":"fast"},
              "not a choice"
            ]}
            """);
        var book = DbChanges.Open(store);
        AssertUsable(book.Data, "range");
        Assert.NotEqual(SideProblem.None, book.Problem);
        Assert.Equal(2, book.Data.Choices.Count);
        var a = book.Data.Choices[0];
        Assert.Equal("a", a.Id);
        Assert.Equal(DbChoice.Pinned, a.Choice);
        Assert.Equal(0, a.OldVersion);
        Assert.Equal("", a.Load.Path);
        var part = Assert.Single(a.Parts);
        Assert.Equal("", part.NewHash);
        Assert.Equal("", a.BeforeHash);
        Assert.Equal(850, a.OldVelocityMs);
        var second = book.Data.Choices[1];
        Assert.NotEqual("a", second.Id);
        Assert.Equal(H, second.AfterHash);
    }

    [Fact]
    public void The_sheet_opens_on_every_damaged_file_and_says_so_once()
    {
        Loc.Use("en");
        var good = GoodBytes();
        string path = Path.Combine(TestHome.NewFolder("dbchanges-fuzz-load"), "load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        var db = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("dbchanges-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(DbChanges.Name), bytes);
            var problems = new List<string>();
            var vm = new DbChangeViewModel
            {
                Store = () => store, Database = () => db, LoadPaths = () => [path], RunWork = work => Task.FromResult(work()),
                SayProblem = (t, _) => problems.Add(t),
            };
            try
            {
                vm.Open(UnitSet.Metric); vm.SetUnits(UnitSet.Imperial); vm.Relocalize();
                vm.Undo();
                vm.CheckAgain();
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, $"{name}: {string.Join(" | ", problems)}");
            Assert.True(vm.Choices.Count <= DbChangeViewModel.MaxChoicesShown, name);
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
