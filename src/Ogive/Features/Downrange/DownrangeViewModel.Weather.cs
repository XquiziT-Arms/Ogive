using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Features.Downrange;

/// <summary>The measured strings with conditions of their own (typed, or from a weather log over
/// their time) are offered beside the range days: their powder temperature gives the muzzle velocity, and "take the day's
/// conditions" takes theirs. Read only: nothing is written to the conditions or weather files.</summary>
public sealed partial class DownrangeViewModel
{
    /// <summary>The id a string's conditions have among the day choices (and in the load's downrange record).</summary>
    public const string StringDayPrefix = "string:";

    readonly Dictionary<string, RangeDay> _stringDays = [];

    void ShowStringDays(LoadSession? s)
    {
        _stringDays.Clear();
        if (s == null || LoadLinks.For(s) is not { } link) return;
        var conditions = ReadSide(StringConditions.Kind, StringConditions.Name);
        if (conditions == null) return;
        var logs = ReadSide(WeatherLogs.Kind, WeatherLogs.Name);
        var unit = RangeDays.TemperatureUnit(_units);
        foreach (var c in StringConditions.All(conditions, link))
        {
            var res = RangeConditions.Resolve(c, logs, null);
            if (res.PowderTempC.Value is not { } t || !RangeDays.PowderOk(t)) continue;
            string id = StringDayPrefix + c.Id;
            _stringDays[id] = RangeConditions.AsDay(res, id, c.Date);
            string date = EntryDates.Show(c.Date, Loc.Culture);
            string when = string.Join(" ", new[] { date, c.From }.Where(x => x.Trim().Length > 0));
            string name = c.Sheet.Trim().Length > 0 ? c.Sheet.Trim() : Loc.T("Weather.UntitledSheet");
            DayChoices.Add(new DownrangeChoice(id, t)
            {
                Title = Loc.F("Weather.DownrangeString", name, when.Length > 0 ? when : Loc.T("RangeDay.NoDate"), $"{Format.In(t, unit, 1)} {Format.Label(unit)}"),
            });
        }
    }

    static bool IsStringDay(string id) => id.StartsWith(StringDayPrefix, StringComparison.Ordinal);

    /// <summary>A string's conditions are the chosen day.</summary>
    bool StringDayOn => DayChoices.FirstOrDefault(c => c.On)?.Id is { } id && IsStringDay(id);

    /// <summary>A chosen day: a range day, or a string's conditions as a day (never written to range-days.json).</summary>
    RangeDay? ChosenDay(string id) =>
        id.Length == 0 ? null
        : IsStringDay(id) ? _stringDays.GetValueOrDefault(id)
        : _days != null ? RangeDays.Find(_days, id) : null;

    T? ReadSide<T>(SideKind<T> kind, string name) where T : SideDoc, new()
    {
        try { return SideStore.ReadOne(kind, Store().PathOf(name)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
