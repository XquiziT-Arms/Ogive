using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Grt.Core;
using Ogive.Controls;
using Ogive.Features.Shell;

namespace Ogive.Features.Canvas;

public sealed partial class CanvasView : UserControl
{
    public CanvasView()
    {
        InitializeComponent();
        Slider.Requested += v => Vm?.RequestCharge(v);
        Slider.DragStarted += () => Vm?.SliderDragStarted();
        Slider.DragEnded += () => Vm?.SliderDragEnded();
        // on a small window the gauge gives way, so the pressure's unit never slips under it
        SizeChanged += (_, e) =>
        {
            GaugeBox.Width = GaugeBox.Height = e.NewSize.Width < 1340 ? 92 : 112;
        };
        PinRow.SizeChanged += (_, _) => FitTools();
        ViewSeg.SizeChanged += (_, _) => FitTools();
        FollowLayout();   // The canvas laid out the user's way
        DataContextChanged += (_, _) => WireFocus();
    }

    /// <summary>The room Gordon's chip and the pins keep beside the result's tools before the tools give up their words.</summary>
    internal const double PinRoom = 220;

    /// <summary>The tools in the pin row show their words while the row has room for them, the view
    /// switch and some pins; else only their icons (the tip and the spoken name stay). The view switch's
    /// words give way first (es "Tiempo en el cañón" took the tools' words at 1440), then the tools'; the switch takes its
    /// words back if only the tools' words were too many.</summary>
    void FitTools()
    {
        var labels = Tools.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("toollabel")).ToList();
        var views = ViewSeg.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("viewlabel")).ToList();
        if (labels.Count == 0 || PinRow.Bounds.Width <= 0 || ViewSeg.Bounds.Width <= 0) return;
        double words = labels.Sum(WordWidth), viewWords = views.Sum(WordWidth);
        double viewBare = ViewSeg.Bounds.Width - views.Where(t => t.IsVisible).Sum(WordWidth);   // the switch with icons only
        double icons = labels.Count * 40 + 32 + 6 * labels.Count + 12;
        var (viewFit, toolFit) = Stage(PinRow.Bounds.Width - 12 - icons - PinRoom, viewBare, viewWords, words);
        foreach (var t in views) t.IsVisible = viewFit;
        foreach (var t in labels) t.IsVisible = toolFit;
    }

    static double WordWidth(TextBlock t)
    {
        t.Measure(Size.Infinity);
        return (t.IsVisible ? t.DesiredSize.Width : MeasureHidden(t)) + 7;
    }

    /// <summary>Which words fit in <paramref name="room"/> (the row less the tools' icons and the pins'
    /// room): all; the tools' words with the switch's icons; the switch's words alone; or none.</summary>
    internal static (bool View, bool Tools) Stage(double room, double viewBare, double viewWords, double toolWords) =>
        viewBare + viewWords + toolWords <= room ? (true, true)
        : viewBare + toolWords <= room ? (false, true)
        : viewBare + viewWords <= room ? (true, false)
        : (false, false);

    /// <summary>Which words the view switch and the tools show (tests).</summary>
    internal (bool View, bool Tools) WordsShown =>
        (ViewSeg.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("viewlabel")).All(t => t.IsVisible),
         Tools.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("toollabel")).All(t => t.IsVisible));

    static double MeasureHidden(TextBlock t)
    {
        var probe = new TextBlock { Text = t.Text, FontSize = t.FontSize, FontFamily = t.FontFamily, FontWeight = t.FontWeight };
        probe.Measure(Size.Infinity);
        return probe.DesiredSize.Width;
    }

    // A typo flag's "Show field" lands on the field's box
    CanvasViewModel? _focusFrom;
    void WireFocus()
    {
        if (_focusFrom != null) _focusFrom.FocusRequested -= FocusField;
        _focusFrom = Vm;
        if (_focusFrom != null) _focusFrom.FocusRequested += FocusField;
    }

    void FocusField(FieldDef f) => Dispatcher.UIThread.Post(() =>
    {
        var box = Inspector.GetVisualDescendants().OfType<ScrubField>().FirstOrDefault(b => (b.Field as FieldViewModel)?.Def == f);
        if (box != null) { box.BringIntoView(); box.Focus(Avalonia.Input.NavigationMethod.Tab); }
        else if (f == Fields.Charge) Slider.Focus(Avalonia.Input.NavigationMethod.Tab);
    }, DispatcherPriority.Loaded);

    CanvasViewModel? Vm => (DataContext as ShellViewModel)?.Canvas;
}
