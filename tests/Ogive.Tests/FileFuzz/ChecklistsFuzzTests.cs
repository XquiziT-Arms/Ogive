using System.Text.Json;
using Ogive.Core.Store;
using Ogive.Features.Card;
using Ogive.Features.Checklists;
using Xunit;
using CL = Ogive.Core.Store.Checklists;

namespace Ogive.Tests.FileFuzz;

/// <summary>A damaged checklists.json never stops Ogive and is never written over. Whatever is on
/// disk, the store reads lists and runs that can be shown, ticked and printed, keeps the damaged file renamed beside it,
/// and what it then writes reads back as a sound file.</summary>
public class ChecklistsFuzzTests
{
    static ChecklistFile Sound()
    {
        var f = new ChecklistFile { Schema = CL.Schema };
        for (int i = 0; i < 3; i++)
        {
            var list = new Checklist
            {
                Id = "list" + i, Name = $"List {i} ünïcode", Kind = i == 1 ? Checklist.Range : Checklist.Loading, Created = "2026-12-0" + (i + 1),
                Steps =
                [
                    new ChecklistStep { Id = "h", Text = "Part", Kind = ChecklistStep.Heading },
                    new ChecklistStep { Id = "p", Text = "Only one powder out", Kind = ChecklistStep.Powder },
                    new ChecklistStep { Id = "s", Text = "Step 漢字" },
                ],
            };
            f.Lists.Add(list);
            var run = CL.StartRun(list, "2026-12-06", LoadLinks.Of($"/loads/load {i}.grtload", new LoadIdentity("6.5 Test", "B", "P", "load " + i)));
            run.Id = "run" + i;
            run.Batch = "Lot " + i;
            run.Notes = "Notes\nline two";
            run.Steps[1].Done = true;
            f.Runs.Add(run);
        }
        return f;
    }

    static byte[] SoundBytes() => JsonSerializer.SerializeToUtf8Bytes(Sound(), SideStore.Json);

    static void AssertUsable(ChecklistFile f, string what)
    {
        Assert.NotNull(f.Lists); Assert.NotNull(f.Runs);
        Assert.Equal(f.Lists.Count, f.Lists.Select(l => l.Id).Distinct().Count());
        Assert.Equal(f.Runs.Count, f.Runs.Select(r => r.Id).Distinct().Count());
        Assert.InRange(f.Lists.Count, 0, CL.MaxLists);
        Assert.InRange(f.Runs.Count, 0, CL.MaxRuns);
        foreach (var l in f.Lists)
        {
            Assert.False(string.IsNullOrWhiteSpace(l.Id), what);
            Assert.NotNull(l.Name); Assert.NotNull(l.Created);
            Assert.True(l.Kind is Checklist.Loading or Checklist.Range, what);
            Assert.InRange(l.Steps.Count, 0, CL.MaxSteps);
            Assert.Equal(l.Steps.Count, l.Steps.Select(s => s.Id).Distinct().Count());
            Assert.All(l.Steps, s => { Assert.NotNull(s.Text); Assert.True(s.Text.Length <= CL.MaxText); Assert.True(s.Kind is ChecklistStep.Step or ChecklistStep.Heading or ChecklistStep.Powder, what); });
            var run = CL.StartRun(l, "2026-12-06", null);
            Assert.Equal(l.Steps.Count, run.Steps.Count);
        }
        foreach (var r in f.Runs)
        {
            Assert.False(string.IsNullOrWhiteSpace(r.Id), what);
            Assert.NotNull(r.List); Assert.NotNull(r.ListName); Assert.NotNull(r.Date); Assert.NotNull(r.Batch); Assert.NotNull(r.Powder); Assert.NotNull(r.Notes);
            Assert.NotNull(r.Load); Assert.NotNull(r.Load.Path); Assert.NotNull(r.Load.Powder);
            Assert.True(r.Kind is Checklist.Loading or Checklist.Range, what);
            Assert.All(r.Steps, s => { Assert.NotNull(s.Text); if (s.Kind == ChecklistStep.Heading) Assert.False(s.Done, what); });
            Assert.InRange(CL.Ticked(r), 0, CL.Tickable(r));
            _ = LoadLinks.FingerprintOf(r.Load);
            _ = CL.RunsFor(f, r.Load);
        }
    }

    [Fact]
    public void Every_damaged_checklists_file_reads_as_something_usable_and_is_kept_beside_it()
    {
        var sound = SoundBytes();
        int damaged = 0, fine = 0;
        foreach (var (name, bytes) in Corpus.Bytes(sound).Concat(Corpus.Json(sound)))
        {
            var store = new SideStore(TestHome.NewFolder("checklists-fuzz"));
            string file = store.PathOf(CL.Name);
            File.WriteAllBytes(file, bytes);
            SideBook<ChecklistFile> book;
            try { book = CL.Open(store); }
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
            // whatever came out writes and reads back as a sound file
            Assert.True(book.Change(f => f.Lists.Add(new Checklist { Id = "after", Name = "after", Steps = [CL.NewStep("x")] }), out var problem), $"{name}: {problem}");
            var back = store.Read(CL.Kind);
            Assert.True(back.Problem == SideProblem.None, $"{name}: what was written reads back as {back.Problem}");
            AssertUsable(back.Data, name);
            Assert.Contains(back.Data.Lists, l => l.Name == "after");
            Assert.True(book.Undo(), name);
        }
        Assert.True(damaged > 40 && fine > 0, $"{damaged} damaged, {fine} fine");
    }

    [Fact]
    public void A_damaged_checklists_file_with_a_sound_bak_always_opens_the_bak_with_the_same_ids()
    {
        var sound = SoundBytes();
        foreach (var (name, bytes) in Corpus.Bytes(sound).Take(20))
        {
            var store = new SideStore(TestHome.NewFolder("checklists-fuzz-bak"));
            string file = store.PathOf(CL.Name);
            File.WriteAllBytes(SideStore.BakOf(file), sound);
            File.WriteAllBytes(file, bytes);
            var book = CL.Open(store);
            if (book.Problem == SideProblem.None) continue;   // the damage left valid JSON
            Assert.Equal(SideProblem.FromBak, book.Problem);
            Assert.Equal(["list0", "list1", "list2"], book.Data.Lists.Select(l => l.Id));
            Assert.Equal(["run0", "run1", "run2"], book.Data.Runs.Select(r => r.Id));
            Assert.Equal(sound, File.ReadAllBytes(SideStore.BakOf(file)));
        }
    }

    [Fact]
    public void Every_damaged_file_that_reads_opens_in_the_sheet_and_prints_without_throwing()
    {
        var sound = SoundBytes();
        foreach (var (name, bytes) in Corpus.Json(sound).Take(60))
        {
            var store = new SideStore(TestHome.NewFolder("checklists-fuzz-sheet"));
            File.WriteAllBytes(store.PathOf(CL.Name), bytes);
            var vm = new ChecklistsViewModel { Store = () => store, Post = a => a(), Today = () => new DateOnly(2026, 12, 6) };
            vm.Open(null, CardPaper.A4);
            if (vm.Sheet() is { Rows.Count: > 0 } list) _ = ChecklistPdf.Pages(list, CardPaper.A4);
            vm.ShowRunsTab();
            if (vm.Sheet() is { Rows.Count: > 0 } run) _ = ChecklistPdf.Pages(run, CardPaper.Letter);
            foreach (var r in vm.RunSteps.Where(r => r.IsTickable).Take(2)) r.Done = !r.Done;
            vm.Close();
            Assert.False(vm.IsOpen, name);
        }
    }
}
