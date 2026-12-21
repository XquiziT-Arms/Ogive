using System.ComponentModel;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>(the shell's half): a side sheet (Brass, Test plans, Stock, Range days) whose Close keeps it
/// open, because a box does not read or its write failed, stops the quit instead of being dropped with it. Each sheet's own
/// Close decides whether it stays; the shell only reads <c>IsOpen</c> after closing the sheets.</summary>
public sealed class Review120QuitTests
{
    /// <summary>The four side sheets, by name, with a way to open one and to see whether it is open.</summary>
    static readonly (string Name, Func<ShellViewModel, INotifyPropertyChanged> Vm, Action<ShellViewModel, bool> SetOpen, Func<ShellViewModel, bool> IsOpen)[] Sheets =
    [
        ("Brass", s => s.Brass, (s, v) => s.Brass.IsOpen = v, s => s.Brass.IsOpen),
        ("Plan", s => s.Plan, (s, v) => s.Plan.IsOpen = v, s => s.Plan.IsOpen),
        ("Stock", s => s.Stock, (s, v) => s.Stock.IsOpen = v, s => s.Stock.IsOpen),
        ("Conditions", s => s.Conditions, (s, v) => s.Conditions.IsOpen = v, s => s.Conditions.IsOpen),
        ("Spreads", s => s.Spreads, (s, v) => s.Spreads.IsOpen = v, s => s.Spreads.IsOpen),
    ];

    public static TheoryData<string> SheetNames() => new(Sheets.Select(s => s.Name));

    [Theory]
    [MemberData(nameof(SheetNames))]
    public async Task A_side_sheet_that_stays_open_when_closed_stops_the_quit(string name)
    {
        var sheet = Sheets.Single(s => s.Name == name);
        var shell = TestHome.Shell();
        shell.Brass.Store = shell.Plan.Store = shell.Stock.Store = shell.Conditions.Store = shell.Spreads.Store = () => new SideStore(TestHome.NewFolder("quit-" + name));
        sheet.SetOpen(shell, true);
        // the sheet refuses to close, as a sheet does whose box does not read or whose write failed: its Close keeps it open
        sheet.Vm(shell).PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == "IsOpen" && !sheet.IsOpen(shell)) sheet.SetOpen(shell, true);
        };
        Assert.False(await shell.CanQuitAsync(), name + " stayed open, so the app must not quit");
        Assert.True(sheet.IsOpen(shell));
    }

    [Theory]
    [MemberData(nameof(SheetNames))]
    public async Task A_side_sheet_that_closes_lets_the_app_quit(string name)
    {
        var sheet = Sheets.Single(s => s.Name == name);
        var shell = TestHome.Shell();
        shell.Brass.Store = shell.Plan.Store = shell.Stock.Store = shell.Conditions.Store = shell.Spreads.Store = () => new SideStore(TestHome.NewFolder("quit-ok-" + name));
        sheet.SetOpen(shell, true);
        Assert.True(await shell.CanQuitAsync());
        Assert.False(sheet.IsOpen(shell));
    }

    [Fact]
    public void Escape_on_a_side_sheet_that_stays_open_is_taken_and_closes_nothing_under_it()
    {
        // Escape says it handled the key (the sheet is the top overlay), and with the sheet still up it never reaches the
        // overlays drawn under it: the shortcuts sheet stays as it was
        var shell = TestHome.Shell();
        shell.Brass.Store = () => new SideStore(TestHome.NewFolder("quit-esc"));
        shell.ShortcutsOpen = true;
        shell.Brass.IsOpen = true;
        shell.Brass.PropertyChanged += (_, e) => { if (e.PropertyName == "IsOpen" && !shell.Brass.IsOpen) shell.Brass.IsOpen = true; };
        Assert.True(shell.Escape());
        Assert.True(shell.Brass.IsOpen);
        Assert.True(shell.ShortcutsOpen);
    }
}
