using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;

namespace Ogive.Features.Access;

/// <summary>How the window looks for reading: the typeface, the spacing and the size of what is clicked.</summary>
public sealed record AccessLook(bool EasyRead, bool WideSpacing, bool BigTargets)
{
    public static readonly AccessLook Plain = new(false, false, false);
}

/// <summary>One data colour of the charts on the Accessibility page: its swatch (colour, line style and marker, as
/// <see cref="Design.ChartInk"/> draws them) and what it is used for.</summary>
public sealed partial class AccessInk(int index) : ObservableObject
{
    public int Index => index;
    public string Name => Loc.T($"Access.Ink.{index}");
    public string Line => Loc.T(index == 0 ? "Access.Ink.Solid" : "Access.Ink.Dashed");
    public string Spoken => $"{Name}, {Line}";
    public void Relocalize() { OnPropertyChanged(nameof(Name)); OnPropertyChanged(nameof(Line)); OnPropertyChanged(nameof(Spoken)); }
}

/// <summary>One "Preview as" choice: the swatches as they are, or as one of the three colour visions sees them.</summary>
public sealed partial class VisionChoice(Vision vision) : ObservableObject
{
    public Vision Vision => vision;
    public string Text => Loc.T($"Access.Vision.{vision}");
    public string Spoken => Loc.F("Access.Vision.Spoken", Text);
    [ObservableProperty] bool _on;
    public void Relocalize() { OnPropertyChanged(nameof(Text)); OnPropertyChanged(nameof(Spoken)); }
}

/// <summary>The Accessibility page. Its options are the user's, kept in the preferences and put
/// to work by the shell as they are switched: an easier-to-read typeface, wider spacing, bigger click targets, every
/// chart as its table, and less motion (the same switch as the search box's). It also shows the charts' data colours
/// with their line styles and markers, previewed as the three common colour visions see them, and where the keys are
/// listed. It never touches the load open.</summary>
public sealed partial class AccessViewModel : ObservableObject
{
    [ObservableProperty] bool _isOpen;
    [ObservableProperty] bool _easyRead;
    [ObservableProperty] bool _wideSpacing;
    [ObservableProperty] bool _bigTargets;
    [ObservableProperty] bool _chartTables;
    [ObservableProperty] bool _reduceMotion;
    [ObservableProperty] Vision _preview = Vision.Normal;

    public IReadOnlyList<AccessInk> Inks { get; } = Enumerable.Range(0, Design.ChartInk.Count).Select(i => new AccessInk(i)).ToList();
    public IReadOnlyList<VisionChoice> Visions { get; } = ColourVision.All.Select(v => new VisionChoice(v) { On = v == Vision.Normal }).ToList();

    /// <summary>An option was switched: the shell keeps it and puts it to work.</summary>
    public Action<AccessViewModel>? Changed { get; set; }
    /// <summary>Less motion was switched here (the shell owns that switch).</summary>
    public Action<bool>? MotionChanged { get; set; }
    /// <summary>"Keyboard shortcuts": the shell's list of keys.</summary>
    public Action? ShowKeys { get; set; }

    bool _quiet;

    public AccessLook Look => new(EasyRead, WideSpacing, BigTargets);

    /// <summary>Takes the options as the preferences have them, without telling anyone.</summary>
    public void Load(Prefs prefs, bool reduceMotion)
    {
        _quiet = true;
        try
        {
            EasyRead = prefs.EasyRead;
            WideSpacing = prefs.WideSpacing;
            BigTargets = prefs.BigTargets;
            ChartTables = prefs.ChartTables;
            ReduceMotion = reduceMotion;
        }
        finally { _quiet = false; }
    }

    /// <summary>The shell's less-motion switch moved elsewhere (the search box): shown here, not sent back.</summary>
    public void ShowMotion(bool reduced)
    {
        _quiet = true;
        try { ReduceMotion = reduced; }
        finally { _quiet = false; }
    }

    public void Open()
    {
        ChoosePreview(Visions[0]);
        IsOpen = true;
    }

    [RelayCommand] public void Close() => IsOpen = false;

    [RelayCommand] void ToggleEasyRead() => EasyRead = !EasyRead;
    [RelayCommand] void ToggleWideSpacing() => WideSpacing = !WideSpacing;
    [RelayCommand] void ToggleBigTargets() => BigTargets = !BigTargets;
    [RelayCommand] void ToggleChartTables() => ChartTables = !ChartTables;
    [RelayCommand] void ToggleReduceMotion() => ReduceMotion = !ReduceMotion;
    [RelayCommand] void Keys() => ShowKeys?.Invoke();

    [RelayCommand]
    public void ChoosePreview(VisionChoice? choice)
    {
        if (choice == null) return;
        foreach (var v in Visions) v.On = ReferenceEquals(v, choice);
        Preview = choice.Vision;
    }

    partial void OnEasyReadChanged(bool value) => Tell();
    partial void OnWideSpacingChanged(bool value) => Tell();
    partial void OnBigTargetsChanged(bool value) => Tell();
    partial void OnChartTablesChanged(bool value) => Tell();
    partial void OnReduceMotionChanged(bool value) { if (!_quiet) MotionChanged?.Invoke(value); }

    void Tell()
    {
        OnPropertyChanged(nameof(Look));
        if (!_quiet) Changed?.Invoke(this);
    }

    public void Relocalize()
    {
        foreach (var i in Inks) i.Relocalize();
        foreach (var v in Visions) v.Relocalize();
    }
}
