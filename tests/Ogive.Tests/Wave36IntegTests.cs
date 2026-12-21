using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Editing;
using Ogive.Core.Store;
using Ogive.Features.Typo;
using Xunit;

namespace Ogive.Tests;

/// <summary>Patterns in your data, the typo check, moving in and editing joined to the 4.4 tree.
/// A typo mark is a write like any other sheet's: it takes an undo step (the sheet's own buttons and the edit history), and
/// a typo-checks.json changed outside Ogive is kept beside before a mark is written. The marks are the user's own judgement
/// of their own load and stay home: a backup holds them, a bundle never does. Drafts and the copies kept of files changed
/// outside are never in a backup, a bundle or the package.</summary>
[Collection("Language")]
public class Wave36IntegTests
{
    static string RepoRoot([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    static int _copies;

    static string CopyOf()
    {
        string path = Path.Combine(TestHome.NewFolder("w36i-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return path;
    }

    /// <summary>A saved copy of the example with its charge ten times over (one typo flag), and a typo sheet on its own store.</summary>
    static (LoadSession Session, TypoViewModel Vm, SideStore Store, string Path) Flagged()
    {
        string path = CopyOf();
        using (var s = LoadSession.Open(path))
        {
            s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 10);
            s.Save(path);
        }
        var again = LoadSession.Open(path);
        var store = new SideStore(TestHome.NewFolder("w36i-typo"));
        var vm = new TypoViewModel { CurrentLoad = () => again, Store = () => store, Today = () => new DateOnly(2026, 12, 7) };
        vm.Refresh(again.RunNow());
        vm.OpenSheet(UnitSet.Metric);
        Assert.Equal(1, vm.Count);
        return (again, vm, store, path);
    }

    // ── undo and the outside-change guard ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_typo_mark_is_an_undo_step_on_the_sheet_and_never_touches_the_load()
    {
        var (s, vm, _, path) = Flagged();
        using var _s = s;
        byte[] before = File.ReadAllBytes(path);
        string snap = s.Doc.Snapshot().ToString();
        Assert.False(vm.CanUndo);
        vm.Mark(vm.Open[0], true);
        Assert.Equal((0, 1), (vm.Count, vm.Checked.Count));
        Assert.True(vm.CanUndo);
        Assert.NotNull(vm.EditSteps);
        Assert.Single(vm.EditSteps!.DoneSteps);
        Assert.Equal(TypoChecks.Name, vm.EditSteps.KindName);

        vm.Undo();
        Assert.Equal((1, 0), (vm.Count, vm.Checked.Count));
        Assert.True(vm.CanRedo);
        vm.Redo();
        Assert.Equal((0, 1), (vm.Count, vm.Checked.Count));
        Assert.Equal(snap, s.Doc.Snapshot().ToString());
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void The_edit_history_lists_the_typo_marks_and_takes_them_back()
    {
        var shell = TestHome.Shell();
        using var _shell = shell;
        var store = new SideStore(TestHome.NewFolder("w36i-shell-typo"));
        shell.Typo.Store = () => store;
        string path = CopyOf();
        using (var s = LoadSession.Open(path))
        {
            s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 10);
            s.Save(path);
        }
        Assert.True(shell.OpenPath(path));
        shell.OpenTypo();
        shell.Typo.Refresh(shell.Session!.RunNow());
        var item = Assert.Single(shell.Typo.Open);
        shell.Typo.Mark(item, true);
        Assert.Single(shell.Typo.Checked);
        shell.Typo.Close();

        var owner = Assert.Single(shell.EditOwners(), o => o.Key == "side:" + TypoChecks.Name);
        Assert.Equal(Loc.T("Typo.Title"), owner.Name);
        owner.Undo();   // the sheet is closed: the file's own step
        var book = TypoChecks.Open(store);
        Assert.DoesNotContain(book.Data.Loads, l => l.Marks.Count > 0);
    }

    [Fact]
    public void A_typo_checks_file_changed_outside_is_kept_beside_before_a_mark_is_written()
    {
        var (s, vm, store, _) = Flagged();
        using var _s = s;
        vm.Mark(vm.Open[0], true);
        string file = store.PathOf(TypoChecks.Name);
        string outside = File.ReadAllText(file) + "\n";
        File.WriteAllText(file, outside);
        vm.Mark(vm.Checked[0], false);
        var copy = Assert.Single(Directory.GetFiles(store.Folder, TypoChecks.Name + ".json.outside-*"));
        Assert.Equal(outside, File.ReadAllText(copy));
    }

    // ── what stays home ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_bundle_never_carries_typo_marks_drafts_or_outside_copies_and_a_backup_holds_only_the_marks()
    {
        var (s, vm, store, path) = Flagged();
        using var _s = s;
        vm.Mark(vm.Open[0], true);
        Assert.True(File.Exists(store.PathOf(TypoChecks.Name)));
        File.WriteAllText(store.PathOf(TypoChecks.Name) + ".outside-20261207-101010", "{}");
        Directory.CreateDirectory(Path.Combine(store.Folder, "drafts"));
        File.WriteAllText(Path.Combine(store.Folder, "drafts", "sheets.json"), "{}");

        var c = Bundles.Gather(store, File.ReadAllBytes(path), path, LoadLinks.Read(path)!);
        string bundle = Path.Combine(TestHome.NewFolder("w36i-bundle"), "B" + Bundles.Extension);
        Bundles.Write(c, bundle);
        using (var zip = ZipFile.OpenRead(bundle))
        {
            var names = zip.Entries.Select(e => e.FullName).ToList();
            Assert.DoesNotContain(names, n => n.Contains(TypoChecks.Name, StringComparison.Ordinal) || n.Contains("drafts", StringComparison.Ordinal)
                || n.Contains(".outside-", StringComparison.Ordinal));
        }

        string? made = Backups.Make(store, new DateTime(2026, 12, 7, 9, 0, 0));
        Assert.NotNull(made);
        var held = Backups.Check(made!, out var problem);
        Assert.True(held != null, problem);
        var heldNames = held!.Select(h => h.Name).ToList();
        Assert.Contains(TypoChecks.Name + ".json", heldNames);
        Assert.DoesNotContain(heldNames, n => n.Contains("drafts", StringComparison.Ordinal) || n.Contains(".outside-", StringComparison.Ordinal));
    }

    // ── words ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The count placeholders of a value: those after a label and its colon ("Loads: {0}", "Loads: {0} of {1}",
    /// "Loads: at least {0}").</summary>
    internal static HashSet<char> CountPlaceholders(string en)
    {
        var at = new HashSet<char>();
        foreach (Match m in Regex.Matches(en, @"\p{L}: (?:at least |more than )?\{(\d)\}(?: of \{(\d)\})?"))
            for (int g = 1; g < m.Groups.Count; g++)
                if (m.Groups[g].Success) at.Add(m.Groups[g].Value[0]);
        return at;
    }

    /// <summary>The moving-in wizard's counts were "{0} loads in {1}" in 20 languages; every count of the four new sheets
    /// (and the drafts offer) is in the colon form in all 27 languages, and none is followed by a counted noun.</summary>
    [Fact]
    public void Counts_in_insights_the_typo_check_moving_in_and_editing_are_in_the_colon_form_in_every_language()
    {
        var all = Review170WordsTests.Languages();
        string[] prefixes = ["Insights.", "Typo.", "MoveIn.", "Editing.", "WhatIf.", "Drafts.",
            // The count lines of the sheets
            "GroupStats.", "Suppressor.", "Equip.", "Optics.", "Lots.", "Paper.", "Season.", "RangeHands.", "Weather.", "Cost."];
        // "90 % interval: {0} to {1} {2}" holds values with their unit, not counts
        var counts = all["en"].Where(e => prefixes.Any(p => e.Key.StartsWith(p, StringComparison.Ordinal)))
            .Where(e => !e.Key.EndsWith("Interval", StringComparison.Ordinal))
            .Select(e => (e.Key, At: CountPlaceholders(e.Value))).Where(e => e.At.Count > 0).ToList();
        foreach (string k in new[] { "MoveIn.Found.Loads", "MoveIn.Left.LoadsThere", "MoveIn.Done.Copied", "MoveIn.Found.Powders" })
            Assert.Contains(counts, c => c.Key == k);
        var bad = new List<string>();
        foreach (var (lang, s) in all)
            foreach (var (k, at) in counts)
                foreach (var hit in Review170WordsTests.CountNouns(k, s[k]))
                    if (at.Contains(hit[1]))
                        bad.Add($"{lang} {k}: {hit}");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void The_package_never_holds_typo_marks_drafts_outside_copies_or_move_in_copies()
    {
        string script = File.ReadAllText(Path.Combine(RepoRoot(), "packaging", "package.sh"));
        var line = script.Split('\n').First(l => l.Contains("brass-lots") && l.Contains("grep"));
        var re = new Regex(Regex.Match(line, @"'([^']*brass-lots[^']*)'").Groups[1].Value, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        foreach (string bad in new[] { "Ogive/typo-checks.json", "Ogive/typo-checks.json.bak", "Ogive/drafts/sheets.json",
                     "Ogive/drafts/0123456789abcdef0123456789abcdef.grtload", "Ogive/rifles.json.outside-20261207-101010",
                     "Ogive/lots.json.outside-20261207-101010-2",
                     // move-in copies
                     "Ogive/Moved in 2026-12-07 1010/UserData/caliber.xml", "Ogive/UserData/propellant.xml", "Ogive/bnp1-powders.json",
                     "Ogive/session.json", "Ogive/gun.xml", "Ogive/projectile.xml" })
            Assert.Matches(re, bad);
        foreach (string good in new[] { "Ogive/Lang/en.json", "Ogive/Ogive.dll", "Ogive/Ogive.runtimeconfig.json", "Ogive/Ogive.deps.json", "Ogive/Loads/" })
            Assert.DoesNotMatch(re, good);
    }
}
