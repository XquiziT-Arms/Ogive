using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;

namespace Ogive.Features.Canvas;

/// <summary>One input row of the inspector: shows the load's value in the chosen display unit and writes edits back
/// through the session (GMP's stored unit, GMP's links).</summary>
public sealed partial class FieldViewModel(FieldDef def, LoadSession session, UnitSet units) : ObservableObject, IScrubValue
{
    static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
    UnitDef? _unit = def.Quantity is null ? null : Format.UnitOf(def, units);
    double _choiceDrag;

    public FieldDef Def => def;
    public string Label => def.Label;
    /// <summary>The hover tip: full name, GMP's help sentence and the unit shown (<see cref="FieldTips"/>).</summary>
    public string? Hint => FieldTips.Of(def, _unit is { } u ? Format.Label(u) : def.PlainUnit);
    [ObservableProperty] string _text = "";
    [ObservableProperty] string _unitLabel = "";
    /// <summary>The row is closed behind a warning (the primer jump): it shows <see cref="LockNote"/> and a way to
    /// open it instead of the number.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsOpen))] bool _isLocked;
    [ObservableProperty] string _lockNote = "";
    public bool IsOpen => !IsLocked;
    public string LockSpoken => Loc.F("Canvas.LockedSpoken", Label, LockNote);
    /// <summary>Asks to open a locked row.</summary>
    public Action AskUnlock { get; set; } = () => { };
    /// <summary>Told why typed text was not taken (<see cref="Format.NotANumberHint"/>).</summary>
    public Action<string> Refused { get; set; } = _ => { };
    [RelayCommand] void Unlock() => AskUnlock();
    /// <summary>A calculator that works this input out (the bore cross-section, GMP's ★ assistants); null for the others.</summary>
    public Action? Assist { get; init; }
    public bool HasAssist => Assist != null;
    public string AssistTip { get; init; } = "";
    /// <summary>The assist button's icon: a ruler for the bore calculator, a star for GMP's ★ assistants.</summary>
    public string AssistIcon { get; init; } = "star";
    [RelayCommand] void OpenAssist() => Assist?.Invoke();

    /// <summary>A main input that is 0 has not been given yet: it shows a dash, not "0.000" as if that were a value.</summary>
    public bool BlankWhenZero { get; init; }
    public const string Blank = "–";
    double Raw => session.GetBase(def);
    /// <summary>The engine's own value stands in while the input is 0.</summary>
    bool UsesStandard => def.Standard != null && Raw == 0;
    double Display => UsesStandard ? def.Standard!.Value : _unit is { } u ? u.FromBase(Raw) : Raw;
    int Decimals => _unit?.Decimals ?? def.Decimals;

    /// <summary>A click on the field's unit switches that field alone. The shell keeps
    /// the field's own unit and sends the new units back through <see cref="SetUnits"/>; null leaves the unit plain text.</summary>
    public Action<FieldDef>? SwitchUnitTo { get; set; }
    /// <summary>True when the unit can be clicked: a unit of a quantity with more than one, not a choice or the "default" note.</summary>
    public bool UnitSwitches => SwitchUnitTo != null && def.Choices == null && _unit != null && !UsesStandard
        && def.Quantity is { } q && UnitRows.Switchable(q);
    public string NextUnitLabel => _unit is { } u ? Format.Label(UnitCatalog.Next(u)) : "";
    public void SwitchUnit() { if (UnitSwitches) SwitchUnitTo!(def); }

    public void SetUnits(UnitSet u)
    {
        _unit = def.Quantity is null ? null : Format.UnitOf(def, u);
        Refresh();
        OnPropertyChanged(nameof(Hint));
    }

    // ── GMP's "User verified" marks (Verify) ──────────────────────────────────────────────────────

    /// <summary>One of GMP's eleven inputs to measure with the user's own gun and components.</summary>
    public bool CanVerify => Verify.Applies(def);
    public MeasureState VerifyState => Verify.State(session.Doc, def);
    public bool IsUnverified => CanVerify && VerifyState == MeasureState.Unverified;
    public bool IsEntered => CanVerify && VerifyState == MeasureState.Entered;
    public bool IsVerified => CanVerify && VerifyState == MeasureState.Verified;
    /// <summary>GMP's ✓ shows while the input is not verified; its ✕ once it is.</summary>
    public bool NeedsVerify => CanVerify && VerifyState != MeasureState.Verified;
    public string VerifyIcon => Verify.Icon(VerifyState);
    public string VerifyTone => CanVerify ? Verify.Tone(VerifyState) : "";
    public string VerifyWord => CanVerify ? Verify.Word(VerifyState) : "";
    /// <summary>GMP's tip for the state and its legend; the overall length's beside CBTO and BBTO starts with where it
    /// stands against them.</summary>
    public string VerifyTip => CanVerify ? (OalNote() is { } note ? note + "\n\n" : "") + Verify.Tip(VerifyState) : "";

