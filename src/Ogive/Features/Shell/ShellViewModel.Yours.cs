using Grt.Core;
using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The text size, the canvas's tiles and panels, saved layouts, the shortcut keys and
/// favourite powders and bullets. Kept apart from the shell's main file, which only lists the sheet with the others,
/// runs the keys through <see cref="RunKey"/> and marks the pickers' favourites (<see cref="Starrable"/>).</summary>
public sealed partial class ShellViewModel : Yours.IYoursHost
{
    public Yours.YoursViewModel Yours { get; } = new();

    // ── the text size ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The text size the user chose (1 is 100 %).</summary>
    public double TextScale => Prefs.TextScale;

    double _effectiveScale = 1;
    /// <summary>The size the window draws at: <see cref="TextScale"/>, held down while the window is too small for it
    /// (MainWindow sets it).</summary>
    public double EffectiveScale
    {
        get => _effectiveScale;
        set { if (SetProperty(ref _effectiveScale, value)) Yours.ShowScale(); }
    }

    /// <summary>Keeps a new text size; <paramref name="say"/> tells it in a short message (the keys).</summary>
    public void SetTextScale(double value, bool say = false)
    {
        double clean = Core.TextScale.Clean(value);
        if (Math.Abs(clean - Prefs.TextScale) > 1e-9)
        {
            Prefs.TextScale = clean;
            Prefs.Save();
            OnPropertyChanged(nameof(TextScale));
            Yours.ShowScale();
        }
        if (say) Say(Loc.F("Yours.TextSizeIs", Core.TextScale.Percent(clean)));
    }

    // ── the canvas's layout ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>How the canvas is laid out now (CanvasView arranges itself after it).</summary>
    public CanvasLayout CanvasLayout => CanvasLayout.From(Prefs.ResultTiles, Prefs.PanelOrder, Prefs.HiddenPanels, Prefs.InspectorRight);

    /// <summary>Keeps a new layout of the canvas. Today's order is kept as no entry at all, so the prefs read as before.</summary>
    public void SetCanvasLayout(CanvasLayout layout)
    {
        Prefs.ResultTiles = ResultTiles.IsDefault(layout.Tiles) ? [] : [.. layout.Tiles];
        Prefs.PanelOrder = layout.Panels.SequenceEqual(CanvasPanels.Order) ? [] : [.. layout.Panels];
        Prefs.HiddenPanels = [.. CanvasPanels.Hidden(layout.Hidden)];
        Prefs.InspectorRight = layout.InspectorRight;
        Prefs.Save();
        OnPropertyChanged(nameof(CanvasLayout));
    }

    /// <summary>Puts a saved layout on screen (and its text size, when it keeps one).</summary>
    public void UseLayout(ScreenLayout layout)
    {
        SetCanvasLayout(CanvasLayout.From(layout.Tiles, layout.PanelOrder, layout.HiddenPanels, layout.InspectorRight));
        if (layout.TextScale is { } scale) SetTextScale(scale);
        Yours.Reload();
        Say(Loc.F("Yours.LayoutInUse", layout.Name));
    }

    public void SavePrefs() => Prefs.Save();

    // ── the keys ─────────────────────────────────────────────────────────────────────────────────────────────

    KeyMap? _keyMap;
    /// <summary>Which keys run which command: the user's own over the defaults.</summary>
    public KeyMap Keys => _keyMap ??= new KeyMap(Prefs.KeyOverrides);

    /// <summary>Gives <paramref name="id"/> the keys <paramref name="keys"/> (null: its own again). A key another command
    /// had goes from it, so no key ever runs two commands.</summary>
    public void SetKeys(string id, IReadOnlyList<KeyChord>? keys)
    {
        if (KeyMap.Command(id) is not { } command) return;
        var map = Keys;
        var want = (keys ?? command.Defaults).Where(g => !KeyMap.Reserved(g)).Distinct().Take(3).ToList();
        foreach (var other in KeyMap.Commands.Where(c => c.Id != id))
        {
            var had = map.Keys(other.Id);
            if (!had.Any(want.Contains)) continue;
            WriteKeys(other.Id, had.Where(g => !want.Contains(g)).ToList());
        }
        WriteKeys(id, want);
        KeysChanged();
    }

    void WriteKeys(string id, IReadOnlyList<KeyChord> keys)
    {
        if (KeyMap.Entry(id, keys) is { } entry) Prefs.KeyOverrides[id] = entry;
        else Prefs.KeyOverrides.Remove(id);
    }

    /// <summary>Every command gets its own keys back.</summary>
    public void ResetKeys()
    {
        Prefs.KeyOverrides.Clear();
        KeysChanged();
    }

    void KeysChanged()
    {
        Prefs.Save();
        _keyMap = null;
        OnPropertyChanged(nameof(Keys));
        OnPropertyChanged(nameof(ShortcutGroups));
        OnPropertyChanged(nameof(ShortcutColumns));
        RaiseShortcuts();   // The filtered lines follow the keys
    }

