using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;

namespace Ogive.Features.Shell;

/// <summary>Each unit its own switch (the Units panel by the top bar's Imperial | Metric), as Gordon's Reloading Tool
/// lets every unit be picked. Display only: the values stay as they are, only the unit they show in changes.</summary>
public partial class ShellViewModel
{
    IReadOnlyList<UnitRowChoice>? _unitRowChoices;

    /// <summary>The Units panel's lines, one per row (<see cref="UnitRows.All"/>).</summary>
    public IReadOnlyList<UnitRowChoice> UnitRowChoices => _unitRowChoices ??= UnitRows.All.Select(r => new UnitRowChoice(r, this)).ToArray();

    /// <summary>Whether <paramref name="row"/> shows its imperial unit now.</summary>
    public bool UnitRowImperial(string row) => UnitRows.Of(row, Imperial, Prefs.UnitChoices);

    /// <summary>The Units panel is to open (the search box's "Choose each unit"): the window opens it by the units
    /// switch, also when a narrow bar has no room for the ruler button.</summary>
    public event Action? UnitsPanelAsked;

    public void OpenUnitsPanel() => UnitsPanelAsked?.Invoke();

    bool AllRows(bool imperial) => UnitRows.All.Where(r => r.Id != UnitRows.Capacity).All(r => UnitRowImperial(r.Id) == imperial);

    /// <summary>The top bar's Imperial is lit: every row but the case capacity is imperial.</summary>
    public bool AllImperial => AllRows(true);
    /// <summary>The top bar's Metric is lit: every row but the case capacity is metric.</summary>
    public bool AllMetric => AllRows(false);

    /// <summary>The top bar's Imperial or Metric: every row but the case capacity (it keeps its own choice, grains of
    /// water unless cm³ was picked).</summary>
    public void SetAllUnits(bool imperial)
    {
        if (Imperial != imperial) { Imperial = imperial; return; }   // OnImperialChanged sets the rows
        if (Prefs.UnitChoices.Keys.All(k => k == UnitRows.Capacity)) return;
        Prefs.UnitChoices = Prefs.UnitChoices.Where(p => p.Key == UnitRows.Capacity).ToDictionary(p => p.Key, p => p.Value);
        Prefs.Save();
        UnitsChanged();
    }

    /// <summary>One row of the Units panel. The settings keep only what differs from the all-switch; when every row
    /// but the capacity has been switched, the all-switch itself turns.</summary>
    public void SetUnitRow(string row, bool imperial)
    {
        if (!UnitRows.Known(row) || UnitRowImperial(row) == imperial) return;
        var rows = new Dictionary<string, bool>(Prefs.UnitChoices);
        if (row == UnitRows.Capacity) { if (imperial) rows.Remove(row); else rows[row] = false; }
        else if (imperial == Imperial) rows.Remove(row);
        else rows[row] = imperial;
        Prefs.UnitChoices = rows;
        if (UnitRows.All.Where(r => r.Id != UnitRows.Capacity).All(r => rows.TryGetValue(r.Id, out var v) && v != Imperial))
        {
            Imperial = !Imperial;   // every row went the other way: that is the all-switch (OnImperialChanged saves)
            return;
        }
        Prefs.Save();
        UnitsChanged();
    }

    // ── Each field its own unit (as in Gordon's: a click on a field's unit switches that field) ──

    /// <summary>A click on <paramref name="field"/>'s unit: it shows in its next unit (GMP's Cycle), every other field
    /// as it was. Kept in the settings; the rows and the all-switch leave it alone. Display only.</summary>
    public void SwitchFieldUnit(FieldDef field)
    {
        if (field.Quantity is not { } q || !UnitRows.Switchable(q)) return;
        Prefs.UnitFields = UnitRows.Cycle(field.UnitKey, q, Imperial, Prefs.UnitChoices, Prefs.UnitFields);
        Prefs.Save();
        UnitsChanged();
    }

    /// <summary>How many fields have a unit of their own.</summary>
    public int FieldUnitCount => Prefs.UnitFields.Count;
    public bool HasFieldUnits => FieldUnitCount > 0;
    /// <summary>The Units panel's line under the rows ("Fields with their own unit: 2").</summary>
    public string FieldUnitsText => Loc.F("Units.FieldsOwn", FieldUnitCount);

    /// <summary>The Units panel's Reset field units: every field shows its row's unit again.</summary>
    [RelayCommand]
    void ResetFieldUnits()
    {
        if (Prefs.UnitFields.Count == 0) return;
        Prefs.UnitFields = [];
        Prefs.Save();
        UnitsChanged();
    }
}

/// <summary>One line of the Units panel: the row's name and its two units.</summary>
public sealed partial class UnitRowChoice(UnitRow row, ShellViewModel shell) : ObservableObject
{
    public string Id => row.Id;
    public string Name => Loc.T(row.NameKey);
    public string ImperialText => row.ImperialText;
    public string MetricText => row.MetricText;
    public bool IsImperial => shell.UnitRowImperial(row.Id);
    public bool IsMetric => !IsImperial;
    /// <summary>What a screen reader says for each button: the row and its units ("Length: in").</summary>
    public string ImperialSpoken => Name + ": " + ImperialText;
    public string MetricSpoken => Name + ": " + MetricText;

    [RelayCommand] void UseImperial() => shell.SetUnitRow(row.Id, true);
    [RelayCommand] void UseMetric() => shell.SetUnitRow(row.Id, false);

    /// <summary>The words or the units changed.</summary>
    public void Refresh() => OnPropertyChanged(string.Empty);
}
