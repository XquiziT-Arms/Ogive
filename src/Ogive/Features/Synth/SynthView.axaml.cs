using Avalonia.Controls;

namespace Ogive.Features.Synth;

public sealed partial class SynthView : UserControl
{
    /// <summary>The sheet is at most 770 tall (its body then needs no scroll of its own), and never taller than the window less
    /// its margins (72 above, 24 below).</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter Room = new Avalonia.Data.Converters.FuncValueConverter<double, double>(h => Math.Max(300, Math.Min(770, h - 96)));
    /// <summary>The body below the heading: the room the sheet has for it, but never less than its two columns need with
    /// each list at its least, so in a short window it scrolls as a whole instead of its rows being drawn over each other.</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter Body = new Avalonia.Data.Converters.FuncValueConverter<double, double>(h => Math.Max(BodyLeast, h));
    // 610, as ja's taller lines (the fit with Access on, 960x540) left the diagram 3 short of its least height at 600.
    internal const double BodyLeast = 610;
    public SynthView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as SynthViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
    }
}
