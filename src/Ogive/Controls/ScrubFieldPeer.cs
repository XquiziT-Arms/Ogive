using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;

namespace Ogive.Controls;

/// <summary>What a screen reader gets from a drag number: an edit with its name (the input) and its value with the
/// unit as text ("41.5 grain"), which it can also set (<see cref="IValueProvider"/>; the text goes through the same
/// <see cref="IScrubValue.Commit"/> as typing, one undo step).</summary>
public class ScrubFieldPeer(ScrubField owner) : ControlAutomationPeer(owner), IValueProvider
{
    protected IScrubValue? Field => ((ScrubField)Owner).Field;
    string _last = "";

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Edit;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;

    /// <summary>Read only with no number behind it, and while the control is disabled or sits in disabled content:
    /// the canvas under a sheet that holds the load is, so nothing writes to the load behind the sheet.</summary>
    public bool IsReadOnly => Field == null || !Owner.IsEffectivelyEnabled;
    public string Value => Field is { } f ? $"{f.Text} {f.UnitLabel}".TrimEnd() : "";

    /// <summary>Text from a screen reader or a voice tool. A number is read in the language it was shown in (German
    /// "4.300" is 4300, as the row shows it, never 4.3), and the value shown said back writes nothing, so the stored
    /// digits stay. Other text (a choice's name, the dash of a value not given) goes to the row as typed text does.</summary>
    public void SetValue(string? value)
    {
        if (IsReadOnly || Field is not { } f) return;
        string t = (value ?? "").Trim();
        if (f.UnitLabel.Length > 0 && t.EndsWith(f.UnitLabel, StringComparison.Ordinal)) t = t[..^f.UnitLabel.Length].Trim();
        if (t == f.Text.Trim()) return;
        var culture = Ogive.Core.Loc.Culture;
        if (Ogive.Core.Format.TryParseShown(t, culture, out double v))
        {
            if (Ogive.Core.Format.TryParseShown(f.Text, culture, out double shown) && v == shown) return;
            f.Commit(v.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            return;
        }
        f.Commit(t);
    }

    /// <summary>The number the row shows (rounded as shown), in the unit shown; null when it shows none.</summary>
    protected double? Shown => Field is { } f && f.Number != null && Ogive.Core.Format.TryParseShown(f.Text, Ogive.Core.Loc.Culture, out double v) ? v : Field?.Number;

    /// <summary>The row shows another value: tells the screen reader.</summary>
    public void Changed(IScrubValue? f)
    {
        string now = Value;
        if (now == _last) return;
        string old = _last;
        _last = now;
        RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, old, now);
        // a row with a range says its number changed too, so both patterns a screen reader may watch hear of it
        if (this is IRangeValueProvider)
        {
            double was = _lastNumber, is_ = Shown ?? 0;
            _lastNumber = is_;
            RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, was, is_);
        }
    }
    double _lastNumber;
}

/// <summary>The same with the range, for a number that has one (<see cref="IRangeValueProvider"/>).</summary>
public sealed class ScrubFieldRangePeer(ScrubField owner) : ScrubFieldPeer(owner), IRangeValueProvider
{
    public double Minimum => Field?.Minimum ?? 0;
    public double Maximum => Field?.Maximum ?? 0;
    /// <summary>The number as the row shows it, so the value read and the text read agree.</summary>
    double IRangeValueProvider.Value => Shown ?? 0;
    public double SmallChange => Field?.SmallChange ?? 0;
    public double LargeChange => SmallChange * 10;
    /// <summary>A number from the screen reader: written in invariant digits, so no language's minus or exponent can
    /// be misread; the value shown, set back, writes nothing.</summary>
    public void SetValue(double value)
    {
        if (IsReadOnly || Field is not { } f || !double.IsFinite(value)) return;
        if (Shown is { } shown && value == shown) return;
        f.Commit(value.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
    }
}
