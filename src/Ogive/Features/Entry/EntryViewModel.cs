using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;

namespace Ogive.Features.Entry;

/// <summary>The small sheet that saves the load's cartridge, bullet or powder to the user's own database: the names
/// to save it under, and whether that makes a new entry or updates one. What saving and removing do is the shell's
/// business (<see cref="Save"/>, <see cref="Remove"/>, <see cref="Exists"/>). Remove always means the entry the load itself
/// names (the names the sheet opened with), never whatever has been typed since; the shell asks before it deletes.</summary>
public sealed partial class EntryViewModel : ObservableObject
{
    [ObservableProperty] bool _isOpen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MakerTip), nameof(NameTip), nameof(LotTip))] string _table = "";
    public string MakerTip => EntryTips.Of(Table, "maker");
    public string NameTip => EntryTips.Of(Table, "name");
    public string LotTip => EntryTips.Of(Table, "lot");
    [ObservableProperty] string _heading = "";
    [ObservableProperty] string _note = "";
    [ObservableProperty] bool _hasMaker;
    [ObservableProperty] string _maker = "";
    [ObservableProperty] string _name = "";
    [ObservableProperty] string _lot = "";
    [ObservableProperty] bool _found;
    [ObservableProperty] string _primary = Loc.T("Shell.Save");
    [ObservableProperty] bool _canSave;
    [ObservableProperty] string _status = "";
    /// <summary>The load's own entry is in the user's database: the one Remove takes away, whatever is typed above.</summary>
    [ObservableProperty] bool _hasOwn;
    [ObservableProperty] string _removeText = "";
    (string Maker, string Name, string Lot) _own;

    public Func<string, string, string, string, bool> Exists { get; set; } = (_, _, _, _) => false;
    /// <summary>The library has an entry of these names.</summary>
    public Func<string, string, string, string, bool> InLibrary { get; set; } = (_, _, _, _) => false;
    public Action<string, string, string, string> Save { get; set; } = (_, _, _, _) => { };
    public Action<string, string, string, string> Remove { get; set; } = (_, _, _, _) => { };

    public void Open(string table, string maker, string name, string lot)
    {
        Table = table;
        Heading = Loc.T("Entry.Heading." + table);
        Note = Loc.T("Entry.Note." + table);
        HasMaker = table != "caliber";
        Maker = maker;
        Name = name;
        Lot = lot;
        _own = (maker, name, lot);
        HasOwn = name.Trim().Length > 0 && Exists(table, maker, name, lot);
        RemoveText = Loc.F("Entry.Remove0", name.Trim());
        Check();
        IsOpen = true;
    }

    partial void OnMakerChanged(string value) => Check();
    partial void OnNameChanged(string value) => Check();
    partial void OnLotChanged(string value) => Check();

    void Check()
    {
        CanSave = Name.Trim().Length > 0;
        Found = CanSave && Exists(Table, Maker, Name, Lot);
        Primary = Found ? Loc.T("Entry.Update") : Loc.T("Shell.Save");
        Status = !CanSave ? Loc.T("Entry.GiveItAName") : Found
            ? Loc.T("Entry.YouHaveAnEntryOf")
            : InLibrary(Table, Maker, Name, Lot)
                ? Loc.T("Entry.TheLibraryAlreadyHasThis")
            : Loc.T("Entry.ANewEntryInYour");
    }

    [RelayCommand] void Confirm() { if (!CanSave) return; IsOpen = false; Save(Table, Maker, Name, Lot); Closed(); }
    [RelayCommand] void Delete() { if (!HasOwn) return; IsOpen = false; Remove(Table, _own.Maker, _own.Name, _own.Lot); Closed(); }
    [RelayCommand] public void Close() { IsOpen = false; Closed(); }

    /// <summary>The sheet has closed, by any way out, after Save or Remove had what they needed.</summary>
    public Action Closed { get; set; } = () => { };
}
