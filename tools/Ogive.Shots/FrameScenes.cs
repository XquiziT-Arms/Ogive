using Avalonia.Controls;
using Avalonia.VisualTree;
using Ogive.Core;
using Ogive.Features.Canvas;

namespace Ogive.Shots;

/// <summary>The frame round every pop-up, to look at. <c>--frames</c> shoots a field's tip, a chart's menu,
/// a sheet (Barrel) and a choice box's list open in it, each at 100 % and, with <c>--popups-at=250</c>, as a 1080p
/// screen at 250 % shows it.</summary>
static partial class Program
{
    static void FrameScenes(bool dark, string tag, IReadOnlyList<string> loads)
    {
        using var shell = Shell(dark, _loads);
        shell.OpenPath(loads[2]);
        var win = Window(shell);
        Settle(600);

        // a field's tip, opened from the keyboard
        var scrub = win.GetVisualDescendants().OfType<Ogive.Controls.ScrubField>().First(f => (f.Field as FieldViewModel)?.Def == Fields.StartPressure);
        scrub.Focus(Avalonia.Input.NavigationMethod.Tab);
        Settle(400);
        Shoot(win, $"frame-tip-{tag}");
        ToolTip.SetIsOpen(scrub, false);
        Settle(100);

        // a chart's menu
        var chart = win.GetVisualDescendants().OfType<Ogive.Controls.DrawnChart>().First(c => c.IsEffectivelyVisible && c.Bounds.Width > 100);
        chart.ContextMenu!.Open(chart);
        Settle(300);
        Shoot(win, $"frame-menu-{tag}");
        chart.ContextMenu.Close();
        Settle(100);

        // a sheet, and a choice box's list open in it
        shell.OpenBarrel();
        Settle(400);
        Shoot(win, $"frame-sheet-{tag}");
        var combo = win.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible);
        combo.IsDropDownOpen = true;
        Settle(300);
        Shoot(win, $"frame-list-{tag}");
        combo.IsDropDownOpen = false;
        Settle(100);

        // the command box, whose key bar sits on the frame's bottom corners
        shell.Barrel.Close();
        shell.ShowPalette("projectile");
        shell.Palette.Query = "berger 180";
        Settle(300);
        Shoot(win, $"frame-palette-{tag}");
        shell.Palette.Close();
        win.Close();
    }

    /// <summary>Saves the scene, and with <c>--popups-at</c> also at that scale (Save does that itself only for a sheet).</summary>
    static void Shoot(Avalonia.Controls.Window win, string name)
    {
        Save(win, name);
        if (_popupsAt > 0 && !_fit && !Ogive.SelfTest.FitAudit.HasPopup(win)) SavePopupAt(win, name);
    }
}
