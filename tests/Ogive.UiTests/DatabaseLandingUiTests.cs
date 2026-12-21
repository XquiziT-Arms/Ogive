using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Tests;

/// <summary>The database lands after the window shows, at a moment nobody chooses. It must not take the keys
/// from a Library button (the lists used to be built anew, so the focused button went away) or move the search box's
/// chosen line back to the top.</summary>
public sealed class DatabaseLandingUiTests
{
    static void Settle() { for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs(); }

    [Fact]
    public void A_library_button_holding_the_keys_keeps_them_when_the_database_lands()
    {
        HeadlessUi.RunAsync(async () =>
        {
            Loc.Use("en");
            string loads = TestHome.NewFolder("loads");
            File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), Path.Combine(loads, "one.grtload"));
            File.Copy(GmpLoads.Path_(GmpLoads.Examples[1]), Path.Combine(loads, "two.grtload"));
            using var shell = new ShellViewModel(new Prefs { TourDone = true }, ReloadingDb.Open(""), loads, new UserDb(TestHome.NewFolder("userdb")));
            using var gate = new ManualResetEventSlim();
            string folder = TestHome.NewFolder("plain-db");
            var ready = shell.OpenDatabaseLater(() => { gate.Wait(); return ReloadingDb.Open(folder); });
            var window = new MainWindow { DataContext = shell, Width = 1200, Height = 800 };
            try
            {
                window.Show();
                Settle();
                Assert.Equal(Ogive.Features.Shell.Page.Library, shell.Page);
                var row = window.GetVisualDescendants().OfType<Button>()
                    .First(b => b.IsEffectivelyVisible && b.Command == shell.OpenRecentCommand && b.CommandParameter is string p && p.EndsWith("two.grtload", StringComparison.Ordinal));
                Assert.True(row.Focus());
                Settle();
                Assert.Same(row, window.FocusManager!.GetFocusedElement());
                gate.Set();
                await ready.WaitAsync(TimeSpan.FromSeconds(20));
                Settle();
                Assert.False(shell.DatabaseLoading);
                Assert.Equal(Loc.T("Library.CartridgesBulletsAndPowdersCome"), shell.Library.DatabaseText);
                Assert.Same(row, window.FocusManager!.GetFocusedElement());
                Assert.True(row.IsAttachedToVisualTree());
            }
            finally { gate.Set(); window.Close(); }
        });
    }

    [Fact]
    public void The_search_keeps_its_chosen_line_when_the_database_lands()
    {
        HeadlessUi.RunAsync(async () =>
        {
            Loc.Use("en");
            using var shell = new ShellViewModel(new Prefs { TourDone = true }, ReloadingDb.Open(""), TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
            using var gate = new ManualResetEventSlim();
            string folder = TestHome.NewFolder("plain-db");
            var ready = shell.OpenDatabaseLater(() => { gate.Wait(); return ReloadingDb.Open(folder); });
            try
            {
                Settle();
                shell.Palette.Open();
                Assert.True(shell.Palette.Items.Count > 3);
                shell.Palette.SelectedIndex = 2;
                string chosen = shell.Palette.Items[2].Title;
                gate.Set();
                await ready.WaitAsync(TimeSpan.FromSeconds(20));
                Settle();
                Assert.True(shell.Palette.IsOpen);
                Assert.Equal(chosen, shell.Palette.Items[shell.Palette.SelectedIndex].Title);
            }
            finally { gate.Set(); }
        });
    }
}
