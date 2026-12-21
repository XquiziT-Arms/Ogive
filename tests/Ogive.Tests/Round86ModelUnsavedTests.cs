using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Core.Editing;
using Ogive.Core.Store;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>With "Model applies to: This tab only" a load's model switched by the user counts as unsaved, so it is
/// not lost without a word; opening a load never does, and All load tabs never does.</summary>
public sealed class Round86ModelUnsavedTests
{
    static string Copy(string name, ModelChoice? own = null, int example = 0)
    {
        var doc = GrtLoadFile.Open(GmpLoads.Path_(GmpLoads.Examples[example]));
        if (own != null) LoadModel.WriteQuiet(doc, own);
        string path = Path.Combine(TestHome.NewFolder("r86"), name + ".grtload");
        GrtLoadFile.Save(doc, path);
        return path;
    }

    static ShellViewModel PerTab()
    {
        var shell = TestHome.Shell();
        shell.ModelPerTab = true;
        return shell;
    }

    static ModelChoice? OnDisk(string path) => LoadModel.Read(GrtLoadFile.Open(path).Snapshot());

    [Fact]
    public void Switching_the_model_marks_the_load_unsaved_and_switching_back_clears_it()
    {
        using var shell = PerTab();
        Assert.True(shell.OpenPath(Copy("switch")));
        var tab = shell.ActiveTab!;
        Assert.False(tab.Changed);

        shell.Bnp1 = true;
        Assert.True(tab.Session.Changed);
        Assert.True(tab.Changed);      // the dot on the tab
        Assert.True(shell.Changed);    // and in the title
        Assert.True(shell.AnyChanged);
        Assert.Contains(Loc.F("Shell.UnsavedChanges", tab.Title), tab.SpokenName);
        Assert.False(tab.Session.CanUndo);   // no undo step: the switch itself goes back

        shell.Bnp1 = false;
        Assert.False(tab.Changed);
        Assert.False(shell.Changed);
    }

    [Fact]
    public void Kolbes_options_count_too_but_not_while_Gordons_model_runs()
    {
        using var shell = PerTab();
        Assert.True(shell.OpenPath(Copy("options", new(InteriorModel.Bnp1, false, 0.5, true))));
        Assert.False(shell.Changed);
        shell.HeatLoss = 0.25;
        Assert.True(shell.Changed);
        shell.HeatLoss = 0.5;
        Assert.False(shell.Changed);
        shell.Compare = true;
        Assert.True(shell.Changed);
        shell.Compare = false;
        Assert.False(shell.Changed);

        Assert.True(shell.OpenPath(Copy("gordon", new(InteriorModel.Grt))));
        shell.Bnp1 = true;
        shell.HeatLoss = 0.25;
        shell.Bnp1 = false;
        Assert.False(shell.Changed);
    }

    [Fact]
    public async Task Saving_keeps_the_model_clears_the_mark_and_the_load_opens_in_it_again()
    {
        string path = Copy("save");
        using (var shell = PerTab())
        {
            Assert.True(shell.OpenPath(path));
            shell.Bnp1 = true;
            await shell.SaveAsync();
            Assert.False(shell.Changed);
            Assert.Equal(InteriorModel.Bnp1, OnDisk(path)!.Model);
            shell.Bnp1 = false;   // measured against the save, not the opening
            Assert.True(shell.Changed);
        }
        using var next = PerTab();
        Assert.True(next.OpenPath(path));
        Assert.True(next.Bnp1);
        Assert.True(next.Settings.Model == InteriorModel.Grt);
        Assert.Equal(Loc.T("W79Model.TagKolbe"), next.ActiveTab!.ModelTag);
        Assert.False(next.Changed);
    }

    [Fact]
    public void A_save_that_fails_leaves_the_mark()
    {
        using var shell = PerTab();
        Assert.True(shell.OpenPath(Copy("fails")));
        shell.Bnp1 = true;
        var session = shell.Session!;
        Assert.ThrowsAny<Exception>(() => session.Save(Path.Combine(TestHome.NewFolder("r86-none"), "no such folder", "x.grtload")));
        Assert.True(session.Changed);
    }

    [Fact]
    public void Undo_and_redo_leave_the_tabs_model_in_the_load()
    {
        string path = Copy("undo");
        using var shell = PerTab();
        Assert.True(shell.OpenPath(path));
        var session = shell.Session!;
        double charge = session.GetBase(Fields.Charge);
        session.SetBase(Fields.Charge, charge * 0.97);
        shell.Bnp1 = true;
        session.Undo();   // the document goes back to before the switch; the tab still runs Kolbe's
        Assert.Equal(charge, session.GetBase(Fields.Charge), 12);
        Assert.Equal(InteriorModel.Bnp1, LoadModel.Read(session.Doc.Snapshot())!.Model);
        Assert.True(session.Changed);
        session.Redo();
        Assert.Equal(InteriorModel.Bnp1, LoadModel.Read(session.Doc.Snapshot())!.Model);
        session.Undo();
        session.Save(path);
        Assert.False(session.Changed);
        Assert.Equal(InteriorModel.Bnp1, OnDisk(path)!.Model);
    }

