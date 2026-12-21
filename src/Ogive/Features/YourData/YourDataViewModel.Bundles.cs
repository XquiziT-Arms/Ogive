using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Privacy;
using Ogive.Core.Store;

namespace Ogive.Features.YourData;

public sealed partial class YourDataViewModel
{
    /// <summary>What a bundle of the open load holds, a line each (the load file, then its side records by kind).</summary>
    public ObservableCollection<string> BundleParts { get; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasBundleNote))] string _bundleNote = "";
    [ObservableProperty] bool _canExport;
    [ObservableProperty] string _exportTitle = "";

    public bool HasBundleNote => BundleNote.Length > 0;

    /// <summary>Writes what is typed on the open sheets (Brass, Test plan, Range days, Spreads,
    /// Explorer, Downrange; Rifles, Workup) before a bundle is gathered, so it holds what they show. False when a box does not read (it
    /// stays as typed and marked). The shell sets it; the sheets are modal, so it rarely finds anything typed.</summary>
    public Func<bool> CommitSheets { get; set; } = () => true;

    /// <summary>A line for each side file that was not whole (what the bundle holds of it),
    /// and one when a box being typed in does not read.</summary>
    static IEnumerable<string> GapLines(BundleContent c, bool kept)
    {
        if (!kept) yield return Loc.T("YourData.Bundle.DraftNotKept");
        foreach (var g in c.Gaps)
            yield return Loc.F(g.Problem switch
            {
                SideProblem.Unreadable => g.FromBak ? "YourData.Bundle.GapHeld0" : "YourData.Bundle.GapHeldNone0",
                SideProblem.Salvaged => "YourData.Bundle.GapSalvaged0",
                SideProblem.Empty => "YourData.Bundle.GapLost0",
                _ => "YourData.Bundle.GapFromBak0",   // Restored, FromBak: the last good copy, as the sheets show it
            }, Loc.T("Store.Kind." + g.Kind));
        // Range mode files that could not be read are named, as the Workup guide names them
        if (c.UnreadJournals > 0) yield return Loc.F("Workup.RangeUnread", c.UnreadJournals.ToString(Loc.Culture));
    }

    /// <summary>The open load's bundle as it would be now: what goes in, or why it cannot be made yet.</summary>
    void ShowBundles()
    {
        BundleParts.Clear();
        BundleNote = "";
        var s = CurrentLoad();
        CanExport = s?.Path is { Length: > 0 } && !Busy;
        ExportTitle = s == null ? "" : s.Title;
        if (s == null) { BundleNote = Loc.T("YourData.Bundle.NoLoad"); return; }
        if (s.Path is not { Length: > 0 } path) { BundleNote = Loc.T("YourData.Bundle.NotSaved"); return; }
        var notes = new List<string>();
        if (s.Changed) notes.Add(Loc.T("YourData.Bundle.SavedFileOnly"));
        BundleParts.Add(Loc.F("YourData.Bundle.PartLoad0", Path.GetFileName(path)));
        try
        {
            bool kept = CommitSheets();
            var c = Bundles.Gather(StoreNow, [], path, LoadLinks.IdentityOf(s));
            Part("YourData.Bundle.PartBrass0", c.Brass.Lots.Count);
            Part("YourData.Bundle.PartPlans0", c.Plans.Plans.Count);
            Part("YourData.Bundle.PartDays0", c.Days.Days.Count);
            Part("YourData.Bundle.PartStrings0", c.Strings.Loads.Sum(l => l.Strings.Count));
            Part("YourData.Bundle.PartSpreads0", c.Spreads.Loads.Count);
            Part("YourData.Bundle.PartExplorer0", c.Explorer.Loads.Count);
            Part("YourData.Bundle.PartDownrange0", c.Downrange.Loads.Count);
            Part("YourData.Bundle.PartRifles0", c.Rifles.Rifles.Count);
            Part("YourData.Bundle.PartWorkups0", c.Workups.Workups.Count);
            Part("YourData.Bundle.PartBullets0", c.Bullets.Lots.Count);
            Part("YourData.Bundle.PartLots0", c.Lots.Lots.Count);
            Part("YourData.Bundle.PartLabels0", c.Labels.Loads.Count);
            Part("Data.Bundle.PartTraces0", c.Traces.Loads.Sum(l => l.Traces.Count));
            notes.AddRange(GapLines(c, kept));
        }
        catch (Exception e) when (Trouble.IsFileProblem(e)) { Trouble.Log("bundle parts", e); }
        BundleParts.Add(Loc.T("YourData.Bundle.PartInside"));
        BundleNote = string.Join("\n", notes);
    }

    void Part(string key, int count)
    {
        if (count > 0) BundleParts.Add(Loc.F(key, count.ToString(Loc.Culture)));
    }

    /// <summary>Writes the open load's saved file and its side records into one bundle file the user names.</summary>
    [RelayCommand]
    public async Task ExportBundle()
    {
        var s = CurrentLoad();
        if (s?.Path is not { Length: > 0 } path || Busy) return;
        if (!BundlePasswordNow(out string? password)) return;   // A lock asked for with boxes not ready
        var share = ShareChoice;
        if (s.Changed)
        {
            string answer = await Confirm(Loc.T("YourData.Bundle.ChangedTitle"), Loc.T("YourData.Bundle.ChangedText"),
                Loc.T("YourData.Bundle.ExportSaved"), "", null, false);
            if (answer != "primary" || !IsOpen) return;
        }
        string? dest = await PickSave(Loc.T("YourData.Bundle.ExportTitle"), Path.GetFileNameWithoutExtension(path) + Bundles.Extension,
            Loc.T("YourData.Bundle.Kind"), Bundles.Extension.TrimStart('.'));
        if (dest == null || !IsOpen) return;
        var id = LoadLinks.IdentityOf(s);
        var store = StoreNow;
        bool kept = CommitSheets();   // What the open sheets show, typed or not
        Busy = true;
        try
        {
            var gaps = (int)(await FileWork(() =>
            {
                var bytes = BoundedFile.ReadAllBytes(path, LoadHistory.MaxLoadBytes);
                // The photos' details always go; made for sharing, the fields not ticked go too; then locked
                var c = ShareFilter.Out(Bundles.Gather(store, bytes, path, LoadLinks.Read(path) ?? id), share, store.Folder);
                Bundles.Write(c, dest, null, password);
                return c.Gaps.Count + c.UnreadJournals;
            }) ?? 0);
            if (password != null) BundlePassword = BundlePasswordAgain = "";
            // A file that was not whole is said; the notes the sheet shows next say what the bundle holds
            Say?.Invoke(Loc.F(gaps > 0 || !kept ? "YourData.Bundle.ExportedGaps0"
                : password != null ? "Privacy.Bundle.ExportedLocked0" : share != null ? "Privacy.Bundle.ExportedShare0" : "YourData.Bundle.Exported0",
                Path.GetFileName(dest)));
        }
        catch (Exception e) when (Trouble.IsFileProblem(e) || e is FileTooLargeException)
        {
            Trouble.Log("export a bundle", e);
            SayProblem?.Invoke(Loc.F("YourData.Bundle.NotExported0", Trouble.Reason(e)), e);
        }
        finally { Busy = false; if (IsOpen) ShowBundles(); }
    }

    /// <summary>Reads a bundle (checked whole first: nothing is written from a damaged one), asks for the folder to put the load
    /// in, asks before anything there is replaced (Replace keeps the file as it was in the history and makes a backup of the
    /// side files first, and asks again when a tab open on that file has changes not saved; Keep both picks a free name),
    /// then merges its side records and writes the load, and opens it.</summary>
    [RelayCommand]
    public async Task ImportBundle()
    {
        if (Busy) return;
        string? file = await PickOpen(Loc.T("YourData.Bundle.ImportTitle"), Loc.T("YourData.Bundle.Kind"), [Bundles.Extension.TrimStart('.')]);
        if (file == null || !IsOpen) return;
        var store = StoreNow;
        Busy = true;
        try
        {
            string problem = "";
            BundleContent? c;
            try { c = (BundleContent?)await FileWork(() => Bundles.Read(file, store.Folder, out problem)); }
            catch (Exception e) when (Trouble.IsFileProblem(e)) { Trouble.Log("read a bundle", e); c = null; problem = "YourData.Bundle.Damaged"; }
            if (c == null && problem == LockedFile.Needed && IsOpen)
            {
                // A locked bundle; its password is asked for (and kept nowhere)
                Busy = false;
                string? password = await Ask(Path.GetFileName(file));
                if (password == null || !IsOpen) return;
                Busy = true;
                try { c = (BundleContent?)await FileWork(() => Bundles.Read(file, store.Folder, out problem, password)); }
                catch (Exception e) when (Trouble.IsFileProblem(e)) { Trouble.Log("read a bundle", e); c = null; problem = "YourData.Bundle.Damaged"; }
            }
            if (c == null)
            {
                BundleNote = Loc.T(problem.Length > 0 ? problem : "YourData.Bundle.Damaged");
                SayProblem?.Invoke(BundleNote, null);
                return;
            }
            if (!IsOpen) return;
            string? folder = await PickFolder(Loc.T("YourData.Bundle.PickFolder"));
            if (folder == null || !IsOpen) return;
            string name = Bundles.SafeName(c.FileName);
            string dest = Path.Combine(folder, name);
            bool replace = false;
            if (Bundles.Taken(store, dest))
            {
                string answer = await Confirm(Loc.T("YourData.Bundle.TakenTitle"), Loc.F("YourData.Bundle.TakenText", name),
                    Loc.T("YourData.Bundle.KeepBoth"), Loc.T("YourData.Bundle.Replace"), null, false);
                if (answer == "cancel" || !IsOpen) return;
                if (answer == "primary") dest = Path.Combine(folder, Bundles.KeepBothName(store, folder, name));
                else replace = true;
            }
            if (replace && OpenLoads().FirstOrDefault(s => s.Path is { } p && BrassLots.PathComparer.Equals(Path.GetFullPath(p), Path.GetFullPath(dest))) is { Changed: true })
            {
                // A tab open on that file has changes not saved; replacing reloads it, so say so and ask
                // again, with going ahead marked as losing something
                string sure = await Confirm(Loc.T("YourData.Bundle.TakenTitle"), Loc.F("YourData.Bundle.ReplaceUnsaved0", name),
                    Loc.T("YourData.Bundle.Replace"), "", null, true);
                if (sure != "primary" || !IsOpen) return;
            }
            int keep = Prefs.Data.KeepBackups;
            bool wrote = false;
            string? backup;
            BundleCounts counts = default;
            await KeepsDone();   // A queued keep lands before the import, not on top of it
            try
            {
                if (replace) KeepBeforeReplace(dest);
                backup = (string?)await FileWork(() =>
                {
                    lock (_historyGate)   // not while a keep writes
                    {
                        // A replace changes records already here, so the side files are backed up first;
                        // So does an import that keeps records here over the bundle's or drops any to a cap
                        string? made = replace || Bundles.Preview(store, c, dest).Any ? Backups.Make(store) : null;
                        if (made != null) Backups.Prune(store, keep);
                        Bundles.Import(store, c, dest, out counts, () => wrote = true);
                        return made;
                    }
                });
            }
            finally
            {
                if (replace && wrote) FileReplaced?.Invoke(dest);   // The tab reads the file whenever it was written
            }
            // What was kept and dropped is named, with the backup that holds the files as they were
            Say?.Invoke(counts.Any && backup != null
                ? Loc.F("Data.Bundle.ImportedCounts0123", Path.GetFileName(dest), counts.Kept, counts.Dropped, Path.GetFileName(backup))
                : backup != null
                ? Loc.F("YourData.Bundle.ImportedBackup01", Path.GetFileName(dest), Path.GetFileName(backup))
                : Loc.F("YourData.Bundle.Imported0", Path.GetFileName(dest)));
            Busy = false;
            OpenLoad?.Invoke(dest);
        }
        catch (Exception e) when (Trouble.IsFileProblem(e) || e is FileTooLargeException)
        {
            Trouble.Log("import a bundle", e);
            SayProblem?.Invoke(Loc.F("YourData.Bundle.NotImported0", Trouble.Reason(e)), e);
        }
        finally { Busy = false; if (IsOpen) ShowTab(); }
    }
}
