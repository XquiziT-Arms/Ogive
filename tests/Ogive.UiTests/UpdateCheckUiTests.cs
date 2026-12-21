using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ogive.Core;
using Xunit;

namespace Ogive.Tests;

/// <summary>The update check on screen. About's links have "Check for updates" and the start toggle; Help has
/// "Check for updates" under its page list; the pop-up shows the version, what is new (selectable, scrolled) and its
/// toggle, starts on Download, and Esc closes it. Nothing goes online: the check reads a made-up file.</summary>
public sealed class UpdateCheckUiTests
{
    static void Settle(int rounds = 3)
    {
        for (int i = 0; i < rounds; i++) Dispatcher.UIThread.RunJobs();
    }

    static T Named<T>(Window w, string name) where T : Control =>
        w.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible)
        ?? throw new Xunit.Sdk.XunitException($"no {typeof(T).Name} {name} shown");

    [Fact]
    public void About_and_help_check_for_updates_and_the_pop_up_shows_what_is_new()
    {
        HeadlessUi.Run(() =>
        {
            var (window, shell, _) = FocusTests.Start();
            using var _shell = shell;
            var opened = new List<string>();
            shell.OpenWeb = u => { opened.Add(u); return true; };
            shell.UpdateCurrent = "13.21.0";
            shell.FetchUpdate = _ => Task.FromResult(new UpdateInfo("13.22.0", null, "- One new thing.\n- Another."));

            shell.AboutOpen = true;
            Settle(6);
            var check = Named<Button>(window, "CheckUpdates");
            Assert.Same(shell.CheckForUpdatesCommand, check.Command);
            var auto = Named<Button>(window, "UpdateAutoChip");
            auto.Command!.Execute(null);
            Assert.True(shell.Prefs.UpdateAuto);
            auto.Command.Execute(null);
            Assert.False(shell.Prefs.UpdateAuto);

            check.Command!.Execute(null);
            Settle(6);
            Assert.True(shell.UpdateOpen);
            Assert.False(shell.AboutOpen);
            var card = Named<Border>(window, "UpdateCard");
            Assert.Contains("Ogive 13.22.0 is out", card.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
            Assert.Equal("- One new thing.\n- Another.", Named<SelectableTextBlock>(window, "UpdateNotesText").Text);
            Named<ScrollViewer>(window, "UpdateNotesScroll");
            var box = Named<CheckBox>(window, "UpdateAutoBox");
            Assert.False(box.IsChecked);
            box.IsChecked = true;
            Settle();
            Assert.True(shell.Prefs.UpdateAuto);
            var download = card.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "First");
            Assert.Same(download, window.FocusManager!.GetFocusedElement());
            Assert.True(shell.Escape());
            Settle();
            Assert.False(shell.UpdateOpen);
            Assert.Empty(opened);

            // Help: under the page list
            shell.ShowHelp();
            Settle(6);
            var help = Named<Button>(window, "HelpCheckUpdates");
            Assert.Same(shell.Learn.CheckForUpdatesCommand, help.Command);
            help.Command!.Execute(null);
            Settle(6);
            Assert.True(shell.UpdateOpen);
            shell.DownloadUpdateCommand.Execute(null);
            Assert.Equal([UpdateLinks.Releases], opened);
            window.Close();
        });
    }
}
