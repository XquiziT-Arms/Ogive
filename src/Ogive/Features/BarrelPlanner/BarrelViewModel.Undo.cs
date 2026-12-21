using CommunityToolkit.Mvvm.Input;
using Ogive.Core.Editing;

namespace Ogive.Features.BarrelPlanner;

/// <summary>The powders chosen for the chart can be taken back and put back. The lines keep no file,
/// so each step keeps the lines before it (powder, colour, charge typed); opening the sheet again starts a new history. A
/// line still there keeps the charge typed in it now.</summary>
public sealed partial class BarrelViewModel
{
    readonly SnapshotUndo<IReadOnlyList<(TradeLine Line, int Ink, string Charge)>> _lineSteps = new();

    public bool CanUndo => _lineSteps.CanUndo && !Running;
    public bool CanRedo => _lineSteps.CanRedo && !Running;
    internal IReadOnlyList<EditStep> DoneSteps => _lineSteps.Done;
    internal IReadOnlyList<EditStep> UndoneSteps => _lineSteps.Undone;

    IReadOnlyList<(TradeLine, int, string)> LinesNow() => Lines.Select(l => (l.Line, l.Ink, l.ChargeText)).ToList();

    /// <summary>The lines are about to change by <paramref name="what"/>.</summary>
    void RememberLines(string what)
    {
        _lineSteps.Push(LinesNow(), what);
        ShowLineSteps();
    }

    void ForgetLineSteps()
    {
        _lineSteps.Clear();
        ShowLineSteps();
    }

    void ShowLineSteps()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    [RelayCommand]
    public void Undo() => StepLines(undo: true);

    [RelayCommand]
    public void Redo() => StepLines(undo: false);

    void StepLines(bool undo)
    {
        if (Running) return;
        var now = LinesNow();
        if (!(undo ? _lineSteps.TryUndo(now, out var state) : _lineSteps.TryRedo(now, out state))) return;
        // A step adds or removes a line, so a line still there keeps the charge typed in it now; only
        // a line the step brings back gets the charge it had
        var still = new Dictionary<string, BarrelLineItem>(StringComparer.Ordinal);
        foreach (var l in Lines) still.TryAdd(l.Line.Key, l);
        Lines.Clear();
        foreach (var (line, ink, charge) in state)
        {
            if (still.Remove(line.Key, out var kept)) { kept.Ink = ink; Lines.Add(kept); }
            else Lines.Add(new BarrelLineItem(line, this, charge) { Ink = ink });
        }
        LineNote = "";
        RunStateChanged();
        ShowLineSteps();
        Say?.Invoke(Loc.T(undo ? "Editing.Undone" : "Editing.Redone"));
        Show();
    }
}