    /// <summary>Runs the command a shortcut found (MainWindow, after <see cref="KeyMap.Find"/>). False when it does
    /// nothing here (no load for the places, a sheet over them, no tab to close): the key is then not taken.</summary>
    public bool RunKey(string id)
    {
        switch (id)
        {
            case "palette": if (Palette.IsOpen) Palette.Dismiss(); else ShowPalette(); return true;
            case "new": _ = NewLoadAsync(); return true;
            case "open": _ = OpenAsync(); return true;
            case "save": _ = SaveAsync(); return true;
            case "saveAs": _ = SaveAsAsync(); return true;
            case "close": if (!HasTabs) return false; _ = CloseTabAsync(); return true;
            case "undo": Undo(); return true;
            case "redo": Redo(); return true;
            case "card": _ = SaveCardAsync(); return true;
            // The places stay as they are while a sheet is open
            case "canvas": return Go(Page.Canvas, true);
            case "ladder": return Go(Page.Ladder, true);
            case "measured": return Go(Page.Measured, true);
            case "library": return Go(Page.Library, false);
            case "nextTab": StepTab(1); return true;
            case "prevTab": StepTab(-1); return true;
            case "moveTabRight": NudgeTab(1); return true;   // 0.11 (A8): move the tab without dragging
            case "moveTabLeft": NudgeTab(-1); return true;
            case "pin": PinVariant(); return true;
            case "units": ToggleUnits(); return true;
            case "theme": ToggleTheme(); return true;
            case "compare": ToggleCompare(); return true;
            case "textBigger": SetTextScale(Core.TextScale.Next(TextScale, 1), true); return true;
            case "textSmaller": SetTextScale(Core.TextScale.Next(TextScale, -1), true); return true;
            case "textReset": SetTextScale(1, true); return true;
            case "yours":
                if (Yours.IsOpen) { Yours.Close(); return true; }
                if (SheetHoldsLoad) return false;
                OpenYours();
                return Yours.IsOpen;
            default: return false;
        }
    }

    bool Go(Page page, bool needsLoad)
    {
        if (needsLoad && !HasLoad || PlacesShut) return false;
        Page = page;
        return true;
    }

    /// <summary>The key hint of a command for a list line ("⌘K", "Ctrl+Shift+S"); "" when it has no key.</summary>
    public string KeyHint(string id) => Keys.Keys(id) is { Count: > 0 } k ? k[0].Text(Mac) : "";

    // ── favourites ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The favourite key of a picker line; null for a table that has none (cartridges).</summary>
    static string? FavouriteKey(string table, DbItem i) => table switch
    {
        "propellant" => Favourites.PowderKey(i.Maker, i.Name),
        "projectile" => Favourites.BulletKey(i.Maker, i.Name, i.Bullet?.Grain ?? 0, i.Bullet?.Diameter ?? 0),
        _ => null,
    };

    List<string>? FavouriteList(string table) => table switch
    {
        "propellant" => Prefs.FavPowders,
        "projectile" => Prefs.FavBullets,
        _ => null,
    };

    /// <summary>Adds or takes away a favourite and says so; an open picker is read again.</summary>
    public void ToggleFavourite(string table, string key)
    {
        if (FavouriteList(table) is not { } list || key.Length > Favourites.MaxKey) return;
        bool now = Favourites.Toggle(list, key);
        Prefs.Save();
        _favouriteItems.Clear();
        Yours.Reload();
        if (Palette.IsOpen) Palette.Refresh();
        Say(Loc.F(now ? "Yours.Favourited" : "Yours.Unfavourited", Favourites.Label(key)));
    }

    /// <summary>A picker line with its star: favourites are marked, and the star adds or takes away the line.</summary>
    PaletteItem Starrable(string table, DbItem i, PaletteItem line)
    {
        if (FavouriteKey(table, i) is not { } key || FavouriteList(table) is not { } list) return line;
        return line with { Star = () => ToggleFavourite(table, key), Starred = Favourites.Has(list, key) };
    }

    readonly Dictionary<string, (ReloadingDb Db, DbItem? Item)> _favouriteItems = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The entry a favourite names: the user's own first, then the library's; null when neither has it now.</summary>
    DbItem? FavouriteItem(string table, string key, IReadOnlyList<DbItem> own)
    {
        if (own.FirstOrDefault(i => Favourites.Compare.Equals(FavouriteKey(table, i), key)) is { } mine) return mine;
        string cacheKey = table + "\n" + key;
        if (_favouriteItems.TryGetValue(cacheKey, out var hit) && ReferenceEquals(hit.Db, Db)) return hit.Item;
        DbItem? found = null;
        string name = key.Split('|') is [_, var n, ..] ? n : "";
        if (name.Length > 0 && Db.Available)
            found = LibraryItems(table, name, 200).FirstOrDefault(i => Favourites.Compare.Equals(FavouriteKey(table, i), key));
        if (Db.Available) _favouriteItems[cacheKey] = (Db, found);
        return found;
    }

