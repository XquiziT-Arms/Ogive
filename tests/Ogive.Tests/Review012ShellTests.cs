using System.Reflection;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>New entry saves the load it was opened on (I1), quitting waits for a card being written
/// (I5), the quit question saves the tab it asked about (N3), a busy card says so (N6), and damaged prefs no longer
/// stop the first-run tour (N16).</summary>
public class Review012ShellTests
{
    static string Copy(int i)
    {
        string to = Path.Combine(TestHome.NewFolder("review012"), $"load {i}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[i]), to);
        return to;
    }

    static void Change(LoadSession s) => s.SetBase(Fields.Charge, s.GetBase(Fields.Charge) * 0.98);

    static void SetCardWork(ShellViewModel shell, Task work) =>
        typeof(ShellViewModel).GetField("<CardWork>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shell, work);

    [Fact]
    public async Task New_entry_holds_the_tabs_and_saves_the_load_it_was_opened_on()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Copy(0)));
        Assert.True(shell.OpenPath(Copy(1)));
        var (a, b) = (shell.Tabs[0], shell.Tabs[1]);
        shell.Activate(a);
        Change(a.Session);
        var (maker, name, lot) = UserEntries.Names("projectile", a.Session.Doc);
        string bName = UserEntries.Names("projectile", b.Session.Doc).Name;

        shell.KeepEntry("projectile");
        Assert.True(shell.Entry.IsOpen);
        Assert.True(shell.HoldsLoadOrEntry);
        // nothing behind the sheet changes the load shown
        shell.StepTab(1);
        Assert.Same(a, shell.ActiveTab);
        Assert.Equal(0, shell.OpenPaths([Copy(2)]));
        await shell.NewLoadAsync();
        Assert.False(await shell.CloseTabAsync(a));
        shell.Undo();
        Assert.True(a.Session.Changed);
        Assert.Equal(2, shell.Tabs.Count);

        // even when another tab is shown by then, Save stores (and renames) the load the sheet was opened on
        shell.Activate(b);
        shell.Entry.Name = name + " mine";
        shell.Entry.ConfirmCommand.Execute(null);
        Assert.Equal(name + " mine", UserEntries.Names("projectile", a.Session.Doc).Name);
        Assert.Equal(bName, UserEntries.Names("projectile", b.Session.Doc).Name);
        Assert.NotNull(UserEntries.Find(shell.User, "projectile", maker, name + " mine", lot));
    }

    [Fact]
    public void A_card_being_written_is_waited_for_even_when_every_load_is_saved()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Copy(0)));
        Assert.False(shell.MustAskToQuit);
        var writing = new TaskCompletionSource();
        SetCardWork(shell, writing.Task);
        Assert.True(shell.MustAskToQuit);
        writing.SetResult();
        Assert.False(shell.MustAskToQuit);
    }

    [Fact]
    public async Task The_quit_question_saves_the_tab_it_asked_about_even_when_a_sheet_keeps_another_shown()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Copy(0)));
        Assert.True(shell.OpenPath(Copy(1)));
        var (a, b) = (shell.Tabs[0], shell.Tabs[1]);
        Change(a.Session);
        Change(b.Session);
        shell.Activate(a);
        shell.Jump.Open(false, "x", () => { });   // a sheet that holds load a: no tab switch behind it
        Assert.True(shell.SheetHoldsLoad);

        var leaving = shell.CanLeaveAsync();
        Assert.True(shell.ConfirmOpen);
        shell.Answer("primary");                  // save a
        Assert.True(shell.ConfirmOpen);
        Assert.Contains(b.Session.Title, shell.ConfirmTitle);
        shell.Answer("primary");                  // save b, though a is still the one shown
        Assert.True(await leaving);
        Assert.False(a.Session.Changed);
        Assert.False(b.Session.Changed);
    }

    [Fact]
    public void A_second_card_while_the_first_is_written_says_so()
    {
        using var shell = TestHome.Shell();
        shell.Host = new NoHost();
        Assert.True(shell.OpenPath(GmpLoads.Path_("000 30-06_168_hhpbt_imr4166_3.330_oal_2x2_1.grtload")));
        _ = shell.SaveCardAsync();
        Assert.True(shell.CardExtra.IsOpen);
        var writing = new TaskCompletionSource();
        SetCardWork(shell, writing.Task);
        shell.CardExtra.SaveCommand.Execute(null);
        Assert.Equal(Loc.T("Card.StillWriting"), shell.Toast);
        Assert.Same(writing.Task, shell.CardWork);
        writing.SetResult();
    }

    [Fact]
    public void Damaged_prefs_are_said_first_and_the_first_run_tour_follows()
    {
        var prefs = new Prefs { Problem = PrefsProblem.Unreadable };
        TestHome.Scope();
        using var shell = new ShellViewModel(prefs, ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")),
            TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
        shell.FirstRun();
        Assert.True(shell.ConfirmOpen);
        Assert.Equal(Loc.T("Shell.PrefsUnreadable"), shell.ConfirmTitle);
        Assert.False(shell.TourOpen);
        shell.Answer("cancel");
        Assert.True(shell.TourOpen);
    }

    sealed class NoHost : IShellHost
    {
        public Task<IReadOnlyList<string>> PickOpenAsync() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveTableAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveCardAsync(string suggestedName) => Task.FromResult<string?>(null);
        public void SaveCard(Ogive.Features.Card.LoadCardModel card, string path, Ogive.Features.Card.CardPaper paper) { }
        public Task CopyTextAsync(string text) => Task.CompletedTask;
        public void ApplyTheme(bool dark) { }
        public void ApplyMotion(bool on) { }
    }
}
