using Avalonia;
using Avalonia.Controls;

namespace Ogive.Features.Access;

/// <summary>The Accessibility page. The scrim closes it; the keys are the shell's (Esc) and the
/// controls' own (Tab, Space on a box, the arrows on "Preview as"). It opens at its top.</summary>
public sealed partial class AccessView : UserControl
{
    public AccessView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as AccessViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && IsVisible) AccessScroll.Offset = default(Vector); };
    }
}
