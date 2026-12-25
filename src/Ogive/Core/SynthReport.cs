using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Grt.Core;
using Grt.Core.Report;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>The load's lines at the top of the results list, each already with its unit.</summary>
public sealed record SynthReportHeader(string FileName, string Caliber, string Projectile, string Gdepth,
    string CaseVol, string CaseLen, string Oal, string Ps)
{
    /// <summary>GMP's header (PowderSynthesisViewModel.Header through ReportValues' work.* values): the text fields as
    /// written, the numbers in the user's unit with GMP's report mask (Grt.Core's <see cref="ReportMask"/> and
    /// <see cref="XojoFormat"/>), an empty input as its unit alone.</summary>
    public static SynthReportHeader Of(string fileName, XDocument load, UnitSet units)
    {
        var doc = new LoadDocument(new XDocument(load));
        string Text(string section, string name) => doc.Get(section, name) ?? "";
        string Num(FieldDef f)
        {
            var u = units[f.UnitKey, f.Quantity!.Value];
            if (string.IsNullOrWhiteSpace(Text(f.Section, f.Name))) return Format.Label(u);
            return (XojoFormat.Format(u.FromBase(LoadEdit.GetBase(doc, f)), ReportMask.For(u)) + " " + Format.Label(u)).Trim();
        }
        string projectile = Text("projectile", "ProjectileName") is { Length: > 0 } pn ? pn
            : string.Join(" ", new[] { Text("projectile", "mname"), Text("projectile", "pname") }.Where(s => s.Length > 0));
        return new(fileName, Text("caliber", "CaliberName"), projectile, Num(Fields.SeatingDepth), Num(Fields.CaseVolume),
            Num(Fields.CaseLength), Num(Fields.Oal), Num(Fields.StartPressure));
    }
}

/// <summary>One tolerance-window row as typed: a number above 0 or "-"; the target only shows with a bound.</summary>
public sealed record SynthTolRow(string Target, string Min, string Max, string Unit)
{
    public static SynthTolRow From(string target, string min, string max, string unit)
    {
        static string Shown(string s) => Format.TryParse(s, out double v) && v > 0 ? s.Trim() : "-";
        string lo = Shown(min), hi = Shown(max);
        return new(lo != "-" || hi != "-" ? Shown(target) : "-", lo, hi, unit);
    }
}

