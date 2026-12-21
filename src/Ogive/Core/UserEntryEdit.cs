using Grt.Core;

namespace Ogive.Core;

/// <summary>One of the user's own entries being edited away from any load, GMP's way (its EntryEditorViewModel):
/// the entry is put into an empty load, the load's inputs are edited, and saving writes back only the columns whose
/// value changed (<c>DbEntry.Merge</c>). Every column the user did not touch, the ones Ogive never shows included,
/// keeps its text to the letter.</summary>
public sealed class UserEntryEdit
{
    readonly IReadOnlyList<(string Column, string Value)> _before;

    readonly Dictionary<string, string> _extras = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> _extrasBefore = new(StringComparer.Ordinal);

    /// <summary>The powder's pictures as edited (GMP's <c>PropellantPhotosViewModel</c> keeps the same working copy):
    /// the entry with its two uuid columns and nested pictures changed. Only a powder has them.</summary>
    UserEntry _pictures;
    bool _picturesChanged;
    readonly Func<DateTime> _clock;

    public UserEntryEdit(string table, UserEntry entry, bool isNew = false, Func<DateTime>? clock = null)
    {
        Table = table;
        Entry = entry;
        _pictures = entry;
        _clock = clock ?? (() => DateTime.Now);
        IsNew = isNew;
        Doc = LoadDocument.CreateEmpty();
        DbEntry.Apply(table, entry.Get, Doc);
        _before = DbEntry.FromLoad(table, Doc);
        foreach (var x in EntryExtras.Of(table)) _extras[x.Column] = _extrasBefore[x.Column] = entry.Get(x.Column);
        if (table == "projectile")
        {
            _tailType = LoadEdit.GetBase(Doc, Fields.TailType);
            Doc.ValueChanged += FollowTailType;
        }
    }

    /// <summary>A bullet's three tail sizes (GMP's gtailh, gTailDiaA, gTailDiaB).</summary>
    public static readonly IReadOnlyList<FieldDef> TailSizes = [Fields.TailLength, Fields.TailDiameterA, Fields.TailDiameterB];

    double _tailType;

    /// <summary>Changing a bullet's tail type to flatbase blanks its three tail sizes (0,
    /// as GMP stores an empty box), whatever changed it. Opening a flatbase entry that still has sizes (many of
    /// Gordon's) keeps them, and changing the type back leaves them blank. GMP's EntryEditorViewModel does the same.</summary>
    void FollowTailType(LoadDocument doc, string section, string name)
    {
        if (!section.Equals(Fields.TailType.Section, StringComparison.OrdinalIgnoreCase) || !name.Equals(Fields.TailType.Name, StringComparison.OrdinalIgnoreCase)) return;
        double now = LoadEdit.GetBase(Doc, Fields.TailType), was = _tailType;
        _tailType = now;
        if (now != 0 || was == 0) return;
        foreach (var size in TailSizes)
            if (LoadEdit.GetBase(Doc, size) != 0) LoadEdit.SetBase(Doc, size, 0);
    }

    /// <summary>A new entry, blank, GMP's own (<c>DbEntry.Blank</c>): it is added to the user's database when saved.</summary>
    public static UserEntryEdit New(string table) => new(table, DbEntry.Blank(table), isNew: true);

    /// <summary>A new entry has been given something beyond GMP's blank.</summary>
    public bool Touched => !DbEntry.FromLoad(Table, Doc).SequenceEqual(_before) || _extras.Any(x => _extrasBefore[x.Key] != x.Value) || _picturesChanged;

    /// <summary>The entry is not in the user's database yet.</summary>
    public bool IsNew { get; }

    /// <summary>The stored text of a column Ogive shows as it is (<see cref="EntryExtras"/>).</summary>
    public string Extra(string column) => _extras.TryGetValue(column, out var v) ? v : "";

    public void SetExtra(string column, string stored)
    {
        if (_extras.ContainsKey(column)) _extras[column] = stored;
    }

    public string Table { get; }
    /// <summary>The entry as it is in the user's database.</summary>
    public UserEntry Entry { get; }
    /// <summary>The scratch load the entry's values are edited in.</summary>
    public LoadDocument Doc { get; }

    public (string Maker, string Name, string Lot) Names => UserEntries.Names(Table, Doc);
    public string Key { get { var (maker, name, lot) = Names; return DbEntry.Key(Table, maker, name, lot); } }

