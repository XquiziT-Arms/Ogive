using System.Text.Json;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Find;
using Xunit;
using FindSearch = Ogive.Core.Find;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged find.json never stops Ogive and is never written over: the store reads something
/// usable (one mark per record, tags clean and unique, colours known, filter ids unique), keeps the damaged file beside it,
/// and the sheet opens and labels on it. A damaged side file of any other sheet never stops the index either, and the index
/// never writes a byte to any of them.</summary>
public class FindFuzzTests
{
    static FindFile Good()
    {
        var f = new FindFile { Schema = FindMarks.Schema };
        for (int i = 0; i < 4; i++)
        {
            f.Marks.Add(new FindMark { Sheet = "rifles", Id = "r" + i, Tags = ["ünïcode tag " + i, "club"], Colour = FindMarks.Colours[i], Archived = i == 2, ArchivedOn = i == 2 ? "2026-12-01" : "" });
            f.Filters.Add(new SavedFilter { Id = "f" + i, Name = "Filter " + i, Query = "varget " + i, Sheets = ["rifles"], Tag = "club", Colour = FindMarks.Red, From = "2025-01-01", To = "2026-12-31" });
        }
        return f;
    }

    /// <summary>Each case's folder goes when it is done: they all sit in the one test folder, which other tests search
    /// (Find it again looks in the folder above a load, up to <see cref="LoadLinks.MaxFiles"/> files).</summary>
    internal static void Drop(string folder)
    {
        try { Directory.Delete(folder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static byte[] GoodBytes() => JsonSerializer.SerializeToUtf8Bytes(Good(), SideStore.Json);

    static void AssertUsable(FindFile f, string what)
    {
        Assert.NotNull(f.Marks); Assert.NotNull(f.Filters);
        Assert.True(f.Marks.Count <= FindMarks.MaxMarks && f.Filters.Count <= FindMarks.MaxFilters, what);
        Assert.Equal(f.Marks.Count, f.Marks.Select(m => (m.Sheet, m.Id)).Distinct().Count());
        foreach (var m in f.Marks)
        {
            Assert.False(string.IsNullOrEmpty(m.Sheet) || string.IsNullOrEmpty(m.Id), what);
            Assert.NotNull(m.Tags); Assert.NotNull(m.Colour); Assert.NotNull(m.ArchivedOn);
            Assert.True(m.Tags.Count <= FindMarks.MaxTags, what);
            Assert.All(m.Tags, t => Assert.True(t.Length is > 0 and <= FindMarks.MaxTagLength && t == FindMarks.CleanTag(t), what));
            Assert.Equal(m.Tags.Count, m.Tags.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.True(m.Colour.Length == 0 || FindMarks.Colours.Contains(m.Colour), what);
            Assert.True(m.Tags.Count > 0 || m.Colour.Length > 0 || m.Archived, what);
        }
        Assert.Equal(f.Filters.Count, f.Filters.Select(x => x.Id).Distinct().Count());
        foreach (var s in f.Filters)
        {
            Assert.False(string.IsNullOrWhiteSpace(s.Id) || string.IsNullOrWhiteSpace(s.Name), what);
            Assert.NotNull(s.Query); Assert.NotNull(s.Sheets); Assert.NotNull(s.Tag); Assert.NotNull(s.Colour); Assert.NotNull(s.From); Assert.NotNull(s.To);
            Assert.True(s.Name.Length <= FindMarks.MaxNameLength && s.Query.Length <= FindMarks.MaxQueryLength, what);
            Assert.True(s.Colour.Length == 0 || FindMarks.Colours.Contains(s.Colour), what);
            Assert.True(s.From.Length == 0 || EntryDates.Parse(s.From) != null, what);
        }
    }

    [Fact]
    public void Every_damaged_find_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var good = GoodBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(good).Concat(Corpus.Json(good)))
        {
            var store = new SideStore(TestHome.NewFolder("find-fuzz"));
            string file = store.PathOf(FindMarks.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<FindFile> book;
            try { book = FindMarks.Open(store); }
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
            Assert.True(book.Change(f => f.Marks.Add(new FindMark { Sheet = "matches", Id = "after", Tags = ["after"] }), out var problem), $"{name}: {problem}");
            var back = store.Read(FindMarks.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Contains(back.Data.Marks, m => m.Id == "after");
            Assert.True(book.Undo(), name);
            _ = FindMarks.IsArchived(store, "rifles", "r2");
            Drop(store.Folder);
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void A_damaged_find_file_with_a_good_bak_always_opens_the_bak()
    {
        var good = GoodBytes();
        foreach (var (name, bytes) in Corpus.Bytes(good).Take(20))
        {
            var store = new SideStore(TestHome.NewFolder("find-fuzz-bak"));
            string file = store.PathOf(FindMarks.Name);
            File.WriteAllBytes(SideStore.BakOf(file), good);
            File.WriteAllBytes(file, bytes);
            var book = FindMarks.Open(store);
            if (book.Problem == SideProblem.None) { Drop(store.Folder); continue; }   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(4, book.Data.Marks.Count);
            Assert.Equal(4, book.Data.Filters.Count);
            Assert.Equal(good, File.ReadAllBytes(SideStore.BakOf(file)));
            Drop(store.Folder);
        }
    }

    /// <summary>The index reads every other sheet's file as it is on disk, damaged or not, without a throw and without
    /// writing: a file it cannot read is named, the rest is still searched.</summary>
    [Fact]
    public void A_damaged_side_file_of_any_sheet_never_stops_the_index_and_is_never_written()
    {
        var rifles = new RifleFile { Schema = Rifles.Schema, Rifles = [new Rifle { Id = "r1", Name = "Made-up rifle", Notes = "bedded",
            Barrels = [new Barrel { Id = "b1", Name = "Barrel", Events = [new BarrelEvent { Id = "e1", Date = "2026-01-02", Note = "ladder" }] }] }] };
        var good = JsonSerializer.SerializeToUtf8Bytes(rifles, SideStore.Json);
        int cases = 0;
        foreach (var target in FindSearch.SideNames)
            foreach (var (name, bytes) in Corpus.Bytes(good, 6).Concat(Corpus.Json(good).Take(target == Rifles.Name ? 1000 : 8)))
            {
                var store = new SideStore(TestHome.NewFolder("find-fuzz-index"));
                File.WriteAllBytes(store.PathOf(target), bytes);
                if (target != Rifles.Name) File.WriteAllBytes(store.PathOf(Rifles.Name), good);
                var before = Directory.GetFiles(store.Folder).ToDictionary(f => f, File.ReadAllBytes);
                FindIndex index;
                try { index = FindIndex.Build(store, null, TestContext.Current.CancellationToken); }
                catch (Exception e) { Assert.Fail($"{target} {name}: the index threw {e.GetType().Name}: {e.Message}"); return; }
                try
                {
                    _ = FindSearch.Search(index, "ladder bedded");
                    _ = FindSearch.Timeline(FindSearch.Search(index, "", new FindFilter(From: "2020-01-01")));
                }
                catch (Exception e) { Assert.Fail($"{target} {name}: the search threw {e.GetType().Name}: {e.Message}"); return; }
                Assert.All(index.Records, r => Assert.False(string.IsNullOrEmpty(r.Id) || r.Title == null || r.Date == null, $"{target} {name}"));
                Assert.All(index.Records, r => Assert.True(r.Date.Length == 0 || EntryDates.Parse(r.Date) != null, $"{target} {name}: {r.Date}"));
                if (target != Rifles.Name) Assert.Contains(index.Records, r => r is { Sheet: "rifles", Id: "e1" });
                var after = Directory.GetFiles(store.Folder).ToDictionary(f => f, File.ReadAllBytes);
                Assert.Equal(before.Keys.Order(), after.Keys.Order());
                foreach (var (f, b) in before) Assert.True(b.AsSpan().SequenceEqual(after[f]), $"{target} {name}: {Path.GetFileName(f)} written");
                cases++;
                Drop(store.Folder);
            }
        Assert.True(cases > 400, cases + " cases");
    }

    [Fact]
    public void The_sheet_opens_and_labels_on_every_damaged_find_file_and_says_so_once()
    {
        var good = GoodBytes();
        var rifles = JsonSerializer.SerializeToUtf8Bytes(new RifleFile { Schema = Rifles.Schema, Rifles = [new Rifle { Id = "r1", Name = "Made-up rifle" }, new Rifle { Id = "r2", Name = "Second" }] }, SideStore.Json);
        foreach (var (name, bytes) in Corpus.Json(good).Take(30))
        {
            var store = new SideStore(TestHome.NewFolder("find-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(FindMarks.Name), bytes);
            File.WriteAllBytes(store.PathOf(Rifles.Name), rifles);
            var problems = new List<string>();
            var vm = new FindViewModel { Store = () => store, RunWork = w => Task.FromResult(w()), Today = () => new DateOnly(2026, 12, 7), SayProblem = (t, _) => problems.Add(t) };
            try
            {
                vm.Open(UnitSet.Metric);
                vm.WithArchived = true;
                foreach (var saved in vm.Saved.ToList()) vm.ApplyFilter(saved);
                vm.ClearFilters();
                vm.WithArchived = true;
                vm.Select(vm.Rows.First(r => r.Hit.Id == "r1"));
                vm.NewTag = "fuzz";
                vm.AddTag();
                vm.SetColour(FindMarks.Green);
                vm.ToggleArchive();
                vm.FilterName = "after";
                vm.SaveFilter();
                vm.ShowTimeline();
                vm.Undo();
                vm.Redo();
            }
            catch (Exception e) { Assert.Fail($"{name}: the sheet threw {e.GetType().Name}: {e.Message}"); return; }
            Assert.True(vm.IsOpen, name);
            Assert.True(problems.Count <= 1, name);
            AssertUsable(store.Read(FindMarks.Kind).Data, name);
            vm.Close();
            Assert.False(vm.IsOpen, name);
            Drop(store.Folder);
        }
    }
}
