using System.Linq;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Ogive.Features.Shell;

namespace Ogive.Features.Measure;

public sealed partial class MeasureView : UserControl
{
    public MeasureView()
    {
        InitializeComponent();
        // the chosen charges, for Merge charges (the chosen charge itself is the table's SelectedIndex)
        ChargeList.SelectionChanged += (_, _) => Vm?.Pick(ChargeList.Selection.SelectedIndexes.ToList());
        // Ctrl/Cmd+Enter in the paste box adds the shots (Enter alone is a new line)
        Paste.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
            {
                Vm?.AddShotsCommand.Execute(null);
                e.Handled = true;
            }
        };
        // (5): Enter commits a string's charge (and its name) as leaving the box does, so the table and
        // Chrono − Sim follow at once, as the Canvas's Charge box does; the text stays in the box
        foreach (var box in new[] { ChargeNameBox, ChargeMassBox })
            box.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None) return;
                CommitBox(box);
                e.Handled = true;
            }, RoutingStrategies.Tunnel);
    }

    /// <summary>Writes what a box holds to the sheet now (its binding otherwise waits for the box to be left).</summary>
    internal static void CommitBox(TextBox box) => BindingOperations.GetBindingExpressionBase(box, TextBox.TextProperty)?.UpdateSource();

    MeasureViewModel? Vm => (DataContext as ShellViewModel)?.Measure;

    /// <summary>Shows the readout of a charge on the Chrono vs Sim chart (screenshots).</summary>
    internal void Probe(int index) => Chart.Probe(index);
}
