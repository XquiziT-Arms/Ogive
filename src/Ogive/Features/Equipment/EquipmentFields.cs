using CommunityToolkit.Mvvm.ComponentModel;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using EquipStore = Ogive.Core.Store.Equipment;

namespace Ogive.Features.Equipment;

/// <summary>One of the sheet's five regions.</summary>
public sealed partial class EquipTab(string id, string key) : ObservableObject
{
    public string Id { get; } = id;
    public string Title => Loc.T(key);
    [ObservableProperty] bool _on;
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>A record in the region's list, kept and updated in place while the record is there. <see cref="Due"/> marks a
/// scale to check or an upkeep task that is due (a reminder; nothing waits on it).</summary>
public sealed partial class EquipRow(string id) : ObservableObject
{
    public string Id { get; } = id;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _title = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] string _detail = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Spoken))] bool _due;
    [ObservableProperty] bool _on;
    public string Spoken => string.Join(", ", new[] { Title, Detail, Due ? Loc.T("Equip.DueMark") : "" }.Where(x => x.Length > 0));
    public override string ToString() => Spoken;
}

/// <summary>One check of a scale as the list shows it.</summary>
public sealed record CheckRow(string Id, string Date, string Reading, string Drift, bool Off)
{
    public string Spoken => string.Join(", ", new[] { Date, Reading, Drift }.Where(x => x.Length > 0));
}

/// <summary>A box of the selected record: what is typed (<see cref="Text"/>) and what is stored, shown in the user's units
/// (<see cref="Stored"/>). A box that does not read is marked (<see cref="Bad"/>) and not written.</summary>
public sealed partial class EquipField : ObservableObject
{
    readonly IEquipSpec _spec;
    internal EquipField(IEquipSpec spec) => _spec = spec;
    internal IEquipSpec Spec => _spec;

    public string Id => _spec.Id;
    public string Label => Loc.T(_spec.LabelKey);
    public bool Multi => _spec.Multi;
    public bool Single => !_spec.Multi;
    /// <summary>A list of numbers, one per line (throws, a chronograph's readings).</summary>
    public bool Numbers => _spec.Numbers;
    /// <summary>A note: the full width of the boxes.</summary>
    public bool Wide => _spec.Multi && !_spec.Numbers;
    public string Unit => _spec.Unit();
    public bool HasUnit => Unit.Length > 0;
    public string Hint => _spec.Hint();
    public bool HasHint => Hint.Length > 0;
    public string Stored { get; internal set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Bad))] string _text = "";
    public bool Bad => !_spec.Reads(Text);
    internal bool Changed => EquipSpecs.Norm(Text, Multi) != EquipSpecs.Norm(Stored, Multi);

    public void Relocalize()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(Unit));
        OnPropertyChanged(nameof(HasUnit));
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(HasHint));
        OnPropertyChanged(nameof(Bad));
    }
}

/// <summary>How one box shows a record's value, reads what is typed and writes it back.</summary>
interface IEquipSpec
{
    string Id { get; }
    string LabelKey { get; }
    bool Multi { get; }
    bool Numbers { get; }
    string Unit();
    string Hint();
    string Show(object record);
    bool Reads(string text);
    void Apply(object record, string text);
}

sealed class EquipSpec<T>(string id, string labelKey, Func<T, string> show, Action<T, string> apply,
    Func<string, bool>? reads = null, Func<string>? unit = null, bool multi = false, bool numbers = false, Func<string>? hint = null) : IEquipSpec
    where T : class
{
    public string Id => id;
    public string LabelKey => labelKey;
    public bool Multi => multi;
    public bool Numbers => numbers;
    public string Unit() => unit?.Invoke() ?? "";
    public string Hint() => hint?.Invoke() ?? "";
    public string Show(object record) => show((T)record);
    public bool Reads(string text) => reads?.Invoke(text) ?? true;
    public void Apply(object record, string text) => apply((T)record, text);
}

/// <summary>Reading and showing the boxes' values: numbers in the user's units (<see cref="Format.TryParseShown"/>), dates
/// as <see cref="EntryDates"/> has them, and lists one value per line ("-" or an empty line: none).</summary>
static class EquipSpecs
{
    public static string Norm(string text, bool multi)
    {
        var t = text.Replace("\r\n", "\n").Replace('\r', '\n');
        return multi ? string.Join("\n", t.Split('\n').Select(l => l.TrimEnd())).TrimEnd('\n', ' ') : t;
    }

    public static IReadOnlyList<string> LinesOf(string text) => Norm(text, true) is { Length: > 0 } t ? t.Split('\n') : [];

    public static bool Missed(string line) => line.Trim() is "" or "-" or "–" or "—" or "−";

    /// <summary>A number as a box shows it: the unit's decimals and one more, trailing zeros dropped, no thousands separator.</summary>
    public static string Box(double baseValue, UnitDef unit) =>
        unit.FromBase(baseValue).ToString("0." + new string('#', Math.Clamp(unit.Decimals + 1, 1, 6)), Loc.Culture);

    public static double? Read(string text, UnitDef unit, Func<double, bool> ok) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && unit.ToBase(v) is var b && ok(b) ? b : null;

    public static int? ReadWhole(string text, Func<int, bool> ok) =>
        Format.TryParseShown(text, Loc.Culture, out double v) && Math.Abs(v - Math.Round(v)) < 1e-9 && Math.Abs(v) < int.MaxValue
            && (int)Math.Round(v) is var n && ok(n) ? n : null;

    public static string Whole(int? n) => n is { } v ? v.ToString(Loc.Culture) : "";

    public static bool DateReads(string text) => text.Trim().Length == 0 || EntryDates.Store(text, Loc.Culture) != null;
    public static string DateStore(string text) => text.Trim().Length == 0 ? "" : EntryDates.Store(text, Loc.Culture) ?? "";

    public static bool ListReads(string text, UnitDef unit, Func<double, bool> ok, bool gaps)
    {
        var lines = LinesOf(text);
        if (lines.Count > EquipStore.ListMax) return false;
        return lines.All(l => gaps && Missed(l) || !gaps && l.Trim().Length == 0 || Read(l, unit, ok) != null);
    }
}