    /// <summary>The favourites of a picker that match <paramref name="query"/>, first in the list. Bullets
    /// for another bore are left out while the load's bore is known.</summary>
    List<(DbItem Item, string Key)> FavouriteLines(string table, string query)
    {
        var result = new List<(DbItem, string)>();
        if (FavouriteList(table) is not { Count: > 0 } list) return result;
        var own = UserItems(table, "");
        double? bore = table == "projectile" ? BulletDiameterMm() : null;
        foreach (string key in list)
        {
            if (FavouriteItem(table, key, own) is not { } item) continue;
            if (bore is { } mm && item.Bullet is { } b && Math.Abs(b.Diameter - mm) >= 0.035) continue;
            if (query.Length > 0 && PaletteViewModel.Score(LineTitle(table, item), query) < 0) continue;
            result.Add((item, key));
        }
        return result;
    }

    /// <summary>Stars the open load's powder or bullet, or takes its star away (the search box's actions).</summary>
    public void ToggleLoadFavourite(string table)
    {
        if (LoadFavouriteKey(table) is { } key) ToggleFavourite(table, key);
    }

    /// <summary>Whether a line is one of the favourites already listed first (by its key: the library hands out new
    /// entries on every search).</summary>
    static bool IsFavouriteLine(string table, DbItem i, List<(DbItem Item, string Key)> favourites) =>
        favourites.Count > 0 && FavouriteKey(table, i) is { } key && favourites.Any(f => Favourites.Compare.Equals(f.Key, key));

    /// <summary>The load's powder or bullet as a favourite key: the library's own line when it has one.</summary>
    string? LoadFavouriteKey(string table)
    {
        if (Session is not { } s) return null;
        var (maker, name, _) = UserEntries.Names(table, s.Doc);
        if (name.Trim().Length == 0) return null;
        if (table == "propellant") return Favourites.PowderKey(maker, name);
        double grain = s.GetBase(Fields.BulletWeight) / 0.00006479891, mm = s.GetBase(Fields.BulletDiameter) * 1000;
        var own = UserItems(table, "");
        var match = own.Concat(Db.Available ? LibraryItems(table, name, 200) : []).FirstOrDefault(i =>
            string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase) && string.Equals(i.Maker, maker, StringComparison.OrdinalIgnoreCase)
            && i.Bullet is { } b && Math.Abs(b.Grain - grain) < 0.05 && Math.Abs(b.Diameter - mm) < 0.01);
        return match != null ? FavouriteKey(table, match) : Favourites.BulletKey(maker, name, Math.Round(grain, 1), Math.Round(mm, 3));
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Opens Make it yours: text size, the canvas's tiles and panels, layouts, keys and favourites.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenYours()
    {
        if (ConfirmOpen || TourOpen || SheetHoldsLoad || Entries.IsOpen || Entry.IsOpen) return;
        Palette.Close();
        AboutOpen = ModelOpen = ShortcutsOpen = false;
        Yours.Ask = ConfirmAsync;   // All keys as usual asks first
        Yours.Open(this);
    }

    /// <summary>The search box's actions: the sheet, the text size, the layouts and the load's favourites.</summary>
    IEnumerable<PaletteItem> YoursActions(string g)
    {
        yield return new("sliders", Loc.T("Yours.Title"), Loc.T("Yours.Detail"), KeyHint("yours"), g, OpenYours);
        yield return new("plus", Loc.T("Yours.TextBigger"), Core.TextScale.Percent(TextScale), KeyHint("textBigger"), g, () => SetTextScale(Core.TextScale.Next(TextScale, 1), true));
        yield return new("sliders", Loc.T("Yours.TextSmaller"), Core.TextScale.Percent(TextScale), KeyHint("textSmaller"), g, () => SetTextScale(Core.TextScale.Next(TextScale, -1), true));
        foreach (var layout in Prefs.Layouts)
        {
            var l = layout;
            yield return new("canvas", Loc.F("Yours.UseLayout", l.Name), Loc.T("Yours.LayoutsTitle"), "", g, () => { UseLayout(l); Page = HasLoad ? Page.Canvas : Page; });
        }
        foreach (var table in new[] { "propellant", "projectile" })
            if (LoadFavouriteKey(table) is { } key && FavouriteList(table) is { } list)
            {
                bool on = Favourites.Has(list, key);
                yield return new("star", Loc.F(on ? (table == "propellant" ? "Yours.UnstarPowder" : "Yours.UnstarBullet") : (table == "propellant" ? "Yours.StarPowder" : "Yours.StarBullet"), Favourites.Label(key)),
                    Loc.T("Yours.FavouritesDetail"), "", g, () => ToggleLoadFavourite(table));
            }
    }
}
