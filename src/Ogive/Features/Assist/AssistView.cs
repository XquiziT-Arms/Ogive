using Avalonia.Controls;

namespace Ogive.Features.Assist;

/// <summary>What the five assistant sheets share: a press on the scrim closes the sheet, and showing it puts the
/// keyboard in its first box (the control named First, else the first box shown, else the choice that is on).</summary>
static class AssistView
{
    public static void Wire(UserControl view, Border scrim)
    {
        scrim.PointerPressed += (_, _) => (view.DataContext as AssistSheet)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(view);
    }
}
