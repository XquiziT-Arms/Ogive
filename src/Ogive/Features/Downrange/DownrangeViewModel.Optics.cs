using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Downrange;

/// <summary>A row of the scope's clicks, as shown: the range, and the elevation and windage holds as clicks of the scope's
/// real click (+ up, + right: what GMP's holds mean).</summary>
public sealed record DownrangeClickLine(string Range, string Elevation, string Windage, string Spoken)
{
    public string[] Cells => [Range, Elevation, Windage];
}

/// <summary>The scope on the dope card. The user picks one of the scopes of the Optics &amp; zero
/// sheet (optics.json, read as it is on disk, never written here); the choice is kept with the load's record. GMP's own holds
/// (Ext.TrajectoryRow: mil or MOA, as the scope's click is) are shown as clicks of the scope's real click, its nominal click
/// times the tall-target factor when one was kept; the card gets the two columns and a line saying which click it used.
/// Plain division, no hold advice.</summary>
public sealed partial class DownrangeViewModel
{
    public System.Collections.ObjectModel.ObservableCollection<DownrangeChoice> ScopeChoices { get; } = [];

    [ObservableProperty] bool _hasScopes;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasScopeNote))] string _scopeNote = "";
    [ObservableProperty] string _scopeText = "";
    [ObservableProperty] bool _canTakeScopeSight;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasClicks))] IReadOnlyList<DownrangeClickLine> _clickLines = [];
    [ObservableProperty] IReadOnlyList<string> _clickHeaders = [];

    public bool HasScopeNote => ScopeNote.Length > 0;
    public bool HasClicks => ClickLines.Count > 0;

    OpticsFile? _optics;

    /// <summary>The scope chosen for the card (null: none, or it was deleted).</summary>
    internal ScopeRecord? ChosenScope => _optics != null && Shown.Scope is { Length: > 0 } id ? OpticsStore.Find(_optics, id) : null;

    /// <summary>The scopes, read as they are on disk (nothing renamed or written); null when there are none.</summary>
    OpticsFile? ReadOptics()
    {
        try { return SideStore.ReadOne(OpticsStore.Kind, Store().PathOf(OpticsStore.Name)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Fills the scope part of the sheet (after the trajectory was flown).</summary>
    void ShowScope()
    {
        var r = Shown;
        _optics = CurrentLoad() != null ? ReadOptics() : null;
        ScopeChoices.Clear();
        ScopeChoices.Add(new DownrangeChoice("") { Title = Loc.T("Downrange.NoScope") });
        if (_optics != null)
            foreach (var s in OpticsStore.Ordered(_optics))
            {
                string name = s.Name.Trim().Length > 0 ? s.Name.Trim() : Loc.T("Optics.NoName");
                ScopeChoices.Add(new DownrangeChoice(s.Id) { Title = s.Rifle.Trim().Length > 0 ? $"{name} · {s.Rifle.Trim()}" : name });
            }
        HasScopes = ScopeChoices.Count > 1;
        var scope = ChosenScope;
        string on = scope?.Id ?? "";
        foreach (var c in ScopeChoices) c.On = c.Id == on;
        CanTakeScopeSight = scope?.SightHeightM is { } h && CanEdit && CurrentLoad() != null
            && Math.Abs(h - r.SightHeightM) > 1e-9;
        string unit = scope != null ? Features.Optics.OpticsViewModel.UnitLabel(scope.ClickUnit) : "";
        ClickHeaders = [Loc.F("Downrange.ColRange", RangeUnit), Loc.F("Downrange.ColElevClicks", unit), Loc.F("Downrange.ColWindClicks", unit)];
        ScopeNote = r.Scope.Length > 0 && scope == null ? Loc.T("Downrange.ScopeGone")
            : scope != null && OpticsStore.RealClick(scope) == null ? Loc.T("Downrange.ScopeNoClick") : "";
        ScopeText = scope != null && OpticsStore.RealClick(scope) is { } real ? ScopeLine(scope, real) : "";
        ClickLines = scope != null && OpticsStore.RealClick(scope) is { } click && Result is { } result
            ? result.Solution.Rows.Select(row =>
            {
                string range = F(RangeDef.FromBase(row.RangeM), 0);
                string e = Format.Signed(F(OpticsMath.Clicks(OpticsMath.Elevation(row, scope.ClickUnit), click), 1));
                string w = Format.Signed(F(OpticsMath.Clicks(OpticsMath.Windage(row, scope.ClickUnit), click), 1));
                return new DownrangeClickLine(range, e, w, Loc.F("Downrange.ClickSpoken", range + " " + RangeUnit, e, w));
            }).ToList()
            : [];
    }

    /// <summary>The line saying which click the clicks are of: "Clicks of Scope: 0.25 MOA × 0.9549 = 0.2387 MOA (model estimate)".</summary>
    static string ScopeLine(ScopeRecord s, double real)
    {
        string name = s.Name.Trim().Length > 0 ? s.Name.Trim() : Loc.T("Optics.NoName");
        string unit = Features.Optics.OpticsViewModel.UnitLabel(s.ClickUnit);
        string P(double v) => Features.Optics.OpticsViewModel.Plain(v, 4);
        return s.Factor is { } f && s.ClickValue is { } c
            ? Loc.F("Downrange.ScopeFactor", name, P(c), unit, P(f), P(real))
            : Loc.F("Downrange.ScopePlain", name, P(real), unit);
    }

    /// <summary>The card's extra condition line for the scope (none when no scope is chosen).</summary>
    internal IEnumerable<string> ScopeConditions() => ChosenScope is { } s && OpticsStore.RealClick(s) is { } real && HasClicks ? [ScopeLine(s, real)] : [];

    /// <summary>The trajectory's heads and rows for the card, with the scope's two click columns when one is chosen.</summary>
    internal (IReadOnlyList<string> Heads, IReadOnlyList<string[]> Rows) CardTable()
    {
        var rows = Lines.Select(l => l.Cells).ToList();
        if (!HasClicks || ClickLines.Count != rows.Count) return (Headers, rows);
        return ([.. Headers, ClickHeaders[1], ClickHeaders[2]], rows.Select((r, i) => (string[])[.. r, ClickLines[i].Elevation, ClickLines[i].Windage]).ToList());
    }

    [RelayCommand]
    public void ChooseScope(DownrangeChoice choice)
    {
        if (CurrentLoad() == null) return;
        if (!Commit()) return;
        Edit(r => r.Scope = choice.Id);
    }

    /// <summary>Writes the chosen scope's sight height into the Sight box (one undo step).</summary>
    [RelayCommand]
    public void TakeScopeSight()
    {
        if (!CanTakeScopeSight || ChosenScope?.SightHeightM is not { } h || !OpticsStore.SightOk(h)) return;
        if (!Commit()) return;
        if (Edit(r => r.SightHeightM = h))
            Say?.Invoke(Loc.F("Downrange.TookScopeSight", $"{Format.Number(DropDef.FromBase(h), Math.Max(0, DropDef.Decimals - 1))} {DropUnit}"));
    }
}
