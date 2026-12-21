namespace Ogive.Core.Store;

/// <summary>One pack bought (a powder jug, a primer box, a bullet box): the day, what was paid, what the pack
/// held (a powder's mass in kilograms, else a count) and a shop note. Kept in stock.json with its component.</summary>
public sealed class StockBuy : SideRecord
{
    public string Id { get; set; } = "";
    /// <summary>"yyyy-MM-dd", as GMP stores a date; text that is not a date is kept as typed.</summary>
    public string Date { get; set; } = "";
    /// <summary>What was paid, in the user's own currency (null: not typed).</summary>
    public decimal? Price { get; set; }
    /// <summary>What the pack held: a powder's mass in kilograms, else a count (null: not typed).</summary>
    public double? Size { get; set; }
    public string Shop { get; set; } = "";
    /// <summary>What the buy added to the amount on hand when it was logged (null: nothing).</summary>
    public double? Added { get; set; }
}
