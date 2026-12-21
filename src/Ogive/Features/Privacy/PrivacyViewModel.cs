using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;
using Ogive.Core.Privacy;
using Ogive.Core.Store;

namespace Ogive.Features.Privacy;

/// <summary>A line of the privacy page.</summary>
public sealed record PrivacyRow(string Id, string Name, string What, string Where)
{
    public bool HasWhere => Where.Length > 0;
    public string Spoken => HasWhere ? $"{Name}. {What} {Where}" : $"{Name}. {What}";
}

/// <summary>The privacy page. It lists everything Ogive keeps on this computer and where, every way
/// a file comes in, and every way one goes out (<see cref="PrivacyInventory"/>), and says plainly that Ogive goes online
/// only for the update check, if it is on. Read only: nothing here writes.</summary>
public sealed partial class PrivacyViewModel : ObservableObject
{
    /// <summary>Where the side files are (tests set it).</summary>
    public Func<SideStore> Store { get; set; } = () => new SideStore();

    public ObservableCollection<PrivacyRow> Stored { get; } = [];
    public ObservableCollection<PrivacyRow> ComesIn { get; } = [];
    public ObservableCollection<PrivacyRow> GoesOut { get; } = [];

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _dataFolder = "";

    /// <summary>Portable mode is in force (tests set it). In portable mode the page says the drive, not
    /// this computer: everything is kept in the OgiveData folder beside the program.</summary>
    public Func<bool> Portable { get; set; } = () => Ogive.Core.Portable.PortableMode.Active;

    [ObservableProperty] string _intro = "";
    [ObservableProperty] string _storedCaps = "";
    [ObservableProperty] string _storedName = "";

    public void Open()
    {
        Show();
        IsOpen = true;
    }

    [RelayCommand]
    public void Close() => IsOpen = false;

    public void Relocalize()
    {
        if (IsOpen) Show();
    }

    void Show()
    {
        var store = Store();
        DataFolder = store.Folder;
        bool portable = Portable();
        Intro = Loc.T(portable ? "HelpR77.Privacy.IntroPortable" : "Privacy.Intro");
        StoredCaps = Loc.T(portable ? "HelpR77.Privacy.StoredCapsPortable" : "Privacy.StoredCaps");
        StoredName = Loc.T(portable ? "HelpR77.Privacy.StoredNamePortable" : "Privacy.StoredName");
        Stored.Clear();
        ComesIn.Clear();
        GoesOut.Clear();
        foreach (var item in PrivacyInventory.Items)
        {
            string where = "";
            if (item.Where != null)
            {
                try { where = item.Where(store); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { where = ""; }
            }
            else if (item.Section == PrivacySection.Stored) where = Loc.T("Privacy.Stored.LoadsWhere");
            var row = new PrivacyRow(item.Id, Loc.T(item.NameKey), Loc.T(item.WhatKeyFor(portable)), where);
            (item.Section switch { PrivacySection.Stored => Stored, PrivacySection.ComesIn => ComesIn, _ => GoesOut }).Add(row);
        }
    }

    /// <summary>Shows Ogive's data folder in the system's file manager.</summary>
    [RelayCommand]
    public void ShowFolder()
    {
        string folder = Store().Folder;
        try { Directory.CreateDirectory(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble.Log("privacy folder", e); }
        Reveal.InFolder(folder);
    }
}
