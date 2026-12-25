using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Library;
using Ogive.Features.Shell;
using Ogive.Tests.Journeys;
using Xunit;

namespace Ogive.Tests;

/// <summary>The Library in the window: the section headers are one button each, closed at the start, opened by a click,
/// Enter or Space, Tab goes header then its tiles, Open all and Close all, and the headers fit at the least window in the
/// languages with the longest words.</summary>
public sealed class Round77LibrarySectionsUiTests
{
    static List<SectionButton> Headers(Control library) => library.GetVisualDescendants().OfType<SectionButton>().Where(h => h.IsEffectivelyVisible && h.Name != "LoadsFolderHeader").ToList();
    static List<Button> Tiles(Control library) => library.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tile") && b.IsEffectivelyVisible).ToList();

    [Fact]
    public void Headers_start_closed_open_by_click_Enter_and_Space_and_tell_a_screen_reader() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => p.TourDone = true);
        using var run = home.Start(width: 1440, height: 900);
        await run.DatabaseReady;
        run.Settle();
        var library = run.Window.GetVisualDescendants().OfType<LibraryView>().Single();
        var headers = Headers(library);
        Assert.Equal(6, headers.Count);
        Assert.Equal(run.Shell.Library.Sections.Select(s => s.Name), headers.Select(h => AutomationProperties.GetName(h)));
        Assert.DoesNotContain(Tiles(library), t => ReferenceEquals(t.Command, run.Shell.OpenBrassCommand));
        Assert.All(headers, h => Assert.False(h.IsOpen));

        // a click opens the Components section and shows its six tiles
        var components = headers[2];
        components.BringIntoView();
        run.Settle();
        run.Click(components, "the Components header");
        Assert.True(run.Shell.Library.Components.IsOpen);
        Assert.True(components.IsOpen);
        Assert.Contains(Tiles(library), t => ReferenceEquals(t.Command, run.Shell.OpenBrassCommand));
        Assert.Equal(ExpandCollapseState.Expanded, ((IExpandCollapseProvider)ControlAutomationPeer.CreatePeerForElement(components)).ExpandCollapseState);
        Assert.Equal(AutomationControlType.Button, ControlAutomationPeer.CreatePeerForElement(components).GetAutomationControlType());
        run.Click(components, "the Components header");
        Assert.False(run.Shell.Library.Components.IsOpen);
        Assert.DoesNotContain(Tiles(library), t => ReferenceEquals(t.Command, run.Shell.OpenBrassCommand));
        Assert.Equal(ExpandCollapseState.Collapsed, ((IExpandCollapseProvider)ControlAutomationPeer.CreatePeerForElement(components)).ExpandCollapseState);

        // Enter and Space on the focused header
        var gear = headers[3];
        gear.Focus(NavigationMethod.Tab);
        run.Settle();
        run.Press(PhysicalKey.Enter);
        Assert.True(run.Shell.Library.Gear.IsOpen);
        run.Press(PhysicalKey.Space);
        Assert.False(run.Shell.Library.Gear.IsOpen);
        run.Press(PhysicalKey.Space);
        Assert.True(run.Shell.Library.Gear.IsOpen);

        // keyboard order: the header, then its tiles, then the next header
        gear.Focus(NavigationMethod.Tab);
        run.Settle();
        var seen = new List<Control>();
        for (int i = 0; i < 6; i++) { run.Tab(); if (run.Focused is Control c) seen.Add(c); }
        Assert.Equal(5, Tiles(library).Count(t => run.Shell.Library.Gear.Commands.Any(n => n == CommandName(run.Shell, t))));
        var gearTiles = seen.Take(5).OfType<Button>().ToList();
        Assert.Equal(5, gearTiles.Count);
        Assert.All(gearTiles, t => Assert.Contains("tile", t.Classes));
        Assert.Same(headers[4], seen[5]);
    });

    static string CommandName(ShellViewModel shell, Button b) =>
        typeof(ShellViewModel).GetProperties().FirstOrDefault(p => p.PropertyType.IsAssignableTo(typeof(System.Windows.Input.ICommand)) && ReferenceEquals(p.GetValue(shell), b.Command))?.Name ?? "";

    [Fact]
    public void Open_all_and_Close_all_buttons_work_and_a_restart_brings_back_the_open_sections() => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => p.TourDone = true);
        using (var run = home.Start(width: 1440, height: 900))
        {
            await run.DatabaseReady;
            run.Settle();
            var library = run.Window.GetVisualDescendants().OfType<LibraryView>().Single();
            var open = library.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "OpenAllSections");
            var close = library.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CloseAllSections");
            Assert.Equal(Loc.T("Library.OpenAll"), AutomationProperties.GetName(open));
            open.Command!.Execute(null);
            run.Settle();
            Assert.Equal(35, Tiles(library).Count(t => t.Command != null && t.Command != run.Shell.OpenRecentCommand
                && run.Shell.Library.Sections.Any(s => s.Commands.Contains(CommandName(run.Shell, t)))));
            close.Command!.Execute(null);
            run.Settle();
            Assert.All(Headers(library), h => Assert.False(h.IsOpen));
            run.Shell.Library.Range.ToggleCommand.Execute(null);
            run.Shell.Library.Model.ToggleCommand.Execute(null);
        }
        using var again = home.Start(width: 1440, height: 900);
        await again.DatabaseReady;
        again.Settle();
        Assert.Equal(["range", "model"], again.Shell.Library.Sections.Where(s => s.IsOpen).Select(s => s.Id));
        var lib2 = again.Window.GetVisualDescendants().OfType<LibraryView>().Single();
        Assert.Equal(2, Headers(lib2).Count(h => h.IsOpen));
    });

    [Theory]
    [InlineData("de")]
    [InlineData("ru")]
    [InlineData("fi")]
    public void The_headers_fit_the_least_window_in_the_long_languages(string language) => HeadlessUi.RunAsync(async () =>
    {
        using var home = new Home().Seed(p => { p.TourDone = true; p.Language = language; });
        using var run = home.Start(width: 960, height: 540);
        await run.DatabaseReady;
        run.Settle();
        var library = run.Window.GetVisualDescendants().OfType<LibraryView>().Single();
        // the least window's page is 960 wide less its margins: the headers get 880 and wrap their words inside it
        library.Width = 880;
        run.Settle();
        foreach (var h in Headers(library))
        {
            Assert.True(h.Bounds.Width > 100 && h.Bounds.Width <= 880.5, $"{language}: header {h.Bounds.Width} wide");
            var topLeft = h.TranslatePoint(new Avalonia.Point(0, 0), library)!.Value;
            Assert.True(topLeft.X >= 0 && topLeft.X + h.Bounds.Width <= 880.5, $"{language}: header leaves the page");
            foreach (var text in h.GetVisualDescendants().OfType<TextBlock>())
                Assert.True(text.Bounds.Right <= h.Bounds.Width + 0.5, $"{language}: '{text.Text}' runs past its header");
        }
    });
}
