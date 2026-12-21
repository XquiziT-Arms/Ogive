using Ogive.Controls;
using Ogive.Core;
using Ogive.Design;

namespace Ogive.Features.Card;

public sealed record CardRow(string Label, string Value, string Unit);

public sealed record CardGroup(string Title, string Name, IReadOnlyList<CardRow> Rows)
{
    /// <summary>The barrel has no name of its own: its title stands alone.</summary>
    public bool HasName => Name.Length > 0;
}

/// <summary>What the printable card of a load says: the inputs, the result, the pressure limit and how much of it
/// the simulation uses. All of it is text and curves the canvas already shows; the card computes nothing.</summary>
public sealed record LoadCardModel
{
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required string VelocityText { get; init; }
    public required string VelocityUnit { get; init; }
    public required string EnergyText { get; init; }
    public required string PressureText { get; init; }
    public required string PressureUnit { get; init; }
    /// <summary>The cartridge's pressure limit in the pressure unit; a dash when the cartridge gives none.</summary>
    public required string LimitText { get; init; }
    /// <summary>Whether the cartridge gives a limit: without one the dash stands alone, with no unit after it.</summary>
    public bool HasLimit { get; init; } = true;
    /// <summary>Peak pressure as a share of the limit, "83 %"; a dash without a limit.</summary>
    public required string PercentText { get; init; }
    public required string LevelText { get; init; }
    public required string LevelTone { get; init; }
    public required string LevelIcon { get; init; }
    public required double Ratio { get; init; }
    public required PressureLevel Level { get; init; }
    public required string ChargeText { get; init; }
    public required string ChargeUnit { get; init; }
    public required string FillText { get; init; }
    public required string BurntText { get; init; }
    public required string BarrelTimeText { get; init; }
    public required ChartModel PressureChart { get; init; }
    public required ChartModel VelocityChart { get; init; }
    public required string PressureCaption { get; init; }
    public required string VelocityCaption { get; init; }
    public required IReadOnlyList<CardGroup> Left { get; init; }
    public required IReadOnlyList<CardGroup> Right { get; init; }
    public required string ModelLine { get; init; }
    public required string MadeLine { get; init; }
    public required string DateText { get; init; }
    /// <summary>The measurements summary, when the load has measured charges and it was ticked; null otherwise.</summary>
    public CardMeasurements? Measurements { get; init; }
    /// <summary>A shot group, when the load has one with hits and it was ticked; null otherwise.</summary>
    public CardShotGroup? ShotGroup { get; init; }
    /// <summary>The load's notes, when ticked: on pages after the first.</summary>
    public IReadOnlyList<Ogive.Core.CardNote>? Notes { get; init; }
    public bool HasMeasurements => Measurements != null;
    public bool HasShotGroup => ShotGroup != null;
    public bool HasExtras => HasMeasurements || HasShotGroup;
    /// <summary>The shot group sits beside the measurements, or alone at the left and wider.</summary>
    public int ShotGroupColumn => HasMeasurements ? 1 : 0;
    public double ShotGroupWidth => HasMeasurements ? 318 : 440;
    /// <summary>The curves give up height when the card carries extras, so the inputs still fit the page.</summary>
    public double CurveHeight => HasExtras ? 112 : 200;
    /// <summary>The stamp at the top of every card.</summary>
    public string Stamp => Loc.T("Card.Stamp");
    /// <summary>The stripe at the foot of every card.</summary>
    public string Footer => Core.Profiles.ProfileStamp.After(Loc.T("Canvas.SimulationNotLoadDataStart"));   // The profile on the print
}

/// <summary>Draws a card to a file: a PNG picture of every page, or a vector PDF.</summary>
public static class LoadCard
{
    /// <summary>Writes the card to <paramref name="path"/>: a vector PDF (<see cref="CardPdf"/>, on <paramref name="paper"/>)
    /// when the name ends in .pdf, a PNG picture otherwise: the PDF's pages one under the other at 1600 pixels across,
    /// each as tall as its content needs (<see cref="CardPdf.ToPng(LoadCardModel, CardPaper, int)"/>). Neither touches
    /// the window, so this may run off the screen's thread.</summary>
    public static void Save(LoadCardModel card, string path, CardPaper paper = CardPaper.A4)
    {
        if (path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) { CardPdf.Write(card, path, paper); return; }
        // Like the PDF, into a temp file beside it first, so a failure never leaves half a picture
        byte[] png = CardPdf.ToPng(card, paper);
        CardPdf.Replace(path, s => s.Write(png));
    }
}
