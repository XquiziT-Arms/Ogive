using Avalonia.Controls;
using Ogive.Features.Shell;

namespace Ogive.Features.About;

public sealed partial class AboutView : UserControl
{
    public AboutView()
    {
        InitializeComponent();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        Scrim.PointerPressed += (_, _) => { if (DataContext is ShellViewModel s) s.AboutOpen = false; };
        // the mark draws itself each time the page opens
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && IsVisible) Mark.DrawOnce(); };
    }
}
