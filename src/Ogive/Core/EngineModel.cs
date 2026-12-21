using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>Which of GMP's interior-ballistics models the loads run with, built the way GMP's own app builds it
/// (its <c>Bnp1Startup.Settings</c>): the model, the BNP1 store's resolver, the heat loss and the covolume switch,
/// and the store told which settings its seeds are made with. The store is GMP's own file of BNP1 powders, next to the
/// user database, and Ogive uses it as GMP does: a powder's first BNP1 run writes its starting values there.</summary>
public sealed class EngineModel
{
    /// <summary>GMP's choices for the BNP1 heat loss: the share of the model's full heat loss that is used.</summary>
    public static readonly IReadOnlyList<double> HeatLossSteps = [1, 0.75, 0.5, 0.25, 0];

    public static string StoreFile => Path.Combine(UserEntries.Folder, "bnp1-powders.json");

    public EngineModel(string? storeFile = null)
    {
        StorePath = storeFile ?? StoreFile;
        Store = Bnp1PowderStore.Load(StorePath);
        // The base table with the user's copy next to the store (an imported check file), as GMP's
        // app loads it at start; the Kolbe powders list's import writes there
        Store.BaseTable = Bnp1BaseTable.Load(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(StorePath)) ?? ".", Bnp1BaseTable.FileName));
        Editing.OutsideCopies.WatchBnp1(Store, StorePath);   // A change made outside is kept before a write
    }

    /// <summary>The file the store was read from, so a sheet can read the same powders into a store of its own
    /// (<see cref="SecondOpinion"/>) without touching this one's seeding settings.</summary>
    public string StorePath { get; }

    public Bnp1PowderStore Store { get; }
    readonly object _resolving = new();

    /// <summary>The store's resolver, one load at a time. The store hands a seed that is still being worked out to
    /// every run waiting for the same load, also to one started after the heat loss or covolume changed; taking turns
    /// means a run made with new settings never gets a seed made with the old ones. Runs off the UI thread.</summary>
    Bnp1Powder? Resolve(System.Xml.Linq.XDocument load)
    {
        lock (_resolving) return Store.Resolve(load);
    }

    /// <summary>GMP's rule for a saved heat loss: 0 to 1, anything else is the full heat loss.</summary>
    public static double HeatLoss(double saved) => saved >= 0 && saved <= 1 ? saved : 1;

    /// <param name="compare">GMP's "compare" setting: with BNP1 on, the load also runs through the model of
    /// Gordon's Reloading Tool. Off whenever BNP1 is off, as GMP keeps it.</param>
    /// <param name="halfNodes">The half-nodes choice (Ogive's <c>Prefs.HalfNodes</c>, GMP's OBT "Include half-nodes").
    /// Since its app puts it in the engine's settings, on unless saved off
    /// (<c>Bnp1Startup.HalfNodes</c>), so the result's optimal barrel time takes its node list from it.</param>
    /// <remarks>Built exactly as GMP's app builds them (<c>Bnp1Startup.Settings</c>): the seed check a load keeps
    /// (<c>Bnp1LoadSeed</c>) is made from these settings, half nodes included, so a seed GMP kept is Ogive's and back.
    /// The same choice feeds the views GMP's barrel-time window feeds (<see cref="BarrelTiming.Of"/>,
    /// <see cref="LadderNodes.Of"/>).</remarks>
    public Settings Build(bool bnp1, double heatLoss, bool covolume, bool compare = false, bool halfNodes = true)
    {
        var settings = new Settings
        {
            Model = bnp1 ? InteriorModel.Bnp1 : InteriorModel.Grt,
            Bnp1Powder = Resolve,
            Bnp1HeatLoss = HeatLoss(heatLoss),
            Bnp1Covolume = covolume,
            CompareGrt = bnp1 && compare,
            HalfNodes = halfNodes,
        };
        Store.SeedSettings = settings;
        return settings;
    }
}