/// <summary>Powder synthesis's results list as plain text or HTML, in GMP's export format: copied from GMP's
/// Grt.App/ViewModels/PowderSearchReport.cs (Grt.App is not compiled into Ogive), with GMP's own templates from
/// Grt.App/Assets/PowderSearch embedded at build time. Ps and PMax are bar; Targets are the run's. The only changes:
/// the texts come from Ogive's language files, and the pressure notes use Ogive's calm words.</summary>
public sealed record SynthReport(SynthReportHeader Header, IReadOnlyList<SynthTolRow> Tolerances,
    IReadOnlyList<SynthHit> Results, SynthTargets Targets, double PMax, UnitSet Units, string Version)
{
    /// <summary>A result's diagram as PNG at the given pixel size, for the HTML's diagram cells; none without it.</summary>
    public Func<SynthHit, int, int, byte[]?>? Picture { get; init; }

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly Regex Placeholder = new(@"\{([A-Za-z0-9_]+)\}");

    public string Title => Path.GetFileNameWithoutExtension(Header.FileName) + " - " + Loc.T("Synth.Title");

    /// <summary>GMP's ResultView.ChargeNumber: the charge in the charge's unit, two decimals in grains, else three.</summary>
    static string ChargeNumber(double kg, UnitDef mass) => mass.FromBase(kg).ToString(mass == UnitCatalog.Grain ? "0.00" : "0.000", Inv);

    static bool HasNumbers(Result r) => !(r.invalidData || r.invalidPressure || r.invalidPropellant);

    /// <summary>A result's 13 cells (diagram, propellant, mass, fill, p, v, E, burnt, efficiency, BT, BLT, recoil,
    /// notes) with their CSS class: "ok" for a targeted value in tolerance (✔), "warning" for one out of it (▲/▼).</summary>
    public IReadOnlyList<(string Text, string Class)> Cells(SynthHit item)
    {
        var r = item.Result;
        var m = item.Marks;
        var s = PowderSynthesis.Rounded(r, 0);
        bool arrow = false;

        (string, string) Marked(string text, SynthMark mark, double x, SynthBand band, bool floor = false)
        {
            if (mark.Out)
            {
                arrow = true;
                return ((floor || x < band.Min ? "▼" : "▲") + text, "warning");
            }
            return mark.Targeted ? (text + "✔", "ok") : (text, "");
        }
        string U(double v, Quantity q, string fmt) => Units.Result(q).FromBase(v).ToString(fmt, Inv);
        string Pct(double v) => (v * 100).ToString("0.0", Inv);
        string Ms(double v) => r.MuzzleTime > 0 ? v.ToString("0.0000", Inv) : "-";

        bool bltInvalid = m.Blt is { Targeted: false, Out: true };
        var cells = new List<(string, string)>
        {
            ("", ""), (item.Powder, ""),
            (ChargeNumber(item.ChargeKg, Units["charge", Quantity.Mass]), ""),
            Marked(Pct(r.LoadRatio), m.Lv, s.Lv, default, floor: true),
            Marked(U(r.MaxPressure, Quantity.Pressure, "0"), m.P, s.P, Targets.P),
            Marked(U(r.MuzzleVelocity, Quantity.Velocity, "0"), m.V, s.V, Targets.V),
            (U(r.MuzzleEnergy, Quantity.Energy, "0"), ""),
            Marked(Pct(r.z), m.Z, s.Z, default, floor: true),
            (Pct(r.Efficiency), ""),
            Marked(Ms(r.MuzzleTime), m.Bt, s.Bt, Targets.Bt),
            bltInvalid ? (Loc.T("Synth.Invalid"), "warning") : Marked(Ms(r.BulletLeadTime10Pmax), m.Blt, s.Blt, Targets.Blt),
            (r.RecoilEnergy == 0 ? "-" : U(r.RecoilEnergy, Quantity.Energy, "0.00"), ""),
        };

        var notes = new List<string>();
        bool danger = false;
        if (r.MuzzleTime == 0) { notes.Add(Loc.T("Synth.RepUseless")); danger = true; }
        else
        {
            switch (HasNumbers(r) ? PowderSynth.Level(r, PMax) : PressureLevel.Ok)
            {
                case PressureLevel.Over: notes.Add(Loc.T("Synth.OverLimit")); danger = true; break;
                case PressureLevel.Near: notes.Add(Loc.T("Synth.NearLimit")); break;
            }
            if (r.LoadRatio > Simulation.CompressedLoadRatio) notes.Add(Loc.T("Synth.RepPress"));   // GMP's powder search: over 1.03
            if (bltInvalid) notes.Add(Loc.T("Synth.BltInvalid"));
            if (arrow) notes.Add(Loc.T("Synth.RepOutOfSpec"));
        }
        cells.Add((string.Join(", ", notes), danger ? "warning" : ""));
        return cells;
    }

    public string ToText()
    {
        var sb = new StringBuilder(Fill(Template("header.txt"), Labels(pad: true), text: true));
        sb.Append('\n');
        var unitsRow = new[]
        {
            "", Units["charge", Quantity.Mass].Label, "%", Unit(Quantity.Pressure), Unit(Quantity.Velocity),
            Unit(Quantity.Energy), "%", "%", "ms", "ms", Unit(Quantity.Energy),
        };
        var rows = new List<IReadOnlyList<string>> { Loc.T("Synth.RepTextTitles").Split(';'), unitsRow };
        rows.AddRange(Results.Select(i => Cells(i).Skip(1).Select(c => c.Text).ToList()));
        foreach (var line in Columns(rows)) sb.Append(line).Append('\n');
        return sb.ToString();
    }

    public string ToHtml()
    {
        var sb = new StringBuilder(Fill(Template("header.html"), Labels(pad: true), text: false));
        sb.Append('\n');

        var titles = Loc.T("Synth.RepHtmlTitles").Split(';');
        string?[] units =
        [
            null, null, Units["charge", Quantity.Mass].Label, "%", Unit(Quantity.Pressure), Unit(Quantity.Velocity),
            Unit(Quantity.Energy), "%", "%", "ms", "ms", Unit(Quantity.Energy), null,
        ];
        var heads = titles.Select((t, i) => (i.ToString(Inv), Esc(t) + (i < units.Length && units[i] is { } u ? "<span class=\"unit\">" + Esc(u) + "</span>" : "")))
            .ToDictionary(p => p.Item1, p => p.Item2);
        sb.Append(Placeholder.Replace(Template("table.html"), x => heads.GetValueOrDefault(x.Groups[1].Value, ""))).Append('\n');

        foreach (var item in Results)
        {
            sb.Append("<tr>");
            var cells = Cells(item);
            for (int i = 0; i < cells.Count; i++)
            {
                string kind = i == 0 ? "pic" : i is 1 or 12 ? "txt" : "num";
                string body = i == 0 && Picture != null ? Diagram(item) : Esc(cells[i].Text);
                sb.Append($"<td class=\"{(kind + " " + cells[i].Class).Trim()}\">{body}</td>");
            }
            sb.Append("</tr>\n");
        }
        sb.Append(Template("foot.html").TrimEnd('\n')).Append('\n');
        return sb.ToString();
    }

    /// <summary>The diagram cell: a 140×100 thumbnail that the page's script enlarges to 700×500 on click, with the
    /// powder's name under the large picture. Empty when no picture could be drawn.</summary>
    string Diagram(SynthHit item)
    {
        if (Picture!(item, 140, 100) is not { } small || Picture(item, 700, 500) is not { } large) return "";
        return "<figure class=\"thumb\" tabindex=\"0\">" +
            Img(small, 140, 100, Loc.T("Synth.ShowDiagramAlt"), "small") +
            "<figcaption>" + Img(large, 700, 500, "", null) + "<br>" + Esc(item.Powder) + "</figcaption></figure>";
    }

    static string Img(byte[] png, int w, int h, string alt, string? cls) =>
        "<img" + (cls != null ? $" class=\"{cls}\"" : "") + $" width=\"{w}\" height=\"{h}\" src=\"data:image/png;base64," +
        Convert.ToBase64String(png) + "\" alt=\"" + Esc(alt) + "\">";

    /// <summary>Text columns: the first left-aligned, the middle ones centered, the last as is; two spaces apart.</summary>
    public static IReadOnlyList<string> Columns(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        int n = rows.Max(r => r.Count);
        var widths = Enumerable.Range(0, n).Select(c => rows.Max(r => c < r.Count ? r[c].Length : 0)).ToArray();
        return rows.Select(r => string.Join("  ", Enumerable.Range(0, n).Select(c =>
        {
            string s = c < r.Count ? r[c] : "";
            return c == 0 ? s.PadRight(widths[c]) : c == n - 1 ? s : Centre(s, widths[c]);
        })).TrimEnd()).ToList();
    }

    /// <summary>Centered in width; an odd space goes to the right.</summary>
    public static string Centre(string s, int width)
    {
        int pad = Math.Max(0, width - s.Length);
        return new string(' ', pad / 2) + s + new string(' ', pad - pad / 2);
    }

    string Unit(Quantity q) => Units.Result(q).Label;

    Dictionary<string, string> Labels(bool pad)
    {
        string[] group1 = ["lblFile", "lblCaliber", "lblProjectile", "lblSeating", "lblCase", "lblOal", "lblPs"];
        string[] keys1 = ["Synth.RepFile", "Synth.RepCaliber", "Synth.RepProjectile", "Synth.RepSeating", "Synth.RepCase",
            "Synth.RepOal", "Synth.RepPs"];
        string[] group2 = ["lblTolWindow", "lblP", "lblV", "lblBt", "lblBlt", "lblLv", "lblZ"];
        string[] keys2 = ["Synth.RepTolWindow", "Synth.RepP", "Synth.RepV", "Synth.RepBt", "Synth.RepBlt", "Synth.RepLv",
            "Synth.RepZ"];

        var d = new Dictionary<string, string>
        {
            ["title"] = Title, ["version"] = Version, ["heading"] = Loc.T("Synth.RepHeading"),
            ["colTarget"] = Loc.T("Synth.RepTarget"), ["colMin"] = Loc.T("Synth.RepMin"),
            ["colMax"] = Loc.T("Synth.RepMax"), ["colUnit"] = Loc.T("Synth.RepUnit"),
            ["warnTitle"] = Loc.T("Synth.RepWarnTitle"), ["warnText"] = Loc.T("Synth.RepWarnText"),
            ["filename"] = Header.FileName, ["calibername"] = Header.Caliber, ["projectilename"] = Header.Projectile,
            ["gdepth"] = Header.Gdepth, ["casevol"] = Header.CaseVol, ["caselen"] = Header.CaseLen, ["oal"] = Header.Oal,
            ["ps"] = Header.Ps,
        };
        void Group(string[] names, string[] keys)
        {
            var texts = keys.Select(Loc.T).ToArray();
            int w = pad ? texts.Max(t => t.Length) : 0;
            for (int i = 0; i < names.Length; i++) d[names[i]] = texts[i].PadRight(w);
        }
        Group(group1, keys1);
        Group(group2, keys2);

        string Cols(params string[] v) => string.Join(" ", v.Take(3).Select(x => Centre(x, 8))) + " " + v[3];
        d["tolTitle"] = Cols(d["colTarget"], d["colMin"], d["colMax"], d["colUnit"]);
        for (int i = 0; i < Tolerances.Count; i++)
        {
            var t = Tolerances[i];
            d[$"tol{i}"] = Cols(t.Target, t.Min, t.Max, t.Unit);
            d[$"t{i}target"] = t.Target;
            d[$"t{i}min"] = t.Min;
            d[$"t{i}max"] = t.Max;
            d[$"t{i}unit"] = t.Unit;
        }
        return d;
    }

    static string Fill(string template, Dictionary<string, string> values, bool text)
    {
        var css = text ? "" : Template("style.css");
        var filled = Placeholder.Replace(template, m => m.Groups[1].Value == "css" && !text
            ? css
            : text ? values[m.Groups[1].Value] : Esc(values[m.Groups[1].Value]));
        return text ? string.Join("\n", filled.Split('\n').Select(l => l.TrimEnd())) : filled;
    }

    static string Esc(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

    /// <summary>GMP's templates, embedded from GMP's checkout at build time (see Ogive.csproj).</summary>
    static string Template(string name)
    {
        using var s = typeof(SynthReport).Assembly.GetManifestResourceStream("Ogive.PowderSearch." + name)
            ?? throw new InvalidOperationException("missing template " + name);
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd().Replace("\r\n", "\n");
    }
}
