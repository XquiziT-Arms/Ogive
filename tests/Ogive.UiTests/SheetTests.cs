using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Shell;
using Xunit;
using Page = Ogive.Features.Shell.Page;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary>Sheets act as dialogs. Tab stays inside them, they are
/// announced as windows with a name, the places and the keyboard sheet stay shut behind them, Esc in a typed field
/// drops only the typing, Enter runs the primary button, and the message at the foot is a live region above them.</summary>
public sealed class SheetTests
{
    static void OnUi(Action body) => HeadlessUi.Run(body);

    static RawInputModifiers Command => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    static void Key(Window w, PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPressQwerty(key, mods);
        w.KeyReleaseQwerty(key, mods);
        Settle();
    }

    /// <summary>The cards a sheet shows (its <c>Border.overlay</c>s, or the view itself when it is one).</summary>
    static List<Border> Cards(Control view) =>
        (view is Border b && b.Classes.Contains("overlay") ? new[] { b } : [])
        .Concat(view.GetVisualDescendants().OfType<Border>().Where(x => x.Classes.Contains("overlay") && x.IsEffectivelyVisible)).ToList();

    [Theory]
    [MemberData(nameof(FocusTests.Sheets), MemberType = typeof(FocusTests))]
    public void A_sheet_keeps_Tab_inside_and_is_announced_as_a_named_window(string which)
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var (open, close, view) = OpenSheet(which, window, shell);
            Settle();
            Assert.True(open(), which + " did not open (review of 0.11.0, N24: fails, no longer skips)");
            var v = view()!;
            Assert.NotNull(v);
            for (int i = 0; i < 30; i++)
            {
                Press(window, Avalonia.Input.Key.Tab);
                Assert.True(Inside(window, v), $"{which}: Tab {i + 1} left the sheet for {window.FocusManager!.GetFocusedElement()}");
            }
            for (int i = 0; i < 30; i++)
            {
                Press(window, Avalonia.Input.Key.Tab, RawInputModifiers.Shift);
                Assert.True(Inside(window, v), $"{which}: Shift+Tab {i + 1} left the sheet for {window.FocusManager!.GetFocusedElement()}");
            }
            var cards = Cards(v);
            Assert.NotEmpty(cards);
            foreach (var card in cards)
            {
                var peer = ControlAutomationPeer.CreatePeerForElement(card);
                Assert.Equal(AutomationControlType.Window, peer.GetAutomationControlType());
                Assert.False(string.IsNullOrWhiteSpace(peer.GetName()), which + ": a card has no name for a screen reader");
            }
            close();
            Settle();
            window.Close();
        });
    }

    [Fact]
    public void The_places_about_and_model_do_nothing_while_a_sheet_is_open()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            shell.Page = Page.Canvas;
            foreach (var opens in new Action[] { shell.OpenBore, () => _ = shell.OpenEntries() })
            {
                opens();
                Settle();
                Assert.True(shell.PlacesShut);
                shell.GoLibraryCommand.Execute(null);
                shell.GoLadderCommand.Execute(null);
                shell.GoMeasuredCommand.Execute(null);
                shell.ShowAboutCommand.Execute(null);
                shell.ShowModelCommand.Execute(null);
                Key(window, PhysicalKey.Digit3, Command);
                Key(window, PhysicalKey.Digit2, Command);
                Assert.Equal(Page.Canvas, shell.Page);
                Assert.False(shell.AboutOpen);
                Assert.False(shell.ModelOpen);
                shell.Escape();
                Settle();
                Assert.False(shell.AnyOverlay);
            }
            shell.GoLibraryCommand.Execute(null);                 // and with nothing open they work again
            Assert.Equal(Page.Library, shell.Page);
            window.Close();
        });
    }

    [Fact]
    public void The_keyboard_sheet_does_not_open_hidden_under_a_sheet()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            shell.OpenBore();
            Settle();
            shell.ShowShortcuts();
            Assert.False(shell.ShortcutsOpen);
            Assert.True(shell.Bore.IsOpen);
            // F1 in Bore now opens its help page in its place, never the key list under it
            Key(window, PhysicalKey.F1);
            Settle();
            Assert.False(shell.ShortcutsOpen);
            Assert.False(shell.Bore.IsOpen);
            Assert.True(shell.Learn.IsOpen);
            shell.ShowShortcuts();
            Assert.False(shell.ShortcutsOpen);
            shell.Escape();                                       // Esc closes the sheet that shows, not a hidden one
            Settle();
            Assert.False(shell.AnyOverlay);
            shell.ShowShortcuts();
            Assert.True(shell.ShortcutsOpen);
            window.Close();
        });
    }

    static Ogive.Features.Entries.EntriesView OpenAnEntry(MainWindow window, ShellViewModel shell)
    {
        shell.User.Add("projectile", DbEntry.Blank("projectile").With("pname", "Bullet").With("mname", "Maker"));
        _ = shell.OpenEntries("projectile");
        Settle();
        Assert.True(shell.Entries.IsOpen);
        Assert.NotEmpty(shell.Entries.Fields);
        return Find<Ogive.Features.Entries.EntriesView>(window)!;
    }

    [Fact]
    public void Esc_while_typing_in_Your_entries_drops_the_typing_and_keeps_the_sheet()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var entries = OpenAnEntry(window, shell);
            var field = entries.GetVisualDescendants().OfType<Ogive.Controls.ScrubField>().First(f => f.IsEffectivelyVisible);
            string before = field.Field!.Text;
            field.BeginEdit();
            Settle();
            var box = Assert.IsType<TextBox>(window.FocusManager!.GetFocusedElement());
            box.Text = "9";
            Key(window, PhysicalKey.Escape);
            Assert.True(shell.Entries.IsOpen);                    // the sheet stays
            Assert.DoesNotContain("editing", field.Classes);      // the typing is gone
            Assert.False(box.IsVisible);
            Assert.Equal(before, field.Field.Text);
            Assert.False(shell.Entries.Dirty);
            Key(window, PhysicalKey.Escape);                      // a second Esc closes the sheet
            Assert.False(shell.Entries.IsOpen);
            window.Close();
        });
    }

    [Fact]
    public void Enter_saves_Your_entries_and_the_other_primary_buttons_are_the_default()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var entries = OpenAnEntry(window, shell);
            var f = shell.Entries.Fields.First(x => x.IsOpen);
            double now = double.TryParse(Format.Editable(f.Text), System.Globalization.NumberStyles.Float, Loc.Culture, out var d) ? d : 0;
            Assert.True(f.Commit((now + 1).ToString(Loc.Culture)));
            Settle();
            Assert.True(shell.Entries.Dirty);
            Assert.True(shell.Entries.CanSave);
            var line = entries.GetVisualDescendants().OfType<TextBox>().First(t => t.IsEffectivelyVisible && !t.AcceptsReturn && t.Classes.Contains("field"));
            line.Focus(NavigationMethod.Tab);
            Settle();
            Key(window, PhysicalKey.Enter);
            Assert.False(shell.Entries.Dirty);                    // saved
            Assert.True(shell.Entries.IsOpen);
            _ = shell.Entries.Close();
            Settle();
            Assert.True(entries.FindControl<Button>("SaveButton")!.IsDefault);
            foreach (var view in new Control[] { Made<Ogive.Features.CardExtra.CardExtraView>(window), Made<Ogive.Features.Bnp1List.Bnp1ListView>(window) })
                Assert.Contains(view.GetLogicalDescendants().OfType<Button>(), b => b.Classes.Contains("primary") && b.IsDefault);
            window.Close();
        });
    }

    [Fact]
    public void The_message_at_the_foot_is_a_polite_live_region_drawn_above_the_sheets()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var toast = window.FindControl<Border>("ToastBox")!;
            var text = window.FindControl<TextBlock>("ToastText")!;
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(text));
            var grid = (Panel)toast.GetVisualParent()!;
            var confirm = window.FindControl<Border>("ConfirmBox")!.GetVisualAncestors().OfType<Panel>().First(p => ReferenceEquals(p.GetVisualParent(), grid));
            Assert.True(grid.Children.IndexOf(toast) > grid.Children.IndexOf(confirm), "the message is drawn under the question box");
            Assert.True(grid.Children.IndexOf(toast) > grid.Children.IndexOf(grid.Children.OfType<Ogive.Controls.LazyView>().First(l => l.View == typeof(Ogive.Features.Bore.BoreView))));
            shell.Say("Copied");
            Settle();
            Assert.Contains("open", toast.Classes);
            Assert.Equal("Copied", text.Text);
            window.Close();
        });
    }

    [Fact]
    public void A_question_box_with_a_danger_answer_has_two_buttons_and_the_red_style()
    {
        OnUi(() =>
        {
            var (window, shell, _) = Start();
            using var _shell = shell;
            var asked = shell.ConfirmAsync("Delete this entry?", "", "Delete", "", "Keep it", danger: true);
            Settle();
            var box = window.FindControl<Border>("ConfirmBox")!;
            var shown = box.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();
            Assert.Equal(2, shown.Count);                        // Keep it | Delete: no Cancel beside a Keep it
            Assert.Equal("Keep it", window.FindControl<Button>("ConfirmCancel")!.Content);
            var primary = window.FindControl<Button>("ConfirmPrimary")!;
            Assert.Contains("danger", primary.Classes);
            Assert.Equal(AutomationControlType.Window, ControlAutomationPeer.CreatePeerForElement(box).GetAutomationControlType());
            Assert.Equal("Delete this entry?", ControlAutomationPeer.CreatePeerForElement(box).GetName());
            shell.Answer("cancel");
            Settle();
            Assert.Equal("cancel", asked.Result);
            window.Close();
        });
    }
}
