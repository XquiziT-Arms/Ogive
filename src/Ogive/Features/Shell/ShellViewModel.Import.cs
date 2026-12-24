using Grt.Core.Import;
using Ogive.Core;
using Ogive.Features.Import;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Measured page's Import (GMP's "Import ▸"): the sheet, the pickers and files dropped on the
/// window. Kept apart from the shell's main file; the main file only registers the sheet.</summary>
public sealed partial class ShellViewModel
{
    public ImportViewModel Imports { get; } = new();

    /// <summary>The drop veil says "import" while chronograph or trace files are held over the Measured page.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty, CommunityToolkit.Mvvm.ComponentModel.NotifyPropertyChangedFor(nameof(DropTitle), nameof(DropDetail))]
    bool _dropImport;
    public string DropTitle => DropImport ? Loc.T("Import.DropToImport") : Loc.T("Shell.DropToOpen");
    public string DropDetail => DropImport ? Loc.T("Import.DropDetail") : Loc.T("Shell.EachLoadOpensInIts");

    void WireImport()
    {
        Imports.Say = Say;
        Imports.Problem = SayProblem;
        Imports.Pick = PickImportAsync;
        Imports.PlanFor = PlanForImport;   // Offer the load's test plan
        // The device list keeps the chronograph last chosen
        Imports.LastDevice = () => Enum.TryParse<ImportDevice>(Prefs.ImportDevice, out var d) && Enum.IsDefined(d) ? d : null;
        Imports.DeviceChosen = d => { if (Prefs.ImportDevice != d.ToString()) { Prefs.ImportDevice = d.ToString(); Prefs.Save(); } };
        Imports.Added = id =>
        {
            Page = Page.Measured;
            Measure.Select(id);
        };
        Measure.ImportFiles = () => OpenImport();
    }

    async Task<IReadOnlyList<string>> PickImportAsync(ImportKind kind)
    {
        if (Host is not { } host) return [];
        string title = Loc.T(kind.NameKey);
        if (kind.Folder) return await host.PickFolderAsync(title) is { } folder ? [folder] : [];
        return await host.PickOpenFilesAsync(title, kind.FileKind, kind.Extensions);
    }

    /// <summary>Opens the Import sheet on the load's chosen measurement sheet (a new one when it has none).</summary>
    public void OpenImport(ImportDevice? device = null, IReadOnlyList<string>? files = null)
    {
        if (Session is not { } s || HoldsLoadOrEntry || ConfirmOpen || TourOpen) return;
        Palette.Close();
        AboutOpen = ModelOpen = false;
        if (Page != Page.Measured) Page = Page.Measured;
        Imports.Open(s, Units, Measure.CurrentSheetId, device, files);
    }

    /// <summary>Whether files dropped now would be imported: a load is open and no sheet or question is in the way.</summary>
    public bool CanDropImport => Session != null && !ConfirmOpen && !HoldsLoadOrEntry && !TourOpen && !Imports.IsOpen;

    /// <summary>Files dropped on the Measured page: the Import sheet, on the device they most likely come from. The guess
    /// reads the file, so it runs off the UI thread; when no device is guessed the files are kept, so
    /// choosing the device reads them (N2), and files of different kinds dropped together are refused with a word (N3).</summary>
    public async void ImportDropped(IReadOnlyList<string> paths)
    {
        if (!CanDropImport || paths.Count == 0) return;
        try
        {
            var (device, problem) = await GuessWork(paths);
            if (!CanDropImport) return;   // something else opened while the file was read
            if (problem != null) { SayProblem(problem, null); return; }
            OpenImport(device, paths);   // no device guessed: the sheet asks for it and keeps the files
        }
        catch (Exception e)
        {
            Trouble.Log("import guess", e);
            SayProblem(Loc.F("Import.Failed", Path.GetFileName(paths[0]), Trouble.Reason(e)), e);
        }
    }

    /// <summary>Runs the guess (tests run it in place).</summary>
    public Func<IReadOnlyList<string>, Task<(ImportDevice? Device, string? Problem)>> GuessWork { get; set; } =
        paths => Task.Run(() => (MeasureImport.Guess(paths, out var problem), problem));

    IEnumerable<PaletteItem> ImportActions(string g)
    {
        if (Session == null) yield break;
        yield return new("folder", Loc.T("Import.Action"), Loc.T("Import.ActionDetail"), "", g, () => OpenImport());
        foreach (var k in MeasureImport.Kinds)
        {
            var kind = k;
            yield return new("folder", Loc.T(kind.NameKey), Loc.T("Import.ActionDetail"), "", g, () => OpenImport(kind.Device));
        }
    }
}
