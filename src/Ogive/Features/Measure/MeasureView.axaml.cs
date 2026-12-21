using Avalonia.Controls;
using Avalonia.Input;
using Ogive.Features.Shell;

namespace Ogive.Features.Measure;

public sealed partial class MeasureView : UserControl
{
    public MeasureView()
    {
        InitializeComponent();
        // Ctrl/Cmd+Enter in the paste box adds the shots (Enter alone is a new line)
        Paste.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
            {
                Vm?.AddShotsCommand.Execute(null);
                e.Handled = true;
            }
        };
    }

    MeasureViewModel? Vm => (DataContext as ShellViewModel)?.Measure;

    /// <summary>Shows the readout of a charge on the Chrono vs Sim chart (screenshots).</summary>
    internal void Probe(int index) => Chart.Probe(index);
}
