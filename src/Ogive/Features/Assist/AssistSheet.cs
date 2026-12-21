using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;

namespace Ogive.Features.Assist;

/// <summary>What GMP's ★ assistants share in Ogive: a sheet over the canvas on one load, closed by Cancel, Escape or
/// a click beside it, with what is wrong said in words. Each writes back through the load (<see cref="LoadEdit"/>),
/// in one undo step.</summary>
public abstract partial class AssistSheet : ObservableObject
{
    protected LoadSession? Session { get; private set; }

    [ObservableProperty] bool _isOpen;
    /// <summary>The load refused a write, or the engine failed: shown in <see cref="Problem"/>.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem), nameof(HasProblem))] string _error = "";

    /// <summary>What is wrong, in words (never by colour alone); "" when Apply is ready.</summary>
    public abstract string Problem { get; }
    public bool HasProblem => Problem.Length > 0;
    /// <summary>A plain note beside Apply (not a problem: Apply stays as it is).</summary>
    public virtual string Note => "";

    protected void Begin(LoadSession session)
    {
        Session = session;
        Error = "";
        Grouped.Clear();
    }

    [RelayCommand]
    public virtual void Close()
    {
        IsOpen = false;
        Session = null;
    }

    protected void Changed(params string[] names)
    {
        foreach (var n in names) OnPropertyChanged(n);
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(HasProblem));
        OnPropertyChanged(nameof(Note));
    }

    protected static CultureInfo Culture => Loc.Culture;
    /// <summary>The grouped numbers this sheet put in its boxes ("3,626"), read back as shown; typing is read by GMP's rules.</summary>
    protected ShownNumbers Grouped { get; } = new();
    /// <summary>A box's number; null when it is not one.</summary>
    protected double? Num(string text) => Grouped.TryParse(text, out double v) && double.IsFinite(v) ? v : null;
    /// <summary>A value as GMP's assistant boxes show it: up to the unit's decimals (at least one), no padding zeros.</summary>
    protected static string Show(double v, int decimals) => v.ToString("0." + new string('#', Math.Max(decimals, 1)), Culture);

    /// <summary>Runs the writes in one undo step; false, and the sheet stays open with the reason, when the load
    /// refused one.</summary>
    protected bool Write(Action<LoadSession> write)
    {
        if (Session is not { } s) return false;
        try
        {
            using (s.UndoStep()) write(s);
        }
        catch (InvalidOperationException e) { Error = e.Message; return false; }
        Close();
        return true;
    }
}
