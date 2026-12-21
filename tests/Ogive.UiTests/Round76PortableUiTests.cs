using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Core.Portable;
using Ogive.Core.Store;
using Ogive.Features.Transfer;
using Xunit;
using static Ogive.Tests.FocusTests;

namespace Ogive.Tests;

/// <summary> in the real window: "Move to another computer" opens from the palette with the
/// keys inside, Tab goes round inside it and every control says its name; a move file with a record changed on both sides
/// asks keep mine / take theirs / keep both and Apply stays off until it is answered; and the what-if banner (WN6) reads
/// whole at 1366 wide in German with its three buttons inside the strip.</summary>
public sealed class Round76PortableUiTests
{
    static (SideStore Mine, string Move) Clash()
    {
        var mine = new SideStore(TestHome.NewFolder("r76-ui-mine"));
        var theirs = new SideStore(TestHome.NewFolder("r76-ui-theirs"));
        Assert.True(OpticsStore.Open(mine).Change(f => f.Scopes.Add(new ScopeRecord { Id = "s1", Name = "Bench scope", Rifle = "Mine" }), out _));
        Assert.True(OpticsStore.Open(theirs).Change(f =>
        {
            f.Scopes.Add(new ScopeRecord { Id = "s1", Name = "Bench scope", Rifle = "Theirs" });
            f.Scopes.Add(new ScopeRecord { Id = "s3", Name = "Range scope" });
        }, out _));
        string move = Path.Combine(TestHome.NewFolder("r76-ui-move"), "m" + MoveFile.Extension);
        Assert.Equal("", MoveFile.Write(theirs, Path.Combine(theirs.Folder, "prefs.json"), "", move, false, null, new DateTime(2026, 12, 8)));
        return (mine, move);
    }

