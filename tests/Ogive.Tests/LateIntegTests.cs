using Grt.Core;
using Ogive.Core;
using Ogive.Core.Editing;
using Ogive.Core.Store;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>The undo, history, drafts and outside-change guard reach the
/// late rounds' sheets; Find never lists drafts; the palette holds the editing, typo, insights and moving-in lines;
/// moving in never takes Ogive's own data folder for a setup to copy.</summary>
[Collection("Language")]   // Loc.Use, like Round38EditingTests
public class LateIntegTests
{
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));

    static ShellViewModel Shell()
    {
        var prefs = Prefs.Load(Path.Combine(TestHome.NewFolder("li-prefs"), "prefs.json"));
        var shell = new ShellViewModel(prefs, NoLibrary, TestHome.NewFolder("li-loads"), new UserDb(TestHome.NewFolder("li-userdb")));
        shell.DraftsFolder = TestHome.NewFolder("li-drafts");
        return shell;
    }

    [Fact]
    public void Find_never_lists_a_draft_as_a_load()
    {
        string loads = TestHome.NewFolder("li-find");
        string drafts = Path.Combine(loads, "drafts");
        Directory.CreateDirectory(drafts);
        string real = Path.Combine(loads, "real.grtload"), draft = Path.Combine(drafts, "d1.grtload");
        File.WriteAllText(real, "<x/>");
        File.WriteAllText(draft, "<x/>");
        var found = ShellViewModel.FindPaths(loads, [draft, real], drafts);
        Assert.Contains(Path.GetFullPath(real), found.Select(Path.GetFullPath));
        Assert.DoesNotContain(found, p => Path.GetFullPath(p).StartsWith(Path.GetFullPath(drafts), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_late_sheet_takes_its_edits_in_the_edit_history()
    {
        Loc.Use("en");
        using var shell = Shell();
        var store = new SideStore(TestHome.NewFolder("li-optics"));
        shell.Optics.Store = () => store;
        shell.OpenOptics();
        Assert.DoesNotContain(shell.EditOwners(), o => o.Key == "side:" + OpticsStore.Kind.Name);
        shell.Optics.NewScope();
        Assert.Single(shell.Optics.Scopes);
        var owner = Assert.Single(shell.EditOwners(), o => o.Key == "side:" + OpticsStore.Kind.Name);
        Assert.Equal(Loc.T("Optics.Title"), owner.Name);
        owner.Undo();
        Assert.Empty(shell.Optics.Scopes);
        owner.Redo();
        Assert.Single(shell.Optics.Scopes);
    }

    [Fact]
    public void The_late_sheets_keep_drafts()
    {
        using var shell = Shell();
        var keys = shell.DraftSheets().Select(d => d.Key).ToHashSet();
        foreach (var k in new[] { "traces", "groupstats", "cast", "handguns", "weather", "optics", "checklists", "suppressor", "match" })
            Assert.Contains(k, keys);
    }

    [Fact]
    public void The_box_holds_the_editing_typo_insights_and_moving_in_lines()
    {
        Loc.Use("en");
        using var shell = Shell();
        var lines = shell.Commands.Lines().ToList();
        var ids = lines.Select(l => l.Item.Id).ToHashSet();
        var titles = lines.Select(l => l.Item.Title).ToHashSet();
        foreach (var key in new[] { "Editing.Action.History", "Typo.Title", "Insights.Title", "MoveIn.Action" })
            Assert.Contains(Loc.T(key), titles);
        // undo and redo are commands of a load: there with one open
        shell.OpenPath(CopyOfLoad());
        ids = shell.Commands.Lines().Select(l => l.Item.Id).ToHashSet();
        Assert.Contains("undo", ids);
        Assert.Contains("redo", ids);
        Assert.Contains(shell.Commands.Lines(), l => l.Item.Title == Loc.T("WhatIf.Start"));
    }

    [Fact]
    public void A_typo_still_puts_the_theme_command_first_with_recent_commands_in_the_list()
    {
        // late merge: the detail search must not lift a recent command over a typo of a title
        Loc.Use("en");
        using var shell = Shell();
        shell.Prefs.RecentCommands.InsertRange(0, ["card", "ladder"]);
        shell.ShowPalette();
        shell.Palette.Query = "drak thme";
        Assert.True(shell.Palette.Items.FirstOrDefault()?.Id == "theme", string.Join(" | ", shell.Palette.Items.Take(4).Select(i => $"{i.Id}: {i.Title}")));
    }

    [Fact]
    public void Drafts_and_side_files_live_in_the_profile_in_use()
    {
        // a profile switch restarts Ogive, so drafts, typo marks and every side file follow AppPaths.DataFolder, and the
        // edit history (kept in memory) starts empty in each profile
        Assert.Equal(Path.Combine(AppPaths.DataFolder, "drafts"), Drafts.Folder);
        Assert.Equal(AppPaths.DataFolder, new SideStore().Folder);
    }

    [Fact]
    public void Moving_in_never_takes_an_Ogive_data_folder_for_a_setup()
    {
        string data = TestHome.NewFolder("li-movein");
        foreach (var k in SideKinds.All) File.WriteAllText(Path.Combine(data, k.FileName), "{}");
        File.WriteAllText(Path.Combine(data, "prefs.json"), "{}");
        File.WriteAllText(Path.Combine(data, "profiles.json"), "{}");
        Directory.CreateDirectory(Path.Combine(data, "drafts"));
        Assert.Null(MoveIn.Classify(data));
    }

    static int _copies;
    static string CopyOfLoad()
    {
        string path = Path.Combine(TestHome.NewFolder("li-load"), $"li load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return path;
    }
}