    /// <summary>The Org. of a cartridge as it is in the edit, "" for a bullet or a powder.</summary>
    string Org => Table == "caliber" ? Extra("standard").Trim() : "";
    /// <summary>What no two of the user's entries may share: maker, name and lot, for a cartridge name and Org. (GMP's
    /// <c>DbEntry.RowKey</c>).</summary>
    public string RowKey { get { var (maker, name, lot) = Names; return DbEntry.RowKey(Table, Table == "caliber" ? Org : maker, name, lot); } }

    /// <summary>Something differs from the stored entry.</summary>
    public bool Dirty => IsNew || !DbEntry.FromLoad(Table, Doc).SequenceEqual(_before)
        || _extras.Any(x => _extrasBefore[x.Key] != x.Value) || _picturesChanged;

    /// <summary>The entry has the two pictures (a powder).</summary>
    public bool HasPictures => Table == "propellant";
    /// <summary>The picture of a tag (<see cref="PropellantPhoto.Picture"/> or <see cref="PropellantPhoto.Detail"/>) as
    /// it is now in the edit, as GMP shows it: the user's own, else GMP's by uuid; null when there is none.</summary>
    public byte[]? Picture(string tag, ReloadingDb? library) => HasPictures ? EntryPhotos.Data(_pictures, tag, library) : null;
    /// <summary>"own", "library" or "none" (<see cref="EntryPhotos.Source"/>).</summary>
    public string PictureSource(string tag) => EntryPhotos.Source(_pictures, tag);
    /// <summary>The uuid the picture of a tag has now in the edit ("" for none).</summary>
    public string PictureUuid(string tag) => _pictures.Get(PropellantPhoto.UuidVar(tag)).Trim();
    /// <summary>The nested picture's name as GMP keeps it, "" when it is not the user's own.</summary>
    public string PictureName(string tag) => _pictures.Child(tag)?.Get("name") ?? "";

    /// <summary>GMP's Set picture: a JPEG from a file becomes the picture, with the vars GMP writes.</summary>
    public void SetPicture(string tag, string fileName, byte[] jpeg) =>
        ChangePictures(PropellantPhoto.Set(_pictures, tag, fileName, jpeg, _clock(), UserDb.UserName));
    /// <summary>GMP's Select picture: one of GMP's own pictures, by its uuid.</summary>
    public void SelectPicture(string tag, string uuid) => ChangePictures(PropellantPhoto.Select(_pictures, tag, uuid));
    /// <summary>GMP's Delete picture.</summary>
    public void RemovePicture(string tag) => ChangePictures(PropellantPhoto.Delete(_pictures, tag));

    void ChangePictures(UserEntry changed)
    {
        _pictures = changed;
        _picturesChanged = !EntryPhotos.Tags.All(t => SamePicture(_pictures, Entry, t));
    }

    static bool SamePicture(UserEntry a, UserEntry b, string tag) =>
        a.Get(PropellantPhoto.UuidVar(tag)) == b.Get(PropellantPhoto.UuidVar(tag))
        && (a.Child(tag) is { } x ? b.Child(tag) is { } y && x.SameAs(y) : b.Child(tag) == null);

    /// <summary>How many bytes the entry's pictures add to (or take from) its table file when saved, to keep the file
    /// inside what GMP's reader takes (<see cref="EntryPhotos.FileBudget"/>).</summary>
    public long PictureGrowth => EntryPhotos.Tags.Sum(t => EntryPhotos.StoredSize(_pictures.Child(t)) - EntryPhotos.StoredSize(Entry.Child(t)));

    /// <summary>The entry with the edits, touching only the columns that changed. A column the entry lacked is added
    /// in the table's own column order (<c>DbEntry.Columns</c>), as GMP's Cartridge Designer writes it
    /// (<c>CaliberDesign.Entry</c>), whatever order the sheet shows it in; so the bytes are GMP's for the same edit.</summary>
    public UserEntry Result()
    {
        var changed = DbEntry.Merge(Entry, _before, DbEntry.FromLoad(Table, Doc));
        foreach (var (column, value) in _extras)
            if (_extrasBefore[column] != value) changed = changed.With(column, value);
        var entry = Entry;
        foreach (string name in changed.Names) if (Entry.Has(name)) entry = entry.With(name, changed.Get(name));
        if (DbEntry.Columns.TryGetValue(Table, out var columns))
            foreach (string c in columns) if (!entry.Has(c) && changed.Has(c)) entry = entry.With(c, changed.Get(c));
        foreach (string name in changed.Names) if (!entry.Has(name)) entry = entry.With(name, changed.Get(name));
        if (_picturesChanged)   // GMP's PropellantPhotosViewModel.Apply: both uuid columns and both nested pictures
            foreach (var tag in EntryPhotos.Tags)
                entry = entry.With(PropellantPhoto.UuidVar(tag), _pictures.Get(PropellantPhoto.UuidVar(tag))).WithChild(tag, _pictures.Child(tag));
        return entry;
    }

