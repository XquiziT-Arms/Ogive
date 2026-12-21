using Avalonia.Controls;

namespace Ogive.Features.Typo;

/// <summary>The typo check sheet.</summary>
public sealed partial class TypoView : UserControl
{
    public TypoView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as TypoViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
    }
}
