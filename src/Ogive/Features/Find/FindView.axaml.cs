using Avalonia.Controls;
using Avalonia.Input;

namespace Ogive.Features.Find;

public sealed partial class FindView : UserControl
{
    public FindView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as FindViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // a double click on a record opens it where it lives
        AddHandler(DoubleTappedEvent, (_, e) =>
        {
            if (e.Source is Control { DataContext: FindRow row } && DataContext is FindViewModel vm) { vm.OpenSelected(row); e.Handled = true; }
        });
    }
}
