using Avalonia.VisualTree;
using Avalonia.Controls;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Entries;
using Xunit;

namespace Ogive.Tests;

/// <summary>In German, Finnish and Russian the two "for all listed" buttons wrapped to two lines each and, in
/// the smallest window (960×540), pushed the database line 27 px below the sheet. They keep one line now, the whole
/// text in the tip, so a translation no longer makes the fixed part of the left column taller than English.</summary>
public sealed class EntriesShortWindowUiTests
{
    static string Fresh(string name) => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ogive-short-ui", Guid.NewGuid().ToString("N"), name)).FullName;

    /// <summary>The height of everything in the left column but the list itself (which takes what is left).</summary>
    static double FixedRows(string lang)
    {
        double height = 0;
        HeadlessUi.RunAsync(async () =>
        {
            Loc.Use(lang);
            try
            {
                var user = new UserDb(Fresh("userdb"));
                user.Add("caliber", DbEntry.Blank("caliber").With("cipname", "One").With("standard", "CIP"));
                var library = ReloadingDb.Open(Path.Combine(Fresh("nolib"), "no-database.db"));
                var vm = new EntriesViewModel();
                vm.Open(user, UnitSet.Metric, "caliber", library);
                var view = new EntriesView { DataContext = vm };
                var window = new Window { Content = view, Width = 960, Height = 900 };
                window.Show();
                await Task.Delay(1);
                var listed = view.FindControl<Control>("ListedRow")!;
                Assert.True(listed.IsVisible);
                // the buttons keep one line and say the whole thing in their tip
                foreach (var button in ((Panel)listed).Children.OfType<Button>())
                {
                    var text = (TextBlock)button.Content!;
                    Assert.Equal(Avalonia.Media.TextWrapping.NoWrap, text.TextWrapping);
                    Assert.Equal(text.Text, ToolTip.GetTip(button));
                }
                // a filter button trims its heading (Russian "Происхождение"); its tip gives the whole heading on a line of its own
                var filters = view.FindControl<ItemsControl>("FilterRow")!.GetVisualDescendants().OfType<Button>().ToList();
                Assert.Equal(3, filters.Count);
                foreach (var button in filters)
                {
                    var heading = button.GetVisualDescendants().OfType<TextBlock>().First();
                    Assert.Equal(Avalonia.Media.TextTrimming.CharacterEllipsis, heading.TextTrimming);
                    Assert.Contains(heading.Text, ((string)ToolTip.GetTip(button)!).Split('\n'));
                }
                var column = (Grid)listed.Parent!;
                height = column.Children.Where(c => c.IsVisible && Grid.GetRow(c) != 3).Sum(c => c.Bounds.Height + c.Margin.Top + c.Margin.Bottom);
                window.Close();
            }
            finally { Loc.Use("en"); }
        });
        return height;
    }

    [Theory]
    [InlineData("de")]
    [InlineData("fi")]
    [InlineData("ru")]
    public void A_translation_does_not_make_the_left_column_taller_than_English(string lang)
    {
        double english = FixedRows("en");
        double translated = FixedRows(lang);
        Assert.True(translated <= english + 0.5, $"{lang}: {translated:0.#} px of fixed rows, English {english:0.#}");
    }
}