    [Fact]
    public void The_sheet_opens_from_the_palette_with_the_keys_inside_a_Tab_ring_and_every_control_named()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, anchor) = Start();
            using var _shell = shell;
            try
            {
                var (mine, move) = Clash();
                shell.Transfer.Store = () => mine;
                shell.Transfer.PrefsFile = () => Path.Combine(mine.Folder, "prefs.json");
                foreach (string words in new[] { "USB stick", "move to another PC", "portable" })
                {
                    shell.ShowPalette();
                    shell.Palette.Query = words;
                    Settle();
                    var item = shell.Palette.Items.FirstOrDefault(i => i.Title == Loc.T("Transfer.Title"));
                    Assert.True(item != null, words + " does not find the sheet");
                    shell.Palette.Close();
                }
                shell.ShowPalette();
                shell.Palette.Query = "USB stick";
                Settle();
                shell.Palette.Run(shell.Palette.Items.First(i => i.Title == Loc.T("Transfer.Title")));
                Settle();
                Assert.True(shell.Transfer.IsOpen);
                Assert.True(shell.AnyOverlay);
                var view = Find<TransferView>(window)!;
                Assert.NotNull(view);
                Assert.True(Inside(window, view), "the keys are not in the sheet; focus is on " + window.FocusManager!.GetFocusedElement());

                // with a merge on screen too, Tab and Shift+Tab go round inside the sheet and never reach the window behind
                Assert.True(shell.Transfer.OpenMoveFile(move));
                Settle();
                var seen = new HashSet<object>();
                for (int i = 0; i < 40; i++)
                {
                    Press(window, Key.Tab);
                    Assert.True(Inside(window, view), $"Tab {i + 1} left the sheet: {window.FocusManager!.GetFocusedElement()}");
                    seen.Add(window.FocusManager!.GetFocusedElement()!);
                }
                Assert.True(seen.Count >= 6, seen.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
                for (int i = 0; i < 12; i++)
                {
                    Press(window, Key.Tab, RawInputModifiers.Shift);
                    Assert.True(Inside(window, view), $"Shift+Tab {i + 1} left the sheet");
                }

                // names: every button, box, tick and choice says words a screen reader can read
                foreach (var c in view.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is Button or TextBox or CheckBox or RadioButton))
                {
                    string name = AutomationProperties.GetName(c) is { Length: > 0 } n ? n : c is ContentControl { Content: string s } ? s : "";
                    Assert.False(string.IsNullOrWhiteSpace(name), "no name: " + c.GetType().Name);
                }
                Assert.Empty(Ogive.SelfTest.NameAudit.Check(window, "transfer"));
                // The two password boxes are the PasswordBox (dots to a screen reader too, the
                // focus ring every box has), never a plain box with a password character
                Assert.Equal(2, view.GetVisualDescendants().OfType<Ogive.Controls.PasswordBox>().Count());
                Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBox>(), t => t.PasswordChar != '\0' && t is not Ogive.Controls.PasswordBox);

                window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                Settle();
                Assert.False(shell.Transfer.IsOpen);
            }
            finally
            {
                shell.Transfer.Close();
                window.Close();
            }
        });
    }

    [Fact]
    public void A_record_changed_on_both_sides_asks_and_Apply_stays_off_until_it_is_answered()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, _) = Start();
            using var _shell = shell;
            try
            {
                var (mine, move) = Clash();
                byte[] before = File.ReadAllBytes(Path.Combine(mine.Folder, "optics.json"));
                shell.Transfer.Store = () => mine;
                shell.Transfer.PrefsFile = () => Path.Combine(mine.Folder, "prefs.json");
                shell.OpenTransfer();
                Assert.True(shell.Transfer.OpenMoveFile(move));
                Settle();
                var view = Find<TransferView>(window)!;
                Assert.True(view.FindControl<StackPanel>("MergePart")!.IsEffectivelyVisible);
                var radios = view.GetVisualDescendants().OfType<RadioButton>().Where(r => r.IsEffectivelyVisible).ToList();
                Assert.Equal([Loc.T("Transfer.KeepMine"), Loc.T("Transfer.TakeTheirs"), Loc.T("Transfer.KeepBoth")], radios.Select(r => r.Content as string));
                Assert.All(radios, r => Assert.False(r.IsChecked == true));
                Assert.All(radios, r => Assert.Contains(Loc.T("Transfer.State.Changed"), AutomationProperties.GetHelpText(r)));
                var apply = view.FindControl<Button>("ApplyButton")!;
                Assert.True(apply.IsEffectivelyVisible);
                Assert.False(apply.IsEffectivelyEnabled);
                Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == shell.Transfer.Waiting && t.Text.Length > 0);

                // "bring in everything new" ticks the new record and still leaves the clash to the user
                view.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == Loc.T("Transfer.TakeAll"))
                    .Command!.Execute(null);
                Settle();
                Assert.False(apply.IsEffectivelyEnabled);
                Assert.Equal(before, File.ReadAllBytes(Path.Combine(mine.Folder, "optics.json")));

                radios[2].IsChecked = true;   // keep both
                Settle();
                Assert.True(apply.IsEffectivelyEnabled);
                apply.Command!.Execute(null);
                Settle();
                var scopes = OpticsStore.Open(mine).Data.Scopes;
                Assert.Equal(3, scopes.Count);
                Assert.Contains(scopes, s => s.Rifle == "Mine");
                Assert.Contains(scopes, s => s.Rifle == "Theirs");
                Assert.True(shell.Transfer.CanUndo);
                shell.Transfer.Undo();
                Assert.Equal(before, File.ReadAllBytes(Path.Combine(mine.Folder, "optics.json")));
            }
            finally
            {
                shell.Transfer.Close();
                window.Close();
            }
        });
    }

    [Theory]
    [InlineData("de")]
    [InlineData("fi")]
    [InlineData("ru")]
    public void The_what_if_banner_reads_whole_at_1366_wide_with_its_buttons_inside_the_strip(string lang)
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use(lang);
            var shell = TestHome.Shell();
            using var _shell = shell;
            Assert.True(shell.OpenPath(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload")));
            var window = new Ogive.Features.Shell.MainWindow { DataContext = shell, Width = 1366, Height = 768 };
            try
            {
                window.Show();
                Settle();
                shell.StartWhatIf();
                Settle();
                Settle();
                Assert.True(shell.IsWhatIf);
                var bar = window.FindControl<Grid>("WhatIfBar")!;
                var text = window.FindControl<TextBlock>("WhatIfText")!;
                Assert.True(bar.IsEffectivelyVisible);
                Assert.Equal(shell.WhatIfBanner, text.Text);
                // the words in the banner's own font and width: two lines at most, so nothing is cut
                var layout = new Avalonia.Media.TextFormatting.TextLayout(text.Text, new Typeface(text.FontFamily, text.FontStyle, text.FontWeight), text.FontSize,
                    text.Foreground, textWrapping: TextWrapping.Wrap, maxWidth: text.Bounds.Width);
                Assert.True(layout.TextLines.Count <= 2, $"{lang}: {layout.TextLines.Count} lines in {text.Bounds.Width:0}");
                Assert.True(layout.Height <= text.Bounds.Height + 2, $"{lang}: {layout.Height:0} tall in {text.Bounds.Height:0}");
                Assert.DoesNotContain(text.TextLayout.TextLines, l => l.HasCollapsed);
                Assert.True(text.Bounds.Width > 200, $"{lang}: the banner has only {text.Bounds.Width:0}");
                var strip = bar.Bounds;
                foreach (var b in bar.Children.OfType<Button>())
                {
                    Assert.True(b.IsEffectivelyVisible);
                    var at = b.TranslatePoint(new Point(0, 0), bar)!.Value;
                    Assert.True(at.X >= 0 && at.X + b.Bounds.Width <= strip.Width + 0.5, $"{lang}: {b.Content} is outside the strip");
                    var word = b.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault();
                    if (word != null) Assert.DoesNotContain(word.TextLayout.TextLines, l => l.HasCollapsed);
                }
                shell.ThrowAwayWhatIf();
            }
            finally
            {
                window.Close();
                Loc.Use("en");
            }
        });
    }

    [Fact]
    public void The_portable_note_shows_from_a_removable_drive_and_closes()
    {
        HeadlessUi.Run(() =>
        {
            Loc.Use("en");
            var (window, shell, _) = Start();
            using var _shell = shell;
            try
            {
                var note = window.FindControl<Border>("PortableNoteBar")!;
                Assert.False(note.IsEffectivelyVisible);
                shell.PortableNote = Loc.T("Portable.Note");
                shell.ShowPortableNote = true;
                Settle();
                Assert.True(note.IsEffectivelyVisible);
                Assert.Contains(note.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == Loc.T("Portable.Note"));
                Assert.DoesNotContain("safe", Loc.T("Portable.Note"), StringComparison.OrdinalIgnoreCase);
                var close = note.GetVisualDescendants().OfType<Button>().Single();
                Assert.Equal(Loc.T("Portable.Hide"), AutomationProperties.GetName(close));
                close.Command!.Execute(null);
                Settle();
                Assert.False(note.IsEffectivelyVisible);
            }
            finally { window.Close(); }
        });
    }
}
