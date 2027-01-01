using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Card;

namespace Ogive.Features.Downrange;

/// <summary>The dope card: the trajectory (and the vertical spread, when one was run) as a vector PDF on A4 or Letter, saved
/// or sent to the printer as the card is.</summary>
public sealed partial class DownrangeViewModel
{
    /// <summary>Asks where to save (title, file name, extension); null when the user cancels.</summary>
    public Func<string, string, string, Task<string?>>? PickSave { get; set; }
    /// <summary>The paper chosen here (kept as the card's).</summary>
    public Action<CardPaper>? PaperChosen { get; set; }
    /// <summary>The PDF being written (the quit check waits on it).</summary>
    public Task Writing { get; private set; } = Task.CompletedTask;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsA4))] bool _isLetter;
    public bool IsA4 => !IsLetter;
    public CardPaper Paper => IsLetter ? CardPaper.Letter : CardPaper.A4;
    public void SetPaper(CardPaper paper) => IsLetter = paper == CardPaper.Letter;
    [RelayCommand] void UseA4() { IsLetter = false; PaperChosen?.Invoke(CardPaper.A4); }
    [RelayCommand] void UseLetter() { IsLetter = true; PaperChosen?.Invoke(CardPaper.Letter); }

    /// <summary>The conditions the trajectory was flown in, as lines for the card.</summary>
    internal IReadOnlyList<string> Conditions()
    {
        if (Result is not { } r) return [];
        var st = r.Shot.Conditions;
        var mu = _units["mp", Quantity.Mass];
        string Box(DownrangeBox b, double v) => $"{b.Show(v)} {b.Unit}".Trim();
        string sight = $"{Format.Number(DropDef.FromBase(st.SightHeightM), Math.Max(0, DropDef.Decimals - 1))} {DropUnit}";
        string zero = $"{F(RangeDef.FromBase(st.ZeroRangeM), 0)} {RangeUnit}";
        string kind = r.Shot.Kind == DragKind.G7 ? "G7" : "G1";
        bool trued = TruedOn(Shown);   // A trued drag is marked so on the card
        if (trued) kind = Loc.F("Downrange.TruedKind", kind);
        string mass = $"{Format.In(r.Shot.MassKg, mu, mu.Decimals)} {Format.Label(mu)}";
        string air = st.UseAltitude ? Loc.F("Downrange.CondAltitude", Box(Altitude, st.AltitudeM)) : Loc.F("Downrange.CondPressure", Box(Pressure, st.PressurePa));
        var lines = new List<string>
        {
            r.Shot.Kind == DragKind.Shape && trued ? Loc.F("Downrange.CondShotShapeTrued", zero, sight, mass, Format.Number(r.Shot.DragScale, 3))
            : r.Shot.Kind == DragKind.Shape ? Loc.F("Downrange.CondShotShape", zero, sight, mass)   // No BC, the shape's curve
                : Loc.F("Downrange.CondShot", zero, sight, kind, Format.Number(r.Shot.Bc, 3), mass),
            Loc.F("Downrange.CondAir", Box(Temperature, st.TemperatureC), air, Format.Number(st.HumidityPct, 0),
                Box(Wind, st.WindSpeedMs), Format.Number(st.WindDirectionDeg, 0)),
        };
        // the density altitude of the air flown in (GMP's formula), when the box gives a station pressure
        // the aerodynamic jump and what it comes from, when it is in the rows
        if (Core.Downrange.Jumps(r.Shot))
            lines.Add(Loc.F(st.TwistRightHand ? "Downrange.CondJumpRight" : "Downrange.CondJumpLeft",
                Core.Downrange.Sg(r.Shot) is { } sg ? F(sg, 2) : "–"));
        if (!st.UseAltitude && RangeConditions.DensityAltitudeM(st.TemperatureC, st.PressurePa, Core.Store.RangeDay.Station, st.HumidityPct) is { } da)
            lines.Add(Loc.F("Weather.CardDensityAltitude", Box(Altitude, da)));
        return lines;
    }

    /// <summary>The dope card as it stands (null: no trajectory).</summary>
    public DownrangeSheet? Sheet()
    {
        if (!HasResult || Result == null) return null;
        var notes = new List<string> { ModelNote, Loc.T("Downrange.NotAdvice") };
        if (HasSubsonic) notes.Insert(0, Loc.T("Downrange.ShadedNote"));
        if (ResultNote.Length > 0) notes.Insert(0, ResultNote);
        string footer = string.Join(" · ", new[] { LoadTitle, Loc.T("Downrange.ModelEstimate"), DateTime.Now.ToString("d", Loc.Culture) });
        bool spread = HasSpread && _spread != null;
        var (heads, rows) = CardTable();
        // the headers' word joiner (Whole) is for the window's wrapping; the paper wraps at spaces only
        return new DownrangeSheet(
            Loc.T("Downrange.CardHeading"), LoadTitle, VelocityText, [.. Conditions(), .. ScopeConditions()], Summary, TransonicText,
            heads.Select(h => h.Replace("\u2060", "")).ToList(), rows, Lines.Select(l => l.Subsonic).ToList(),
            Loc.T("Downrange.SpreadCaps"), spread ? SpreadSummary : "", spread ? SpreadHeaders : [],
            spread ? SpreadLines.Select(l => l.Cells).ToList() : [], notes, footer);
    }

    string PdfName => Format.FileName(Loc.F("Downrange.FileName", LoadTitle), "Dope card") + ".pdf";

    [RelayCommand]
    public async Task SavePdf()
    {
        if (!Writing.IsCompleted) { Say?.Invoke(Loc.T("Downrange.StillWriting")); return; }
        if (!Commit()) return;
        if (Sheet() is not { } sheet) { Say?.Invoke(Loc.T("Downrange.NothingToSave")); return; }
        if (PickSave == null || await PickSave(Loc.T("Downrange.PdfTitle"), PdfName, "pdf") is not { } path) return;
        var paper = Paper;
        try
        {
            Writing = Task.Run(() => DownrangePdf.Write(sheet, path, paper));
            await Writing;
            Say?.Invoke(Loc.F("Shell.Saved0", Path.GetFileName(path)));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem?.Invoke(Loc.F("Shell.CouldntSave0", Trouble.Reason(e)), e); }
    }

    [RelayCommand]
    public async Task Print()
    {
        if (!Writing.IsCompleted) { Say?.Invoke(Loc.T("Downrange.StillWriting")); return; }
        if (!Commit()) return;
        if (Sheet() is not { } sheet) { Say?.Invoke(Loc.T("Downrange.NothingToSave")); return; }
        var paper = Paper;
        try
        {
            string path = CardPdf.PrintPath(PdfName);
            Writing = Task.Run(() => DownrangePdf.Write(sheet, path, paper));
            await Writing;
            switch (CardPrinter.Print(path))
            {
                case PrintResult.Printed: Say?.Invoke(Loc.T("Downrange.SentToPrinter")); break;
                case PrintResult.Opened: Say?.Invoke(Loc.T("Downrange.OpenedToPrint")); break;
                default: SayProblem?.Invoke(Loc.T("Downrange.CouldNotPrint"), null); break;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { SayProblem?.Invoke(Loc.F("Downrange.CouldNotPrint0", Trouble.Reason(e)), e); }
    }
}
