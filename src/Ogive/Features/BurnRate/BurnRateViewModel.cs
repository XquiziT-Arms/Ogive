using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;

namespace Ogive.Features.BurnRate;

/// <summary>The burn-rate sheet: the two values Kolbe's model runs this load with, the powder's base (single or double)
/// and its burn-rate coefficient Ba, with a plain account of where they come from. A typed value
/// goes into the load alone; the Kolbe default and the named User lines live in the Kolbe powders list, one button away.
/// Rules and storage are GMP's (<see cref="Core.BurnRate"/>).</summary>
public sealed partial class BurnRateViewModel : ObservableObject
{
    LoadSession? _session;
    Bnp1PowderStore? _store;

    /// <summary>Called after the load got or lost its own Ba: the loads run again.</summary>
    public Action<string> Changed { get; set; } = _ => { };
    /// <summary>Opens the Kolbe powders list at this load's powder (the shell).</summary>
    public Action OpenList { get; set; } = () => { };

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _powderName = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Single), nameof(Double), nameof(ForceText), nameof(QexText), nameof(GasText))] Bnp1Base _base;
    [ObservableProperty] string _baText = "";
    /// <summary>Which of the powder's values the load uses: "Kolbe default", a User line's name, "your Ba".</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUsed))] string _usedText = "";
    public bool HasUsed => UsedText.Length > 0;
    [ObservableProperty] string _sourceText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProblem))] string _problem = "";
    /// <summary>The load keeps its own Ba, which can be taken out again.</summary>
    [ObservableProperty] bool _canForget;
    [ObservableProperty] string _forgetText = "";
    [ObservableProperty] string _defaultNote = "";
    /// <summary>GMP's note: a User line the load does not use (or that changed since it was picked), empty when there is
    /// nothing to say; its button takes the line into the load, or opens the list when there are several.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDiffers))] string _differsNote = "";
    [ObservableProperty] string _useYoursText = "";
    public bool HasDiffers => DiffersNote.Length > 0;
    /// <summary>The User line in use was calibrated with another heat loss or covolume setting.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSettingsNote))] string _settingsNote = "";
    public bool HasSettingsNote => SettingsNote.Length > 0;
    /// <summary>A powder is chosen, so the list has rows for it.</summary>
    [ObservableProperty] bool _hasPowder;

    public bool Single => Base == Bnp1Base.Single;
    public bool Double => Base == Bnp1Base.Double;
    public bool HasProblem => Problem.Length > 0;
    public string Unit => Core.BurnRate.Unit;
    /// <summary>The propellant force Kolbe's model runs with for the base shown, and the Qex that goes with it.</summary>
    public string ForceText => Core.BurnRate.ShowForce(Base) + " kJ/kg";
    public string QexText => Core.BurnRate.ShowQex(Base) + " kJ/kg";
    public string ForceTip => Loc.F("KolbeList.ForceTip", Core.BurnRate.ShowForce(Bnp1Base.Single), Core.BurnRate.ShowForce(Bnp1Base.Double));
    public string QexTip => Loc.F("KolbeList.QexTip", Core.BurnRate.ShowQex(Bnp1Base.Single), Core.BurnRate.ShowQex(Bnp1Base.Double));
    /// <summary>The isentropic exponent γ (from the base) and the pressure exponent n Kolbe's model runs with.</summary>
    public string GasText => Core.BurnRate.ShowGamma(Base) + " / " + Core.BurnRate.ShowN;
    public string GasTip => Loc.F("KolbeList.GasTip", Core.BurnRate.ShowGamma(Bnp1Base.Single), Core.BurnRate.ShowGamma(Bnp1Base.Double), Core.BurnRate.ShowN);
    [RelayCommand] void UseSingle() => Base = Bnp1Base.Single;
    [RelayCommand] void UseDouble() => Base = Bnp1Base.Double;
    partial void OnBaTextChanged(string value) => Problem = "";
    partial void OnBaseChanged(Bnp1Base value) => Problem = "";

    public void Open(LoadSession session, Bnp1PowderStore store)
    {
        _session = session;
        _store = store;
        Load();
        IsOpen = true;
    }

    void Load()
    {
        if (_session is not { } s || _store is not { } store) return;
        var state = Core.BurnRate.Read(store, s.Doc);
        HasPowder = state.Powder is not null;
        PowderName = state.Powder is { } p ? $"{p.Maker} {p.Name}".Trim() : Loc.T("BurnRate.NoPowderChosen");
        Base = state.Entry?.Base ?? state.DefaultBase;
        BaText = state.Entry is { } e ? Core.BurnRate.Show(e.Ba) : "";
        UsedText = Core.BurnRate.Used(state);
        SourceText = Core.BurnRate.Source(state);
        (DiffersNote, UseYoursText) = Core.BurnRate.Note(state);
        SettingsNote = Core.BurnRate.SettingsNote(state, s.Settings.Bnp1HeatLoss, s.Settings.Bnp1Covolume);
        CanForget = state.Own;
        ForgetText = Loc.T(state.Powder is { } key && store.Default(key) is not null ? "BurnRate.GoBackToTheStarting" : "BurnRate.GoBackToSeeding");
        DefaultNote = Loc.T(state.DefaultBase == Bnp1Base.Double ? "BurnRate.Default.Double" : "BurnRate.Default.Single");
        Problem = "";
        OnPropertyChanged(nameof(ForceTip));   // the language may have changed since the last opening
        OnPropertyChanged(nameof(QexTip));
        OnPropertyChanged(nameof(GasTip));
    }

    [RelayCommand]
    void Save()
    {
        if (_session is not { } s || _store is not { } store) return;
        if (Core.BurnRate.Save(store, s.Doc, Base, BaText, out bool changed) is { } problem) { Problem = problem; return; }
        Close();
        if (changed) Changed(Loc.T("BurnRate.BurnRateSavedEveryLoad"));
    }

    [RelayCommand]
    void Forget()
    {
        if (_session is not { } s || _store is not { } store) return;
        if (Core.BurnRate.Forget(s.Doc, out bool changed) is { } problem) { Problem = problem; return; }
        Close();
        if (!changed) return;
        // a powder without a Kolbe default goes to the newest User line when the load keeps no seed: say so
        var now = Core.BurnRate.Read(store, s.Doc);
        Changed(Loc.T("BurnRate.YourBurnRateForThis") + (now is { Own: false, Line: { } line } ? " " + Loc.F("BurnRate.NowUsesLine", Bnp1Powders.LineName(line)) : ""));
    }

    /// <summary>GMP's "Use": the load takes the User line the note names, one undo step; with several to choose from the
    /// list opens instead.</summary>
    [RelayCommand]
    void UseYours()
    {
        if (_session is not { } s || _store is not { } store) return;
        if (Core.BurnRate.Read(store, s.Doc).Choose) { ChooseFromList(); return; }
        if (Core.BurnRate.UseYours(store, s.Doc, out bool changed) is { } problem) { Problem = problem; return; }
        Load();
        if (changed) Changed(Loc.T("W79Model.LoadTookYourBa"));
    }

    /// <summary>Closes the sheet and opens the Kolbe powders list, where the default and every User line can be picked.</summary>
    [RelayCommand]
    void ChooseFromList()
    {
        Close();
        OpenList();
    }

    [RelayCommand] public void Close() { IsOpen = false; _session = null; _store = null; }
}
