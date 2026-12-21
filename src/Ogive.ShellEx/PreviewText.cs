using Grt.Core;
using Ogive.Setup;

namespace Ogive.ShellEx;

/// <summary>The words of a load's preview, in Ogive's language and units (its prefs.json; GMP's unit code
/// converts, as in Ogive: pressure only in bar or psi). Every number is labelled a model estimate.</summary>
public sealed record PreviewText(string Title, string Subtitle, IReadOnlyList<string> Numbers, string Label)
{
    /// <summary>The one line in place of the numbers is a message (no curve) that wraps.</summary>
    public bool Message { get; init; }

    public static PreviewText Of(PreviewData? data, string fileName, SetupLang lang, bool imperial)
    {
        string label = lang.T("Win.Preview.ModelEstimate");
        if (data == null) return new(fileName, "", [lang.T("Win.Preview.NoCurve")], label) { Message = true };
        var units = imperial ? UnitSet.Imperial : UnitSet.Metric;
        string In(double baseValue, Quantity q)
        {
            var u = units.Result(q);
            return u.FromBase(baseValue).ToString("N0", lang.Culture) + " " + u.Symbol;
        }
        var numbers = new List<string>
        {
            lang.F("Win.Preview.Peak", In(data.MaxPressureBar, Quantity.Pressure)),
            lang.F("Win.Preview.Velocity", In(data.VelocityMs, Quantity.Velocity)),
        };
        if (data.MaxAllowedBar > 0) numbers.Add(lang.F("Win.Preview.Limit", In(data.MaxAllowedBar, Quantity.Pressure)));
        string title = data.Caliber.Length > 0 ? data.Caliber : fileName;
        string subtitle = string.Join(" · ", new[] { data.Bullet, data.Powder }.Where(t => t.Length > 0));
        return new(title, subtitle, numbers, label);
    }
}
