using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ogive.Core;

namespace Ogive.Features.Screens;

/// <summary>A tile the wall view can show, ticked when it does.</summary>
public sealed partial class WallChoice(ScreenTile tile, bool on, Action<WallChoice> changed) : ObservableObject
{
    public ScreenTile Tile { get; } = tile;
    public string Id => Tile.Id;
    public string Title => Tile.Title;
    [ObservableProperty] bool _isOn = on;
    partial void OnIsOnChanged(bool value) => changed(this);
    public void Relocalize() => OnPropertyChanged(nameof(Title));
}

/// <summary>What a popped-out window or the wall view shows above its tiles: what it is, the open load it
/// follows, and (the wall) which tiles it shows.</summary>
public sealed partial class ScreenWindowModel : ObservableObject
{
    public ScreenWindowModel(string id, Func<string> title)
    {
        Id = id;
        _title = title;
        Heading = title();
    }

    readonly Func<string> _title;
    /// <summary>The window's id: a tile's id, or <see cref="ScreenTiles.WallId"/>.</summary>
    public string Id { get; }
    public bool IsWall => Id == ScreenTiles.WallId;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(WindowTitle))] string _heading;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WindowTitle), nameof(HasLoad))] string _loadTitle = "";
    [ObservableProperty] bool _fullScreen;
    /// <summary>Something to say in place of the tiles (no load open, no tile chosen); empty when they show.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNote))] string _note = "";

    public bool HasLoad => LoadTitle.Length > 0;
    public bool HasNote => Note.Length > 0;
    /// <summary>The title bar's text: the tile, the load it shows, and the app.</summary>
    public string WindowTitle => LoadTitle.Length > 0 ? $"{Heading} · {LoadTitle} · Ogive" : $"{Heading} · Ogive";

    /// <summary>The wall view's tiles to choose from (empty for a popped-out tile).</summary>
    public ObservableCollection<WallChoice> Choices { get; } = [];

    /// <summary>Full screen on and off (the wall view's button and F11).</summary>
    public Action ToggleFull { get; set; } = () => { };
    [RelayCommand] void ToggleFullScreen() => ToggleFull();

    public string FullScreenLabel => Loc.T(FullScreen ? "Screens.LeaveFullScreen" : "Screens.FullScreen");
    partial void OnFullScreenChanged(bool value) => OnPropertyChanged(nameof(FullScreenLabel));

    public void Relocalize()
    {
        Heading = _title();
        OnPropertyChanged(nameof(FullScreenLabel));
        foreach (var c in Choices) c.Relocalize();
    }
}
