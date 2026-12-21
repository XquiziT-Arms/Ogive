namespace Ogive.Core.Store;

/// <summary>One kind of side file, as the open-data export, its import and the format docs see it: its name (the file is
/// <c>&lt;name&gt;.json</c>), the schema Ogive writes, the C# type it reads into and the
/// check an import makes before it writes anything.</summary>
public sealed record SideKindInfo(string Name, int Schema, Type Doc, Func<byte[], bool> Reads)
{
    public string FileName => Name + ".json";
}

/// <summary>Every side file Ogive writes, in one list. A test holds it to the packaging must-not list,
/// to <see cref="Bundles.Parts"/> and to docs/formats/, so a new side file cannot be added without its format written.</summary>
public static class SideKinds
{
    static SideKindInfo Of<T>(SideKind<T> k) where T : SideDoc, new() => new(k.Name, k.Schema, typeof(T), b => SideStore.Reads(k, b));

    public static IReadOnlyList<SideKindInfo> All { get; } =
    [
        Of(BrassLots.Kind), Of(RangePlans.Kind), Of(RangeDays.Kind), Of(StringDays.Kind), Of(Spreads.Kind), Of(Explorer.Kind),
        Of(RangeHandsStore.Kind), Of(RangeWaitsStore.Kind), Of(GroupStatsStore.Kind), Of(Equipment.Kind), Of(Handguns.Kind),
        Of(CastLog.Kind), Of(StringConditions.Kind), Of(WeatherLogs.Kind), Of(OpticsStore.Kind), Of(Checklists.Kind),
        Of(BrassCases.Kind), Of(BatchRecipes.Kind), Of(Suppressors.Kind), Of(MatchLog.Kind), Of(ManualLoads.Kind), Of(Stock.Kind),
        Of(LoadHistory.Kind), Of(Backups.Kind), Of(Rifles.Kind), Of(BulletLots.Kind), Of(Workups.Kind), Of(AmmoLabels.Kind),
        Of(TypoChecks.Kind), Of(PressureTraces.Kind), Of(DownrangeStore.Kind), Of(LotsData.Kind),
        Of(FindMarks.Kind), Of(DbChanges.Kind),
    ];

    /// <summary>The kind a file name belongs to ("brass-lots.json"); null for a name Ogive does not know.</summary>
    public static SideKindInfo? ByFile(string fileName) =>
        All.FirstOrDefault(k => string.Equals(k.FileName, fileName, StringComparison.Ordinal));
}
