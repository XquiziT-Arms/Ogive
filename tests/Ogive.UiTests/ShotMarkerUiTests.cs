using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Grt.Core.Import;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.GroupStats;
using Xunit;

namespace Ogive.Tests;

/// <summary>The ShotMarker view of Group statistics. Its button is there with or without groups; an export
/// opened from it shows the string picker, the velocity-and-vertical chart with its line and verdict, and the shots with
/// their yaw and pitch; the chart draws at any size and with points that hold nothing sensible.</summary>
public sealed class ShotMarkerUiTests
{
    static string Csv => Path.Combine(GmpLoads.Root, "tests", "TestSupport", "ShotMarker", "SM_shotslog_Sep_21.csv");
    static string Tar => Path.Combine(GmpLoads.Root, "tests", "TestSupport", "ShotMarker", "SM_export_Sep_21.tar");

    /// <summary>An import adds a Shot group sheet a string, so a few imports run the sheet row past its width: the row
    /// scrolls with a solid scroll bar, the first and last sheets can be scrolled to, the new-sheet button stays at the
    /// row's end, and the sheet shown is scrolled into sight.</summary>
    [Fact]
    public void Many_imported_strings_scroll_the_sheet_row_with_a_solid_bar()
    {
        HeadlessUi.Run(() =>
        {
            string path = Path.Combine(TestHome.NewFolder("sm-ui-sheets"), "load.grtload");
            File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
            using var session = LoadSession.Open(path);
            for (int i = 0; i < 4; i++)
            {
                var plan = MeasureImport.Read(session.Doc, ImportDevice.ShotMarker, [Tar]);
                Assert.True(plan.Groups.Count > 0);
                MeasureImport.AddAsNewSheet(session.Doc, plan, "ShotMarker " + (i + 1));
            }
            int sheets = ShotGroups.Sheets(session.Doc).Count;
            Assert.True(sheets >= 12, $"{sheets} sheets");
            var vm = new Ogive.Features.Group.GroupViewModel { Prefs = new Prefs() };
            vm.Open(session, false);
            var view = new Ogive.Features.Group.GroupView { DataContext = vm };
            var window = new Window { Content = view, Width = 1280, Height = 680 };
            window.Show();
            void Settle() { for (int i = 0; i < 6; i++) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); } }
            Settle();
            T Named<T>(string n) where T : Control => view.GetVisualDescendants().OfType<T>().Single(c => c.Name == n);
            var strip = Named<ScrollViewer>("SheetStrip");
            var tabs = Named<ItemsControl>("SheetTabs");
            var buttons = tabs.GetVisualDescendants().OfType<SegButton>().ToList();
            Assert.Equal(sheets, buttons.Count);
            Assert.True(strip.Extent.Width > strip.Viewport.Width + 1, $"extent {strip.Extent.Width}, viewport {strip.Viewport.Width}");
            Assert.False(strip.AllowAutoHide);
            var bar = strip.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>()
                .Single(b => b.Orientation == Avalonia.Layout.Orientation.Horizontal);
            Assert.True(bar.IsEffectivelyVisible, "scroll bar");
            Assert.False(bar.AllowAutoHide);

            bool Shows(Control c)
            {
                var at = c.TranslatePoint(default, strip)!.Value;
                return at.X >= -0.5 && at.X + c.Bounds.Width <= strip.Viewport.Width + 0.5;
            }
            strip.Offset = new Vector(0, 0); Settle();
            Assert.True(Shows(buttons[0]), "first sheet shows");
            Assert.False(Shows(Named<Button>("NewSheetTab")), "the new-sheet button is past the row's end");
            strip.Offset = new Vector(strip.Extent.Width, 0); Settle();
            Assert.True(Shows(buttons[^1]), "last sheet shows");
            Assert.True(Shows(Named<Button>("NewSheetTab")), "new-sheet button shows at the end");

            // choosing a sheet far along scrolls it into sight
            strip.Offset = new Vector(0, 0); Settle();
            vm.SelectSheetCommand.Execute(vm.Sheets[^2]); Settle();
            var chosen = tabs.GetVisualDescendants().OfType<SegButton>().Single(b => b.IsOn);
            Assert.True(Shows(chosen), "chosen sheet in sight");
            window.Close();
        });
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ja")]
    public void The_view_opens_an_export_and_shows_the_chart_the_verdict_and_the_shots(string lang)
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use(lang);
            try
            {
                var store = new SideStore(TestHome.NewFolder("sm-ui-store-" + lang));
                var vm = new GroupStatsViewModel
                {
                    Store = () => store, CurrentLoad = () => null, SayProblem = (_, _) => { },
                    SmWork = f => Task.FromResult(f()), PickShotMarker = () => Task.FromResult<string?>(Csv),
                };
                vm.Open(UnitSet.Imperial);
                Assert.False(vm.HasGroups);
                var window = new Window { Content = new GroupStatsView { DataContext = vm }, Width = 1100, Height = 1600 };
                window.Show();
                for (int i = 0; i < 6; i++) Dispatcher.UIThread.RunJobs();
                var view = (GroupStatsView)window.Content!;
                Control Named(string n) => view.GetVisualDescendants().OfType<Control>().Single(c => c.Name == n);
                Assert.True(Named("ShotMarkerMode").IsEffectivelyVisible);   // with no groups at all
                Assert.False(Named("ShotMarkerSection").IsEffectivelyVisible);

                vm.ShowShotMarkerCommand.Execute(null);
                for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs();
                Assert.True(Named("ShotMarkerSection").IsEffectivelyVisible);
                Assert.True(Named("ShotMarkerOpen").IsEffectivelyVisible);
                Assert.False(Named("ShotMarkerChart").IsEffectivelyVisible);

                vm.OpenShotMarkerCommand.Execute(null);
                for (int i = 0; i < 6; i++) Dispatcher.UIThread.RunJobs();
                Assert.True(vm.HasSmString);
                Assert.True(Named("ShotMarkerChart").IsEffectivelyVisible);
                Assert.True(Named("ShotMarkerTable").IsEffectivelyVisible);
                var texts = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
                Assert.Contains(vm.SmVerdict, texts);
                Assert.Contains(vm.SmAngles, texts);
                Assert.Contains(vm.SmLines[0].Velocity, texts);
                Assert.Contains(vm.SmLines[0].Yaw, texts);
                Assert.Contains(Loc.T("GroupStats.SmCounted"), texts);
                using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(64, 64));
                using (var ctx = bitmap.CreateDrawingContext()) Named("ShotMarkerChart").Render(ctx);

                vm.SmSelected = vm.SmStrings[^1];
                for (int i = 0; i < 4; i++) Dispatcher.UIThread.RunJobs();
                Assert.Equal(vm.SmRead[^1].Shots.Count, vm.SmLines.Count);
                window.Close();
            }
            finally { Loc.Use("en"); }
        });
    }

    public static TheoryData<double, double> Sizes() => new()
    {
        { 1, 1 }, { 0, 0 }, { double.NaN, double.NaN }, { double.NaN, 300 }, { 800, double.NaN }, { 120, 90 }, { 800, 300 },
    };

    static readonly PropertyInfo BoundsProperty = typeof(Visual).GetProperty(nameof(Visual.Bounds))!;

    static void Draw(Control control, double width, double height)
    {
        var window = new Window { Content = control, Width = 900, Height = 400 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        if (double.IsFinite(width) && double.IsFinite(height))
        {
            control.Measure(new Size(width, height));
            control.Arrange(new Rect(0, 0, width, height));
        }
        else BoundsProperty.SetValue(control, new Rect(0, 0, width, height));
        using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(16, 16));
        using (var ctx = bitmap.CreateDrawingContext()) control.Render(ctx);
        window.Close();
    }

    static VelocityVerticalModel Model(string name) => name switch
    {
        "line" => new([(2800, 0.1), (2810, 0.3), (2790, -0.2), (2820, 0.5)], "Velocity", "ft/s", "Vertical", "in") { Line = (0.02, -56), Clear = true },
        "one point" => new([(2800, 0.1)], "Velocity", "ft/s", "Vertical", "in"),
        "same velocity" => new([(2800, 0.1), (2800, 0.4)], "Velocity", "ft/s", "Vertical", "in"),
        "NaN" => new([(double.NaN, 0.1), (2800, double.NaN)], "Velocity", "ft/s", "Vertical", "in") { Line = (double.NaN, 1) },
        "infinite" => new([(double.PositiveInfinity, 0.1), (2800, 1)], "Velocity", "ft/s", "Vertical", "in") { Line = (double.PositiveInfinity, 0) },
        "huge" => new([(0, 0), (1e300, 1e300)], "Velocity", "ft/s", "Vertical", "in") { Line = (1, 0) },
        _ => VelocityVerticalModel.Empty,
    };

    [Theory, MemberData(nameof(Sizes))]
    public void The_chart_draws_at_any_size(double width, double height)
    {
        HeadlessUi.RunNoHang(() =>
        {
            Draw(new VelocityVerticalChart { Model = Model("line") }, width, height);
            Draw(new VelocityVerticalChart(), width, height);
        });
    }

    [Theory]
    [InlineData("one point"), InlineData("same velocity"), InlineData("NaN"), InlineData("infinite"), InlineData("huge"), InlineData("empty")]
    public void A_model_with_nothing_sensible_draws(string name)
    {
        HeadlessUi.RunNoHang(() => Draw(new VelocityVerticalChart { Model = Model(name) }, 800, 300));
    }
}
