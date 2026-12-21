using Avalonia.Controls;
using Ogive.Features.Shell;

namespace Ogive.Features.Update;

/// <summary>The update pop-up (<see cref="ShellViewModel.UpdateOpen"/>).</summary>
public sealed partial class UpdateView : UserControl
{
    public UpdateView()
    {
        InitializeComponent();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        Scrim.PointerPressed += (_, _) => { if (DataContext is ShellViewModel s) s.UpdateOpen = false; };
    }
}