    /// <summary>GMP's OalNote: worked out from CBTO, BBTO and bullet length, or (another length) the one they give, in
    /// the unit shown; null for other rows and without all three.</summary>
    string? OalNote()
    {
        if (def != Fields.Oal || _unit is not { } u || LoadEdit.ComparatorOal(session.Doc) is not { } v) return null;
        if (LoadEdit.MatchesComparator(session.Doc)) return Loc.T("Verify.OalWorkedOut");
        return Loc.F("Verify.OalMismatch", Format.Number(u.FromBase(v), Decimals) + " " + Format.Label(u));
    }
    /// <summary>What a screen reader says for the state icon: the input and its state ("Case capacity: Unverified").</summary>
    public string VerifySpoken => CanVerify ? Label + ": " + VerifyWord : "";
    /// <summary>The ✓/✕ button's tip: GMP's "Mark as verified" or "Take the verification back".</summary>
    public string VerifyActionTip => Loc.T(NeedsVerify ? "Verify.Confirm" : "Verify.Unconfirm");
    /// <summary>The ✓/✕ button's name for a screen reader, with the input it is for.</summary>
    public string VerifyActionSpoken => CanVerify ? Label + " · " + VerifyActionTip : "";
    public string VerifyActionIcon => NeedsVerify ? "check" : "close";

    /// <summary>GMP's ✓ (Measured.Confirm) or ✕ (Measured.Unconfirm), whichever the row shows. One undo step.</summary>
    [RelayCommand]
    void ToggleVerify()
    {
        if (!CanVerify) return;
        if (NeedsVerify) session.Confirm(def);
        else session.Unconfirm(def);
        RefreshVerify();
    }

    void RefreshVerify()
    {
        if (!CanVerify) return;
        foreach (var name in new[] { nameof(VerifyState), nameof(IsUnverified), nameof(IsEntered), nameof(IsVerified), nameof(NeedsVerify),
            nameof(VerifyIcon), nameof(VerifyTone), nameof(VerifyWord), nameof(VerifyTip), nameof(VerifySpoken), nameof(VerifyActionTip),
            nameof(VerifyActionSpoken), nameof(VerifyActionIcon) })
            OnPropertyChanged(name);
    }

    public void Refresh()
    {
        RefreshVerify();
        if (def.Choices is { } names)
        {
            Text = names[Math.Clamp((int)Raw, 0, names.Count - 1)];
            UnitLabel = "";
            return;
        }
        Text = BlankWhenZero && Raw == 0 && !UsesStandard ? Blank : _unit != null ? Format.Number(Display, Decimals) : Plain(Display);
        UnitLabel = UsesStandard ? Loc.T("Fields.Default") : _unit is { } u ? Format.Label(u) : def.PlainUnit;
    }

    /// <summary>A constant as it is: up to its decimals, no padding zeros.</summary>
    string Plain(double v) => Plain(def, v);
    static string Plain(FieldDef def, double v) => Math.Round(v, def.Decimals).ToString("#,##0." + new string('#', def.Decimals), Loc.Culture);

    /// <summary>A base-unit value of an input as its row would show it, and the unit beside it.</summary>
    public static (string Text, string Unit) Shown(FieldDef def, double value, UnitSet units)
    {
        if (def.Choices is { } names) return (names[Math.Clamp((int)value, 0, names.Count - 1)], "");
        if (def.Quantity is null) return (Plain(def, value), def.PlainUnit);
        var unit = Format.UnitOf(def, units);
        return (Format.Number(unit.FromBase(value), unit.Decimals), Format.Label(unit));
    }

    /// <summary>One step of a drag or an arrow key, in the display unit: sized so a comfortable drag covers a useful
    /// range (a tenth of a grain of powder, a thousandth of an inch of seating depth …).</summary>
    public double Step => _unit is null ? def.Step : (_unit.Symbol, def.Name) switch
    {
        ("grain", "mc") => 0.1, ("grain", _) => 1, ("g", "mc") => 0.01, ("g", _) => 0.05,
        ("in", "xe" or "twistlen") => 0.25, ("in", _) => 0.001,
        ("mm", "xe" or "twistlen") => 5, ("mm", _) => 0.02,
        ("psi", _) => 100, ("bar", _) => 10,
        ("grain H2O", _) => 0.1, ("cm3", _) => 0.01,
        ("kg", _) => 0.05, ("lb", _) => 0.1,
        ("mm2", _) => 0.01, ("cm2", _) => 0.0001, ("in2", _) => 0.0001,
        ("kg/m3", _) => 5, ("g/cm3", _) => 0.005, ("lb/ft3", _) => 0.5, ("gr/in3", _) => 1,
        ("kJ/kg" or "J/g", _) => 10,
        (_, "pt") => 1,
        _ => Math.Pow(10, -_unit.Decimals),
    };

