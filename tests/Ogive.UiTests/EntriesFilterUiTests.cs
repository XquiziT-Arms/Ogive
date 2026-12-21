using Avalonia.Controls;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Entries;
using Xunit;

namespace Ogive.Tests;

/// <summary>Your cartridges: the filters and the link card on a headless window; the bullets' and the
/// powders' filters.</summary>
public sealed class EntriesFilterUiTests
{
    static string Fresh(string name) => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ogive-r83-ui", Guid.NewGuid().ToString("N"), name)).FullName;

    [Fact]
    public void The_filters_show_for_every_kind_the_changes_for_all_for_cartridges_only_and_the_link_card_opens_and_closes()
    {
        HeadlessUi.RunAsync(async () =>
        {
            var user = new UserDb(Fresh("userdb"));
            user.Add("caliber", DbEntry.Blank("caliber").With("cipname", "One").With("standard", "CIP"));
            user.Add("caliber", DbEntry.Blank("caliber").With("cipname", "Two").With("standard", "SAAMI"));
            user.Add("propellant", DbEntry.Blank("propellant").With("pname", "Powder").With("mname", "Maker"));
            var library = ReloadingDb.Open(Path.Combine(Fresh("nolib"), "no-database.db"));
            var vm = new EntriesViewModel();
            vm.Open(user, UnitSet.Metric, "propellant", library);
            var view = new EntriesView { DataContext = vm };
            var window = new Window { Content = view, Width = 1000, Height = 800 };
            window.Show();
            Control Named(string name) => view.FindControl<Control>(name)!;
            // 13.15: powders by maker, and how many are listed, but no change for all
            Assert.True(Named("FilterRow").IsVisible);
            Assert.Equal(1, ((ItemsControl)Named("FilterRow")).ItemCount);
            Assert.True(Named("ListedRow").IsVisible);
            Assert.Equal(1, ((Panel)Named("ListedRow")).Children.Count(c => c.IsVisible));
            await vm.ShowKindCommand.ExecuteAsync(vm.Kinds.Single(k => k.Table == "projectile"));
            Assert.Equal(3, ((ItemsControl)Named("FilterRow")).ItemCount);
            Assert.Equal(1, ((Panel)Named("ListedRow")).Children.Count(c => c.IsVisible));

            await vm.ShowKindCommand.ExecuteAsync(vm.Kinds.Single(k => k.Table == "caliber"));
            Assert.True(Named("FilterRow").IsVisible);
            Assert.True(Named("ListedRow").IsVisible);
            Assert.Equal(3, ((ItemsControl)Named("FilterRow")).ItemCount);
            Assert.Equal(3, ((Panel)Named("ListedRow")).Children.Count(c => c.IsVisible));
            Assert.False(Named("LinkLayer").IsVisible);
            await vm.LinkListed();
            Assert.True(Named("LinkLayer").IsVisible);
            ((TextBox)Named("LinkBox")).Text = "example.org/one";
            await vm.UseLink();
            Assert.True(vm.HasLinkProblem);
            ((TextBox)Named("LinkBox")).Text = "https://example.org/one.pdf";
            await vm.UseLink();
            Assert.False(Named("LinkLayer").IsVisible);
            Assert.All(user.Entries("caliber"), e => Assert.Equal("https://example.org/one.pdf", e.Get("cippdf")));
            window.Close();
        });
    }

    /// <summary>13.18: "Remember my settings" under the filters, one for all of them, bound to the
    /// app's kept filters; reopened, the sheet starts as the user left it.</summary>
    [Fact]
    public void The_remember_tick_sits_under_the_filters_and_the_filters_stay_as_left()
    {
        HeadlessUi.RunAsync(async () =>
        {
            var user = new UserDb(Fresh("userdb"));
            user.Add("caliber", DbEntry.Blank("caliber").With("cipname", "One").With("standard", "CIP"));
            user.Add("caliber", DbEntry.Blank("caliber").With("cipname", "Two").With("standard", "SAAMI"));
            user.Add("propellant", DbEntry.Blank("propellant").With("pname", "Powder").With("mname", "Maker"));
            var library = ReloadingDb.Open(Path.Combine(Fresh("nolib"), "no-database.db"));
            var prefs = new DbFilterPrefs();
            var vm = new EntriesViewModel();
            vm.KeepFilters(prefs);
            vm.Open(user, UnitSet.Metric, "propellant", library);
            var view = new EntriesView { DataContext = vm };
            var window = new Window { Content = view, Width = 1000, Height = 800 };
            window.Show();
            var tick = view.FindControl<CheckBox>("RememberFilters")!;
            Assert.True(tick.IsVisible);
            Assert.Equal(Loc.T("Entries.Filter.Remember"), Avalonia.Automation.AutomationProperties.GetName(tick));
            Assert.Equal(Loc.T("Entries.Filter.RememberTip"), ToolTip.GetTip(tick));
            Assert.False(tick.IsChecked);
            tick.IsChecked = true;
            Assert.True(prefs.Remember);
            prefs.Remember = false;
            Assert.False(tick.IsChecked);

            await vm.ShowKindCommand.ExecuteAsync(vm.Kinds.Single(k => k.Table == "caliber"));
            Assert.True(tick.IsVisible);
            vm.Filters[0].Choices.Single(c => c.Name == "SAAMI").IsOn = false;
            await vm.Close();
            vm.Open(user, UnitSet.Metric, "caliber", library);
            Assert.Single(vm.Rows);
            Assert.Equal(["SAAMI"], prefs.Get("caliber.standard"));
            window.Close();
        });
    }
}