    [Fact]
    public void Opening_never_marks_a_load_nor_does_a_switch_with_All_load_tabs()
    {
        using var shell = PerTab();
        Assert.True(shell.OpenPath(Copy("a")));
        shell.Bnp1 = true;
        Assert.True(shell.OpenPath(Copy("b", example: 1)));   // takes the panel's model
        Assert.True(shell.Bnp1);
        Assert.False(shell.Changed);
        Assert.True(shell.OpenPath(Copy("c", new(InteriorModel.Grt), 2)));   // its own
        Assert.False(shell.Bnp1);
        Assert.False(shell.Changed);

        using var all = TestHome.Shell();
        all.ModelPerTab = false;   // All load tabs is chosen: This tab only is the default
        Assert.True(all.OpenPath(Copy("d")));
        all.Bnp1 = true;
        Assert.False(all.AnyChanged);
        Assert.Null(all.Session!.KeptModel);
    }

    [Fact]
    public void Turning_This_tab_only_on_marks_only_the_load_in_front_and_only_when_its_file_keeps_another_model()
    {
        using var shell = TestHome.Shell();
        shell.ModelPerTab = false;   // All load tabs first, then This tab only is turned on below
        string own = Copy("own", new(InteriorModel.Bnp1));
        shell.OpenPaths([Copy("behind"), own]);
        shell.ModelPerTab = true;   // in Gordon's, and the file says Kolbe's
        Assert.True(shell.ActiveTab!.Changed);
        Assert.False(shell.Tabs[0].Changed);
        shell.ModelPerTab = false;
        Assert.False(shell.AnyChanged);
        Assert.False(shell.Changed);

        using var plain = TestHome.Shell();
        plain.ModelPerTab = false;
        Assert.True(plain.OpenPath(Copy("plain")));
        plain.ModelPerTab = true;   // Gordon's is what a file without a model opens in
        Assert.False(plain.Changed);
        plain.ModelPerTab = false;
        plain.Bnp1 = true;
        plain.ModelPerTab = true;   // Kolbe's first, then This tab only: the same choice in the other order
        Assert.True(plain.Changed);
    }

    [Fact]
    public async Task Closing_asks_and_a_new_load_without_edits_does_not()
    {
        string path = Copy("close");
        using var shell = PerTab();
        Assert.True(shell.OpenPath(path));
        shell.Bnp1 = true;
        var closing = shell.CloseTabAsync();
        Assert.True(shell.ConfirmOpen);
        shell.Answer("primary");   // Save
        Assert.True(await closing);
        Assert.Equal(InteriorModel.Bnp1, OnDisk(path)!.Model);

        await shell.NewLoadAsync();
        shell.Bnp1 = !shell.Bnp1;
        Assert.False(shell.Changed);   // nothing is lost with it
        Assert.True(await shell.CloseTabAsync());
        Assert.False(shell.ConfirmOpen);
    }

    [Fact]
    public void A_recovered_draft_runs_in_the_model_it_kept()
    {
        string drafts = TestHome.NewFolder("r86-drafts"), path = Copy("draft");
        using var first = PerTab();
        first.DraftsFolder = drafts;
        first.ReadLastRun();
        Assert.True(first.OpenPath(path));
        first.Bnp1 = true;
        first.WriteDraftsNow();
        Assert.Single(Drafts.List(drafts));

        using var next = PerTab();
        next.DraftsFolder = drafts;
        next.ReadLastRun();
        next.RecoverDrafts(Drafts.List(drafts), []);
        var tab = Assert.Single(next.Tabs);
        Assert.Equal(InteriorModel.Bnp1, tab.Session.Settings.Model);
        Assert.True(next.Bnp1);
        Assert.True(tab.HasModelTag);
        Assert.True(tab.Changed);
    }

    [Fact]
    public void A_file_put_back_over_an_open_load_brings_its_own_model()
    {
        string path = Copy("restored");
        using var shell = PerTab();
        Assert.True(shell.OpenPath(path));
        shell.Bnp1 = true;
        File.Copy(Copy("older", new(InteriorModel.Grt)), path, overwrite: true);
        shell.OpenYourData(Ogive.Features.YourData.YourDataViewModel.HistoryTab);
        shell.YourData.FileReplaced!(path);
        Assert.False(shell.Bnp1);
        Assert.Equal(InteriorModel.Grt, shell.Session!.Settings.Model);
        Assert.False(shell.Changed);
        shell.Bnp1 = true;
        Assert.True(shell.Changed);
    }

    [Fact]
    public void A_what_if_copy_kept_gives_its_load_the_model_it_was_switched_to()
    {
        using var shell = PerTab();
        Assert.True(shell.OpenPath(Copy("what-if")));
        var load = shell.ActiveTab!;
        shell.StartWhatIf();
        Assert.False(shell.Changed);
        shell.Bnp1 = true;
        Assert.True(shell.Changed);
        Assert.Equal(InteriorModel.Grt, load.Session.Settings.Model);
        shell.KeepWhatIf();
        Assert.Same(load, shell.ActiveTab);
        Assert.True(shell.Bnp1);
        Assert.Equal(InteriorModel.Bnp1, load.Session.Settings.Model);
        Assert.True(load.Changed);

        // a copy not switched leaves the load's model alone, even one switched meanwhile
        shell.StartWhatIf();
        shell.Session!.SetBase(Fields.Charge, shell.Session.GetBase(Fields.Charge) * 0.97);
        shell.Session.Doc.Set("propellant", "pname", "Ogive r86");
        var copy = shell.ActiveTab!;
        shell.Activate(load);
        shell.Bnp1 = false;
        shell.Activate(copy);
        shell.KeepWhatIf();
        Assert.False(shell.Bnp1);
        Assert.Equal(InteriorModel.Grt, LoadModel.Read(load.Session.Doc.Snapshot())!.Model);
    }
}