    // what a screen reader is told (IScrubValue): the number and the range it can be set within, in the unit shown
    public double? Number => def.Choices != null || BlankWhenZero && Raw == 0 && !UsesStandard ? null : Display;
    public double? Minimum => def.Choices != null ? null : def.TypedMin is { } lo ? ShownValue(lo) : def.Quantity == Quantity.Temperature ? null : ShownValue(def.Min);
    public double? Maximum => def.Choices != null ? null : def.TypedMax is { } hi ? ShownValue(hi) : double.IsInfinity(def.Max) ? null : ShownValue(def.Max);
    double ShownValue(double baseValue) => _unit is { } u ? u.FromBase(baseValue) : baseValue;
    public double? SmallChange => def.Choices != null ? null : Step;

    public void Nudge(double steps)
    {
        if (def.Choices is { } names)
        {
            // a choice moves one name for every few steps of a drag, one per arrow key
            _choiceDrag += Math.Abs(steps) >= 1 && _dragging ? steps / 6 : steps;
            int by = (int)Math.Truncate(_choiceDrag);
            if (by == 0) return;
            _choiceDrag -= by;
            session.SetBase(def, Math.Clamp((int)Raw + by, 0, names.Count - 1));
            return;
        }
        double step = Step, next = Display + steps * step;
        // land on the step's own grid, so a drag reads 41.5, 41.6 … whatever the start was
        double grid = Math.Abs(steps) < 1 ? step * Math.Abs(steps) : step;
        next = Math.Round(next / grid) * grid;
        // a step or a drag stays inside GMP's input limits, or (a value from a file already outside) goes no further out
        if (_unit is { } u0)
        {
            double now = Raw, to = u0.ToBase(next);
            if (def.TypedMin is { } lo && to < lo && to < now) next = u0.FromBase(Math.Min(lo, now));
            if (def.TypedMax is { } hi && to > hi && to > now) next = u0.FromBase(Math.Max(hi, now));
        }
        else
        {
            double now = Raw;
            if (def.TypedMin is { } lo && next < lo && next < now) next = Math.Min(lo, now);
            if (def.TypedMax is { } hi && next > hi && next > now) next = Math.Max(hi, now);
        }
        Write(Math.Round(next, 6));
    }

    public bool Commit(string text)
    {
        if (def.Choices is { } names)
        {
            string t = text.Trim();
            int i = Format.TryParse(t, out var n) ? (int)n
                : t.Length == 0 ? -1 : Enumerable.Range(0, names.Count).FirstOrDefault(k => names[k].StartsWith(t, StringComparison.OrdinalIgnoreCase), -1);
            if (i < 0 || i >= names.Count) return false;
            if (i != (int)Raw) session.SetBase(def, i);
            return true;
        }
        if (text.Trim() == Blank) return true;   // the dash of a value not given yet, left as it was
        if (def.Standard != null && text.Trim().Length == 0) { if (Raw != 0) session.SetBase(def, 0); return true; }   // back to the default
        if (!Format.TryParse(text, out var v)) { if (text.Trim().Length > 0) Refused(Format.NotANumberHint(text)); return false; }
        if (Math.Abs(v - Math.Round(Display, Decimals)) < 1e-12)   // untouched: keep the stored digits
        {
            if (IsUnverified) { session.Enter(def); RefreshVerify(); }   // GMP: typed back, an unverified value becomes the user's own
            return true;
        }
        if (!def.TypedInRange(_unit is { } u ? u.ToBase(v) : v)) { Refused(OutOfRange()); return false; }   // GMP's input limits
        Write(v);
        return true;
    }

    /// <summary>Why a typed value was refused: GMP's input limits in the unit shown ("Use a value from −4 to 140 °F").</summary>
    string OutOfRange()
    {
        string Show(double baseValue) => _unit is { } u ? Format.Number(u.FromBase(baseValue), Decimals) + " " + Format.Label(u)
            : (Math.Round(baseValue, 6).ToString("#,##0.######", Loc.Culture) + " " + def.PlainUnit).TrimEnd();   // all its digits: k's 1.0001 is not "1"
        double lo = def.TypedMin ?? def.Min;
        return def.TypedMax is { } hi || double.IsFinite(def.Max)
            ? Loc.F("Fields.TypedRange", def.Label, Show(lo), Show(def.TypedMax ?? def.Max))
            : Loc.F("Fields.TypedAtLeast", def.Label, Show(lo));
    }

