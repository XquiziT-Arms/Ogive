namespace Ogive.Features.YourData;

/// <summary>The "what if" copy is compared with its load in the Compare, and a load file changed
/// outside Ogive is kept in the load history before Ogive writes over it.</summary>
public sealed partial class YourDataViewModel
{
    /// <summary>Puts two open loads in places A and B of Compare and runs them (the sheet is open on Compare).</summary>
    public Task CompareOpen(LoadSession first, LoadSession second)
    {
        FillCompareSources();
        var loads = OpenLoads().ToList();
        CompareSource? Find(LoadSession s)
        {
            int at = loads.IndexOf(s);
            return at < 0 ? null : CompareSources.ElementAtOrDefault(at);   // the open tabs come first, in this order
        }
        while (Slots.Count > MinSlots) Slots.RemoveAt(Slots.Count - 1);
        Slots[0].Source = Find(first);
        Slots[1].Source = Find(second);
        SlotChanged();
        return CanCompare ? Compare() : Task.CompletedTask;
    }

    /// <summary>Keeps the file as it is on disk now as a version ("replaced"), before Ogive writes over it.</summary>
    internal void KeepOutsideVersion(string path) => KeepBeforeReplace(path);
}
