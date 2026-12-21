using Avalonia.Controls;

namespace Ogive.Features.Insights;

/// <summary>The patterns sheet. A click on the scrim closes it.</summary>
public sealed partial class InsightsView : UserControl
{
    public InsightsView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as InsightsViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
        // While the patterns are read Cancel is the only button that takes the keys; when the reading
        // ends it hides, and the keys go to Refresh (on again) rather than out of the sheet, as in Season
        Ogive.Controls.SheetFocus.HandOnHide(InsightsCancel, InsightsRefresh);
    }
}