    void Write(double display)
    {
        double value = _unit is { } u ? u.ToBase(display) : display;
        bool clamped = false;
        if (def.Quantity != Quantity.Temperature && value < def.Min) (value, clamped) = (def.Min, true);
        if (value > def.Max) (value, clamped) = (def.Max, true);
        // Typed, stepped or dragged by hand, the value is the user's own (GMP's "User entered")
        // In the unit shown, converted as GMP converts a typed value (UnitCatalog.Convert): 1.005 g/cm³
        // is stored as exactly the 1005 kg/m³ typing 1005 gives, and a value in the stored unit is kept as typed
        if (!clamped && _unit is { } shown) session.SetTypedShown(def, display, shown);
        else session.SetTyped(def, value);
    }

    /// <summary>Told when a drag on this number starts (true) and ends (false).</summary>
    public Action<bool>? Scrubbing { get; init; }
    bool _dragging;
    public IDisposable BeginScrub()
    {
        _dragging = true;
        _choiceDrag = 0;
        var step = session.UndoStep();
        Scrubbing?.Invoke(true);
        return new Ended(() => { _dragging = false; _choiceDrag = 0; step.Dispose(); Scrubbing?.Invoke(false); });
    }

    sealed class Ended(Action end) : IDisposable { public void Dispose() => end(); }
}

/// <summary>A text row of the inspector (primer, brass, the rifle's name): written to the load when the box is left.</summary>
public sealed partial class TextFieldViewModel(TextDef def, LoadSession session) : ObservableObject
{
    bool _reading;
    public string Label => def.Label;
    public string Placeholder => def.Placeholder;
    /// <summary>The hover tip: full name and GMP's help sentence (<see cref="FieldTips"/>).</summary>
    public string Hint => FieldTips.Of(def);
    [ObservableProperty] string _text = "";

    public void Refresh()
    {
        _reading = true;
        Text = session.Text(def.Section, def.Name);
        _reading = false;
    }

    partial void OnTextChanged(string value)
    {
        if (_reading || value.Trim() == session.Text(def.Section, def.Name)) return;
        session.Doc.Set(def.Section, def.Name, value.Trim());
    }
}

/// <summary>A group under "All inputs": the rest of GMP's inputs for one part of the load.</summary>
public sealed class MoreGroupViewModel
{
    public required string Title { get; init; }
    public required string Icon { get; init; }
    public required IReadOnlyList<FieldViewModel> Fields { get; init; }
    public required IReadOnlyList<TextFieldViewModel> Texts { get; init; }
}

/// <summary>A group of the inspector: its name line (the cartridge, bullet or powder picked) and its inputs.</summary>
public sealed partial class GroupViewModel : ObservableObject
{
    public required string Title { get; init; }
    public required string Icon { get; init; }
    /// <summary>The database table its name is picked from; "" when there is nothing to pick.</summary>
    public required string Table { get; init; }
    public required IReadOnlyList<FieldViewModel> Fields { get; init; }
    public required Action<string> Pick { get; init; }
    /// <summary>Opens the sheet that saves this group's entry to the user's own database.</summary>
    public Action<string> Keep { get; init; } = _ => { };
    [ObservableProperty] string _name = "";
    /// <summary>"Yours" when the load's entry is in the user's database, "Yours, changed" when its values differ.</summary>
    [ObservableProperty] string _badge = "";
    [ObservableProperty] string _keepTip = "";
    public bool HasBadge => Badge.Length > 0;
    partial void OnBadgeChanged(string value) => OnPropertyChanged(nameof(HasBadge));
    [RelayCommand] void KeepNow() => Keep(Table);
    [ObservableProperty] string _placeholder = "";
    /// <summary>Not chosen yet and the next to choose (lit); or not chosen yet and waiting behind another.</summary>
    [ObservableProperty] bool _isNext;
    [ObservableProperty] bool _isLater;
    public bool CanPick => Table.Length > 0;
    public bool HasName => Name.Length > 0;
    partial void OnNameChanged(string value) { OnPropertyChanged(nameof(HasName)); OnPropertyChanged(nameof(PickSpoken)); }
    partial void OnPlaceholderChanged(string value) => OnPropertyChanged(nameof(PickSpoken));
    /// <summary>What a screen reader says for the pick button: the chosen name, or "Choose a powder" before one is chosen.</summary>
    public string PickSpoken => HasName ? Name : Placeholder;
    [RelayCommand] void PickNow() => Pick(Table);
    /// <summary>One more row under the group's fields that opens a sheet: the powder's BNP1 burn rate.</summary>
    public string ExtraLabel { get; init; } = "";
    public Action Extra { get; init; } = () => { };
    [ObservableProperty] bool _hasExtra;
    [ObservableProperty] string _extraValue = "";
    [RelayCommand] void OpenExtra() => Extra();
}
