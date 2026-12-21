using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;
using Ogive.Core.Portable;

namespace Ogive.Features.Shell;

/// <summary>The "Move to another computer" sheet's place in the shell, the portable-mode
/// note and the check before a save. Kept apart from the shell's main file, which only lists the sheet with the others,
/// calls <see cref="WireTransfer"/>, registers the "transfer" command, and asks <see cref="SaveRefused"/> before a
/// save.</summary>
public sealed partial class ShellViewModel
{
    public Transfer.TransferViewModel Transfer { get; } = new();

    /// <summary>Ogive runs in portable mode (the marker beside the program).</summary>
    [ObservableProperty] bool _isPortable;
    /// <summary>The note shown while Ogive runs from a removable drive; "" when there is none.</summary>
    [ObservableProperty] string _portableNote = "";
    [ObservableProperty] bool _showPortableNote;

    void WireTransfer()
    {
        Transfer.Prefs = () => Prefs;
        Transfer.LoadsFolder = () => _loadsFolder;
        Transfer.UserFolder = () => User.Folder;
        Transfer.PickSave = name => Host?.PickSaveFileAsync(Loc.T("Transfer.Write"), name, (Loc.T("Transfer.Kind"), MoveFile.Extension.TrimStart('.')))
            ?? Task.FromResult<string?>(null);
        Transfer.PickOpen = () => Host?.PickOpenFileAsync(Loc.T("Transfer.Open"), Loc.T("Transfer.Kind"), MoveFile.Extension.TrimStart('.'))
            ?? Task.FromResult<string?>(null);
        Transfer.PickFolder = () => Host?.PickFolderAsync(Loc.T("Transfer.CopyPick")) ?? Task.FromResult<string?>(null);
    }

    /// <summary>Opens the sheet: write a move file, open one and merge it, make a portable copy.</summary>
    [RelayCommand]
    public void OpenTransfer()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Transfer.IsPortable = IsPortable;
        Transfer.OnRemovable = ShowPortableNote;
        Transfer.Open();
    }

    /// <summary>Called once the window is up. In portable mode: a data folder that cannot be written (a read-only or full
    /// stick) is said plainly now, and while Ogive runs from a removable drive the note says the stick must stay in
    /// until Ogive is closed.</summary>
    public void StartPortable(bool on, string problem)
    {
        IsPortable = on;
        if (!on) return;
        if (PortableMode.Removable(PortableMode.ProgramFolder))
        {
            PortableNote = Loc.T("Portable.Note");
            ShowPortableNote = true;
        }
        if (problem.Length > 0) SayProblem(Loc.F("Portable.StartProblem0", Loc.T(problem)));
    }

    [RelayCommand]
    public void HidePortableNote() => ShowPortableNote = false;

    /// <summary>In portable mode, true while the data folder on the stick cannot be written (read-only or full): opening a
    /// load then keeps no version in the history, so nothing is written behind the user's back. Said once at start.</summary>
    internal static bool DataRefused() => PortableMode.Active && PortableMode.WhyNot(AppPaths.Root, 256 << 10) != "";

    /// <summary>Before a save: the plain reason it cannot be written (a language key), "" when it can. In portable mode a
    /// folder that cannot be written is caught too; anywhere, a drive without room.</summary>
    internal static string SaveRefused(string path)
    {
        string folder;
        long need = 256 << 10;
        try
        {
            string full = System.IO.Path.GetFullPath(path);
            folder = System.IO.Path.GetDirectoryName(full) ?? ".";
            if (File.Exists(full)) need = Math.Max(need, new FileInfo(full).Length * 2);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return ""; }
        if (PortableMode.Active && PortableMode.Inside(folder)) return PortableMode.WhyNot(folder, need);
        return PortableMode.Fits(folder, need) ? "" : "Portable.Full";
    }
}
