using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Equipment;
using Ogive.Features.RangeMode;
using Ogive.Features.Shell;
using Xunit;
using WorkupStore = Ogive.Core.Store.Workups;

namespace Ogive.Tests;

/// <summary>A word is never broken inside itself in range mode's shot list ("Auswerfermarke" at
/// 960 × 540), and the New buttons that wrap their label grow with it instead of cutting it with the access options on
/// (F1: Workup, the throwers and dies, F5: Handguns in Slovenian).</summary>
public sealed class Round77LayoutUiTests
{
    static void Settle(int rounds = 6) { for (int i = 0; i < rounds; i++) Dispatcher.UIThread.RunJobs(); }

    static ShellViewModel Shell(bool access)
    {
        TestHome.Scope();
        var prefs = new Prefs();
        prefs.EasyRead = prefs.WideSpacing = prefs.BigTargets = access;
        return new(prefs, ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")), TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
    }

    static double Wide(string word, TextBlock like) =>
        new TextLayout(word, new Typeface(like.FontFamily, like.FontStyle, like.FontWeight), like.FontSize, Brushes.Black).Width;

    /// <summary>The widest word of the sign text, in its own font.</summary>
    static (string Word, double Width) Widest(TextBlock t) =>
        (t.Text ?? "").Split([' ', '·'], StringSplitOptions.RemoveEmptyEntries).Select(w => (w, Wide(w, t))).MaxBy(x => x.Item2);

    // ── GA-09 = GB-11: the signs under each shot ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(960, 540)]
    [InlineData(1366, 768)]
    public void GA09_a_shot_s_signs_are_never_broken_inside_a_word_in_any_language(int width, int height) => HeadlessUi.Run(() =>
    {
        var broken = new List<string>();
        try
        {
            foreach (var (lang, _) in Loc.Languages)
            {
                Loc.Use(lang);
                using var shell = Shell(false);
                var store = new SideStore(TestHome.NewFolder("r77-rm"));
                shell.Workup.Store = () => store;
                shell.Workup.RunWork = work => Task.FromResult(work());
                Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
                var window = new MainWindow { DataContext = shell, Width = width, Height = height };
                window.Show();
                Settle();
                shell.OpenWorkup();
                shell.Workup.NewWorkup();
                string id = shell.Workup.SelectedId;
                Assert.True(shell.Workup.Book().Change(f =>
                {
                    var w = WorkupStore.Find(f, id)!;
                    for (int i = 0; i < 3; i++) w.Strings.Add(new WorkupString { Id = "s" + i, MassKg = 0.0025 + 0.0001 * i });
                }, out _));
                shell.Workup.Close();
                shell.OpenWorkup();
                Settle();
                shell.Workup.OpenRangeMode();
                Settle(8);
                var vm = shell.RangeMode;
                Assert.True(vm.IsOpen);
                foreach (char ch in "812") vm.Key(ch.ToString());
                vm.TapPrimer(Signs.Cratered);   // all three signs: the longest text a shot carries
                vm.TapBolt(Signs.Hard);
                vm.TapEjector();
                vm.Enter();
                Settle(8);
                var view = window.GetVisualDescendants().OfType<RangeModeView>().Single(v => v.IsEffectivelyVisible);
                var texts = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Name == "SignsText" && t.IsEffectivelyVisible).ToList();
                Assert.NotEmpty(texts);
                foreach (var t in texts)
                {
                    var (word, w) = Widest(t);
                    if (w > t.Bounds.Width + 0.5 && t.Bounds.Height > t.FontSize * 1.6) broken.Add($"{lang} {width}x{height}: \"{word}\" is {w:0} wide in {t.Bounds.Width:0} (\"{t.Text}\")");
                }
                window.Close();
                shell.RangeMode.Close();
            }
        }
        finally { Loc.Use("en"); }
        Assert.True(broken.Count == 0, string.Join("\n", broken));
    });

    // ── F1, F5: the New buttons grow with their label ───────────────────────────────────────────────────────────

    static void LabelInside(Button button, string what)
    {
        Assert.True(double.IsNaN(button.Height), what + ": the button has a fixed height");
        var label = button.GetVisualDescendants().OfType<TextBlock>().First();
        var at = label.TranslatePoint(default, button)!.Value;
        Assert.True(at.Y >= -0.5 && at.Y + label.Bounds.Height <= button.Bounds.Height + 0.5, $"{what}: the label ({label.Text}) is {at.Y:0}..{at.Y + label.Bounds.Height:0} in a button {button.Bounds.Height:0} tall");
        Assert.True(at.X + label.Bounds.Width <= button.Bounds.Width + 0.5, $"{what}: the label runs past the button's right edge");
        Assert.True(button.Bounds.Height >= 33.5, $"{what}: {button.Bounds.Height:0} tall, a click target is 34");
        // the whole label is laid out: no line is cut
        var layout = new TextLayout(label.Text ?? "", new Typeface(label.FontFamily, label.FontStyle, label.FontWeight), label.FontSize, Brushes.Black, maxWidth: Math.Max(1, label.Bounds.Width));
        Assert.True(label.Bounds.Height + 0.5 >= layout.Height, $"{what}: the label is {label.Bounds.Height:0} tall of {layout.Height:0}");
    }

    [Theory]
    [InlineData("da")]
    [InlineData("pt-br")]
    [InlineData("pl")]
    [InlineData("el")]
    public void F1_Workup_New_and_the_throwers_and_dies_New_show_whole_with_access_on(string lang) => HeadlessUi.Run(() =>
    {
        try
        {
            Loc.Use(lang);
            using var shell = Shell(true);
            var store = new SideStore(TestHome.NewFolder("r77-eq"));
            shell.Workup.Store = () => store;
            shell.Equipment.Store = () => store;
            Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
            var window = new MainWindow { DataContext = shell, Width = 960, Height = 540 };
            window.Show();
            Settle();
            Assert.Contains("bigtargets", window.Classes);
            shell.OpenWorkup();
            Settle();
            LabelInside(window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "AddButton" && b.IsEffectivelyVisible), lang + " Workup.New");
            shell.Workup.Close();
            foreach (var tab in new[] { EquipmentViewModel.ThrowerTab, EquipmentViewModel.DiesTab })
            {
                shell.OpenEquipment(tab);
                Settle();
                LabelInside(window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "AddButton" && b.IsEffectivelyVisible), $"{lang} Equipment {tab}");
                shell.Equipment.Close();
            }
            window.Close();
        }
        finally { Loc.Use("en"); }
    });

    [Fact]
    public void F5_Handguns_NewGun_shows_whole_in_Slovenian_with_access_on() => HeadlessUi.Run(() =>
    {
        try
        {
            Loc.Use("sl");
            using var shell = Shell(true);
            shell.Handguns.Store = () => new SideStore(TestHome.NewFolder("r77-hg"));
            var window = new MainWindow { DataContext = shell, Width = 960, Height = 540 };
            window.Show();
            Settle();
            shell.OpenHandguns();
            Settle();
            var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "AddButton" && b.IsEffectivelyVisible);
            LabelInside(button, "sl Handguns.NewGun");
            Assert.True(button.Bounds.Right <= 240, "the button stays inside the gun list's column");
            window.Close();
        }
        finally { Loc.Use("en"); }
    });
}