    /// <summary>Why the edits can't be saved as they are, or null: an entry needs a name, and two of the user's
    /// entries can't share maker, name and lot, two cartridges name and Org. (a pick or a save could not tell them apart).</summary>
    public string? Problem(UserDb user, ReloadingDb? library = null)
    {
        var (maker, name, lot) = Names;
        if (name.Trim().Length == 0) return Loc.T("Entry.GiveItAName");
        string key = RowKey;
        bool named = IsNew || key != DbEntry.RowKey(Table, Entry);
        if (named && user.Entries(Table).Any(e => DbEntry.RowKey(Table, e) == key))
            return Loc.T("Entry.Taken." + Table);
        // a new or renamed entry may not hide one of the library's, as in GMP's picker (EditUniqueAsync, for both)
        if (named && library != null && UserEntries.InLibrary(library, Table, maker, name, lot, Org)) return Loc.T("Entry.InLibrary." + Table);
        if (!EntryPhotos.Fits(user, Table, PictureGrowth)) return Loc.T("Entries.Pic.NoRoom");
        return null;
    }

    /// <summary>Writes the edits to the user's database (GMP stamps the change date). Throws what GMP throws when
    /// the entry is gone or the file can't be read or written (<see cref="UserEntries.IsFileError"/>).</summary>
    public UserEntry Save(UserDb user, ReloadingDb? library = null)
    {
        if (Problem(user, library) is { } problem) throw new ArgumentException(problem);
        if (!IsNew) return user.Update(Table, Entry, Result());
        var keys = library != null ? UserEntries.LibraryKeys(library, Table, Names.Name.Trim(), Org) : [];
        return user.Add(Table, Result(), keys);
    }

    static FieldDef Plain(string name, string label, string hint, double step, int decimals) =>
        new("projectile", name, label, null, "", hint) { Step = step, Decimals = decimals };

    static readonly FieldDef BulletStart = new("projectile", "gpressure", "Fields.StartPressure", Quantity.Pressure, "bar", "Fields.GasPressureAtWhichThis");
    static readonly FieldDef Bbto = new("projectile", "bbto", "Fields.BaseToOgive", Quantity.Length, "mm", "Fields.YourOwnBaseToOgive");
    static readonly FieldDef G1 = Plain("g1bc", "Fields.BcG1Caps", "Fields.BallisticCoefficientG1DragModel", 0.001, 4);
    static readonly FieldDef G7 = Plain("g7bc", "Fields.BcG7Caps", "Fields.BallisticCoefficientG7DragModel", 0.001, 4);

    /// <summary>The powder's reference temperature (GMP's <c>pt</c> column, the temperature its burn data holds at).</summary>
    static readonly FieldDef Reference = Fields.Temperature with { LabelKey = "Entries.Col.pt" };

    /// <summary>The numbers of an entry Ogive edits: the load inputs GMP's map fills from the table.</summary>
    public static IReadOnlyList<FieldDef> FieldsOf(string table) => table switch
    {
        "caliber" => [Fields.CaseVolume, Fields.CaseLength, Fields.Oal, Fields.MaxPressure, Fields.GrooveDiameter, Fields.BoreArea, Fields.Sebert],
        "projectile" => [Fields.BulletWeight, Fields.BulletDiameter, Fields.BulletLength, Bbto, Fields.TailType, Fields.TailLength,
            Fields.TailDiameterA, Fields.TailDiameterB, BulletStart, Fields.Friction, G1, G7],
        _ => [Fields.Ba, Fields.K, Fields.Qex, Fields.Eta, Fields.A0, Fields.A1, Fields.Z1, Fields.Z2, Fields.PressureExponent, Reference,
            Fields.SolidDensity, Fields.BulkDensity, Fields.ColdCoefficient, Fields.HotCoefficient],
    };
}
