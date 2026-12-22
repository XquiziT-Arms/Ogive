using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Canvas;

namespace Ogive.Features.Entries;

/// <summary>A line of the list: one of the user's entries.</summary>
public sealed partial class EntryRow(UserEntry entry, string title, string detail) : ObservableObject
{
    public UserEntry Entry { get; } = entry;
    public string Title { get; } = title;
    /// <summary>What a screen reader hears: the title, or "Untitled entry" for an entry with no names.</summary>
    public string Spoken => string.IsNullOrWhiteSpace(Title) ? Loc.T("Entries.Untitled") : Title;
    /// <summary>The lot and the date it was changed, in the language in use (set again when the language changes).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDetail))] string _detail = detail;
    public bool HasDetail => Detail.Length > 0;
    [ObservableProperty] bool _isSelected;
}

/// <summary>A kind of entry to show: cartridges, bullets or powders, with how many the user has.</summary>
public sealed partial class EntryKind(string table, string icon) : ObservableObject
{
    public string Table { get; } = table;
    public string Title => Loc.T("Kinds." + Table);
    public void Relocalize() => OnPropertyChanged(nameof(Title));
    public string Icon { get; } = icon;
    [ObservableProperty] bool _on;
    [ObservableProperty] string _count = "";
}

/// <summary>One more column of the entry being edited (<see cref="EntryExtra"/>): a drawing dimension, a note. The
/// text is shown in the user's units and stored in GMP's.</summary>
public sealed partial class EntryExtraViewModel : ObservableObject
{
    readonly UserEntryEdit _edit;
    readonly UnitSet _units;
    readonly Action _changed;

    public EntryExtraViewModel(EntryExtra extra, UserEntryEdit edit, UnitSet units, Action changed)
    {
        Extra = extra;
        _edit = edit;
        _units = units;
        _changed = changed;
        _raw = edit.Extra(extra.Column);
        _text = _shown = EntryExtras.Show(extra, _raw, units);
        Tip = EntryTips.Of(extra, units);
    }

    /// <summary>The box's hover tip: its name and what it holds (<see cref="EntryTips"/>).</summary>
    public string Tip { get; }

    /// <summary>The drawing link (GMP's <c>cippdf</c>): a button opens it in the browser.</summary>
    public bool IsLink => Extra.Column == "cippdf";
    /// <summary>The bullet's UBCS code: a button opens the chart.</summary>
    public bool IsChart => Extra.Column == "gUBCS";
    public bool HasButton => IsLink || IsChart;
    /// <summary>What the link opens (<see cref="EntryLink.Target"/>), or null.</summary>
    string? LinkTarget => IsLink ? EntryLink.Target(_edit.Extra("cippdf"), _edit.Extra("standard")) : null;
    public bool CanOpenLink => LinkTarget != null;
    /// <summary>The button works: the chart always, the link only for something it can open.</summary>
    public bool CanPress => !IsLink || CanOpenLink;
    /// <summary>Opens the link; false when the system could not.</summary>
    public Func<string, bool> Open { get; set; } = EntryLink.Open;
    public Action<string> Say { get; set; } = _ => { };
    public Action<EntryExtraViewModel>? OpenChart { get; set; }
    public string ButtonText => Loc.T(IsLink ? "Entries.Link.Open" : "Entries.Ubcs.Edit");
    public string ButtonTip => IsLink ? Loc.T(CanOpenLink ? "Entries.Link.OpenTip" : "Entries.Link.NotWeb") : Loc.T("Entries.Ubcs.EditTip");

    /// <summary>The link's button follows the standard's box too (a plain file name is looked for under it).</summary>
    public void RefreshLink()
    {
        if (!IsLink) return;
        OnPropertyChanged(nameof(CanOpenLink));
        OnPropertyChanged(nameof(CanPress));
        OnPropertyChanged(nameof(ButtonTip));
    }

    [RelayCommand]
    void Press()
    {
        if (IsChart) { OpenChart?.Invoke(this); return; }
        if (LinkTarget is not { } target) return;
        if (!Open(target)) Say(Loc.F("Entries.Link.OpenFailed", target));
    }

    /// <summary>The stored text the row started from and how it was shown: text put back as shown keeps the stored
    /// digits (an angle shown to two decimals is not cut to them), as GMP keeps a column's raw text.</summary>
    readonly string _raw, _shown;

    public EntryExtra Extra { get; }
    public string Label => Extra.Label;
    public string Unit => EntryExtras.UnitLabel(Extra, _units);
    public bool HasUnit => Unit.Length > 0;
    public bool Multiline => Extra.Multiline;
    public bool SingleLine => !Extra.Multiline;
    public string Section => Extra.Section;
    /// <summary>The heading above this row when it starts a section or a group, else empty.</summary>
    [ObservableProperty] string _heading = "";
    public bool HasHeading => Heading.Length > 0;
    partial void OnHeadingChanged(string value) => OnPropertyChanged(nameof(HasHeading));
    /// <summary>The text is not a number, so it is not stored.</summary>
    [ObservableProperty] bool _invalid;
    [ObservableProperty] string _text;

    partial void OnTextChanged(string value)
    {
        var stored = value == _shown ? _raw : EntryExtras.Store(Extra, value, _units);
        Invalid = stored == null;
        if (stored != null) _edit.SetExtra(Extra.Column, stored);
        if (IsLink) { OnPropertyChanged(nameof(CanOpenLink)); OnPropertyChanged(nameof(CanPress)); OnPropertyChanged(nameof(ButtonTip)); }
        _changed();
    }
}

/// <summary>One of a powder's two pictures in the sheet (GMP's Picture and Detail picture tabs): what it shows, where it
/// comes from, and the buttons that set, choose, remove and open it.</summary>
public sealed partial class EntryPictureViewModel : ObservableObject
{
    readonly EntriesViewModel _owner;

    public EntryPictureViewModel(string tag, EntriesViewModel owner)
    {
        Tag = tag;
        _owner = owner;
    }

    /// <summary>GMP's nested tag: <c>image</c> or <c>imagedetail</c>.</summary>
    public string Tag { get; }
    public string Title => Loc.T(Tag == Grt.Core.PropellantPhoto.Detail ? "Entries.Pic.Detail" : "Entries.Pic.Picture");
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPicture))] byte[]? _data;
    public bool HasPicture => Data != null;
    [ObservableProperty] string _caption = "";
    /// <summary>The picture can be removed: the entry names one (even one the library lacks).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanRemoveNow))] bool _canRemove;
    /// <summary>No picture file is being read: until it is, the pictures can't be set, chosen or removed.</summary>
    public bool Idle => !_owner.ReadingPicture;
    public bool CanRemoveNow => CanRemove && Idle;
    internal void ReadingChanged()
    {
        OnPropertyChanged(nameof(Idle));
        OnPropertyChanged(nameof(CanRemoveNow));
    }

    [RelayCommand] Task Set() => _owner.SetPictureAsync(this);
    [RelayCommand] void Choose() => _owner.ChoosePicture(this);
    [RelayCommand] void Remove() => _owner.RemovePicture(this);
    [RelayCommand] void Show() => _owner.ShowPicture(this);
}

/// <summary>A picture of GMP's library in the chooser: its uuid and name. The list shows the name without its file
/// extension; the filter matches either.</summary>
public sealed record PictureChoice(string Uuid, string Name)
{
    public string Shown { get; } = System.IO.Path.GetFileNameWithoutExtension(Name) is { Length: > 0 } bare ? bare : Name;
    /// <summary>A list row with no name of its own is read by its ToString(): the name, never a record dump (0.11, A1).</summary>
    public override string ToString() => Shown;
}

/// <summary>Your entries: the user's own cartridges, bullets and powders, browsed, edited and deleted away from any
/// load. The entries are GMP's user database, read and written by GMP's code; an edit goes through
/// <see cref="UserEntryEdit"/>, so only the columns that changed are written. Leaving an entry with unsaved changes
/// asks first (<see cref="Ask"/>); deleting always asks.</summary>
public sealed partial class EntriesViewModel : ObservableObject
{
    UserDb? _user;
    ReloadingDb? _library;
    /// <summary>The database the sheet checks names against and takes pictures from (tests).</summary>
    internal ReloadingDb? Library => _library;
    UnitSet _units = UnitSet.Metric;
    LoadSession? _session;
    UserEntryEdit? _edit;
    bool _reading;

    /// <summary>The language changed. With the sheet open, what it built in the old language is built again: the list's
    /// dates, and the extra rows, whose dates and numbers are shown and read in the language's form (a date left in
    /// the old form and retyped would otherwise be read the new way, day and month swapped). Typed text that is not
    /// stored yet (not a number) stays in its box.</summary>
    public void Relocalize()
    {
        foreach (var k in Kinds) k.Relocalize();
        if (IsOpen)
        {
            KindLabel = Loc.T("Kinds.One." + Table).ToUpper(Loc.Culture);
            foreach (var r in Rows) r.Detail = Detail(r.Entry);
            ShowSeveralText();
            if (_edit != null && !_edit.IsNew) Stamp = Detail(_edit.Entry);
            if (HasFilters && Read(Table) is { } listed) LoadFilters(listed, 0);
            if (!HasRows && !HasFileProblem) EmptyText = NoneText(Read(Table)?.Count ?? 0);
            if (LinkOpen) LinkPrompt = Loc.F("Entries.Filter.LinkAsk", Rows.Count.ToString(Loc.Culture));
            if (HasLinkProblem) LinkProblem = Loc.T("Entries.Filter.LinkBad");
            if (HasFileProblem) FileProblem = Loc.F("Entries.FileProblem." + Table, _user?.PathOf(Table));
            if (_edit != null)
            {
                var typed = Extras.Where(x => x.Invalid).ToDictionary(x => x.Extra.Column, x => x.Text);
                BuildExtras();
                foreach (var x in Extras) if (typed.TryGetValue(x.Extra.Column, out var t)) x.Text = t;
                if (_chartFor != null) _chartFor = Extras.FirstOrDefault(x => x.Extra.Column == _chartFor.Extra.Column);
                RefreshPictures();
                Check();
            }
        }
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(string.Empty));
    }

    public EntriesViewModel()
    {
        Kinds = [new("caliber", "cartridge"), new("projectile", "bullet"), new("propellant", "powder")];
        _filters = new()
        {
            ["caliber"] = [new("standard", FilterChanged), new("ciptype", FilterChanged), new("ciporigin", FilterChanged)],
            // 13.15: bullets by maker, then caliber, then weight, each narrowing the next; powders by maker
            ["projectile"] =
            [
                new("mname", () => FilterChanged(1), "Entries.Filter.Maker"),
                new("caliber", () => FilterChanged(2), "Entries.Filter.Caliber", CaliberKey, CaliberText, GrtLoad.Val),
                new("gmass", () => FilterChanged(3), "Entries.Filter.Weight", WeightKey, WeightText, GrtLoad.Val),
            ],
            ["propellant"] = [new("mname", FilterChanged, "Entries.Filter.Maker")],
        };
    }

    public IReadOnlyList<EntryKind> Kinds { get; }
    public ObservableCollection<EntryRow> Rows { get; } = [];
    public ObservableCollection<FieldViewModel> Fields { get; } = [];
    /// <summary>A powder's two pictures (empty for a cartridge or a bullet).</summary>
    public ObservableCollection<EntryPictureViewModel> Pictures { get; } = [];
    [ObservableProperty] bool _hasPictures;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPictureProblem))] string _pictureProblem = "";
    public bool HasPictureProblem => PictureProblem.Length > 0;
    /// <summary>The other columns of the entry: details, drawing dimensions, notes.</summary>
    public ObservableCollection<EntryExtraViewModel> Extras { get; } = [];
    [ObservableProperty] bool _hasExtras;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsStored)), NotifyPropertyChangedFor(nameof(SaveText))] bool _isNew;
    /// <summary>The entry is in the database (it can be deleted or copied).</summary>
    public bool IsStored => !IsNew;

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _table = "caliber";
    [ObservableProperty] string _query = "";
    [ObservableProperty] bool _hasRows;
    [ObservableProperty] string _emptyText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoneSelected))] bool _hasSelection;
    [ObservableProperty] bool _hasMaker;
    [ObservableProperty] string _maker = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSave))] string _name = "";
    [ObservableProperty] string _lot = "";
    [ObservableProperty] string _kindLabel = "";
    [ObservableProperty] string _stamp = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSave))] bool _dirty;
    /// <summary>A picture file is being read and decoded (<see cref="SetPictureAsync"/>): saving waits for it.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSave))] bool _readingPicture;
    /// <summary>Nothing to save, a picture still being read, or a reason it can't be saved (a new
    /// entry with no name yet, a name that is taken): the button waits, as GMP's editor does (<c>CanSave</c>).</summary>
    public bool CanSave => Dirty && !ReadingPicture && !HasProblem && Name.Trim().Length > 0;
    partial void OnReadingPictureChanged(bool value) { foreach (var p in Pictures) p.ReadingChanged(); }
    [ObservableProperty] string _problem = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanSave))] bool _hasProblem;
    [ObservableProperty] string _fileProblem = "";
    [ObservableProperty] bool _hasFileProblem;
    public bool NoneSelected => !HasSelection && !HasSeveral;
    public string MakerTip => EntryTips.Of(Table, "maker");
    public string NameTip => EntryTips.Of(Table, "name");
    public string LotTip => EntryTips.Of(Table, "lot");
    partial void OnTableChanged(string value)
    {
        OnPropertyChanged(nameof(MakerTip));
        OnPropertyChanged(nameof(NameTip));
        OnPropertyChanged(nameof(LotTip));
        OnPropertyChanged(nameof(Filters));
        OnPropertyChanged(nameof(HasFilters));
        OnPropertyChanged(nameof(HasRememberFilters));
        OnPropertyChanged(nameof(IsCartridges));
    }
    /// <summary>The label of the save button: a new entry is added, an old one changed.</summary>
    public string SaveText => Loc.T(IsNew ? "Entry.AddToYourDatabase" : "Entries.SaveChanges");

    /// <summary>Where the entries come from ("Your entries are in the GMP folder beside Ogive"), and the folder itself.</summary>
    [ObservableProperty] string _sourceText = "";
    [ObservableProperty] string _sourceFolder = "";
    /// <summary>A remembered choice that could not be used, said plainly.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSourceSkipped))] string _sourceSkipped = "";
    public bool HasSourceSkipped => SourceSkipped.Length > 0;
    /// <summary>Asks for a picture file (the host's file dialog); null when cancelled.</summary>
    public Func<Task<string?>> PickPicture { get; set; } = () => Task.FromResult<string?>(null);
    /// <summary>Reads and decodes a picture file (off the screen's thread); tests stand in for it.</summary>
    internal Func<string, (byte[]? Jpeg, string Name, string? Error)> ReadPicture { get; set; } = EntryPhotos.Read;
    /// <summary>Opens a file or web address with the system; false when it could not.</summary>
    public Func<string, bool> OpenTarget { get; set; } = EntryLink.Open;
    /// <summary>"Choose database…": the shell asks for a folder and swaps the user's database.</summary>
    public Func<Task> ChooseDatabase { get; set; } = () => Task.CompletedTask;

    [RelayCommand]
    async Task ChooseDatabaseNow() => await ChooseDatabase();

    /// <summary>Asks a yes/no question (title, text, the word for yes, the word for no); true for yes.</summary>
    public Func<string, string, string, string, Task<bool>> Ask { get; set; } = (_, _, _, _) => Task.FromResult(true);
    public Action<string> Say { get; set; } = _ => { };
    /// <summary>A problem with the user's database, shown until it is closed (the shell's notice), with
    /// the system's text as its details; never only in a message that fades.</summary>
    public Action<string, Exception?> Fail { get; set; } = (t, _) => { };
    /// <summary>The user's database changed: whoever shows its entries reads them again.</summary>
    public Action Changed { get; set; } = () => { };

    /// <summary>A click on an input's unit switches that field's unit alone (the shell keeps it, as on the canvas).</summary>
    public Action<FieldDef>? SwitchUnit { get; set; }

    /// <summary>The units changed (a field's own unit, a row or the all-switch): the editor's inputs show in
    /// them. The extra rows keep the units the entry was opened with; the next entry shows them in the new ones.</summary>
    public void SetUnits(UnitSet units)
    {
        _units = units;
        foreach (var f in Fields) f.SetUnits(units);
    }

    public void Open(UserDb user, UnitSet units, string? table = null, ReloadingDb? library = null)
    {
        _user = user;
        _library = library;
        _units = units;
        Query = "";
        ClosePicker();
        CloseChart();
        CloseLink();
        // 13.18: as the user left them in this run (or the last, with Remember my settings); All without a store
        foreach (var f in _filters.Values.SelectMany(f => f)) f.Restore();
        IsOpen = true;
        Show(table ?? Table, null);
    }

    /// <summary>Shows a table's entries, with the entry of this key (GMP's <c>RowKey</c>) selected (or the first).</summary>
    void Show(string table, string? key)
    {
        Table = table;
        foreach (var k in Kinds)
        {
            k.On = k.Table == table;
            k.Count = Read(k.Table) is { } all ? all.Count.ToString(Loc.Culture) : "";
        }
        KindLabel = Loc.T("Kinds.One." + table).ToUpper(Loc.Culture);
        if (HasFilters && Read(table) is { } held)
        {
            // what was just saved or copied is shown, whatever was left out
            var shown = key == null ? null : held.FirstOrDefault(e => DbEntry.RowKey(table, e) == key);
            LoadFilters(held, 0, shown);
        }
        Fill(key);
    }

    IReadOnlyList<UserEntry>? Read(string table)
    {
        try { return _user?.Entries(table) ?? []; }
        catch (Exception e) when (UserEntries.IsFileError(e)) { return null; }
    }

    void Fill(string? key)
    {
        var all = Read(Table);
        HasFileProblem = all == null;
        FileProblem = all == null ? Loc.F("Entries.FileProblem." + Table, _user?.PathOf(Table)) : "";
        string q = Query.Trim();
        Rows.Clear();
        foreach (var e in (all ?? []).OrderBy(Title, StringComparer.OrdinalIgnoreCase))
        {
            if (HasFilters && !Filters.All(f => f.Accepts(e))) continue;
            string title = Title(e), detail = Detail(e);
            if (q.Length > 0 && !q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => $"{title} {detail}".Contains(w, StringComparison.OrdinalIgnoreCase))) continue;
            Rows.Add(new(e, title, detail));
        }
        HasRows = Rows.Count > 0;
        EmptyText = all == null ? "" : NoneText(all.Count);
        OnPropertyChanged(nameof(ListedText));
        Edit(Rows.FirstOrDefault(r => key != null && DbEntry.RowKey(Table, r.Entry) == key) ?? Rows.FirstOrDefault());
    }

    string Title(UserEntry e) => Table == "caliber" ? e.Get("cipname")
        : string.Join(" ", new[] { e.Get("mname"), e.Get("pname") }.Where(x => !string.IsNullOrWhiteSpace(x)));

    string Detail(UserEntry e) => string.Join("  ·  ", new[] { e.Get(Table == "caliber" ? "standard" : "lotid").Trim(), Changed_(e) }.Where(x => x.Length > 0));

    static string Changed_(UserEntry e) => e.Get("mdate").Trim() is { Length: > 0 } d ? Loc.F("Entries.Changed0", EntryDates.Show(d, Loc.Culture)) : e.Get("cdate").Trim() is { Length: > 0 } c ? Loc.F("Entries.Added0", EntryDates.Show(c, Loc.Culture)) : "";

    /// <summary>Puts an entry into the editor (null: none).</summary>
    void Edit(EntryRow? row)
    {
        foreach (var r in Rows) r.IsSelected = r == row;
        _anchor = _lead = row;
        HasSeveral = false;
        _session?.Dispose();
        _session = null;
        _edit = null;
        Fields.Clear();
        Extras.Clear();
        Pictures.Clear();
        HasPictures = false;
        PictureProblem = "";
        HasExtras = false;
        IsNew = false;
        HasSelection = row != null;
        Dirty = false;
        Problem = "";
        HasProblem = false;
        if (row == null) return;
        Begin(new UserEntryEdit(Table, row.Entry));
        Stamp = Detail(row.Entry);
    }

    /// <summary>Puts an entry (a stored one, or a new draft) into the editor.</summary>
    void Begin(UserEntryEdit edit)
    {
        _edit = edit;
        IsNew = edit.IsNew;
        HasSelection = true;
        _session = new LoadSession(_edit.Doc, live: false);
        _session.InputsChanged += (_, _) => Reread();
        foreach (var def in UserEntryEdit.FieldsOf(Table))
        {
            var f = new FieldViewModel(def, _session, _units) { Refused = t => Say(t), SwitchUnitTo = SwitchUnit };
            f.Refresh();
            Fields.Add(f);
        }
        _reading = true;
        (Maker, Name, Lot) = _edit.Names;
        _reading = false;
        HasMaker = Table != "caliber";
        BuildExtras();
        if (_edit.HasPictures)
        {
            foreach (var tag in EntryPhotos.Tags) Pictures.Add(new(tag, this));
            RefreshPictures();
        }
        HasPictures = Pictures.Count > 0;
        Check();
    }

    /// <summary>The extra rows of the entry in the editor, in the language in use.</summary>
    void BuildExtras()
    {
        Extras.Clear();
        if (_edit == null) { HasExtras = false; return; }
        string section = "", group = "";
        foreach (var x in EntryExtras.Of(Table))
        {
            var vm = new EntryExtraViewModel(x, _edit, _units, Check) { OpenChart = OpenChart, Say = t => Say(t), Open = t => OpenTarget(t) };
            if (x.Section != section || x.Group != group)
            {
                var parts = new List<string>();
                if (x.Section != section && x.Section is "cartridge" or "chamber") parts.Add(x.SectionTitle);
                if (x.Group.Length > 0) parts.Add(x.GroupTitle);
                vm.Heading = string.Join("  ·  ", parts);
                section = x.Section;
                group = x.Group;
            }
            Extras.Add(vm);
        }
        HasExtras = Extras.Count > 0;
    }

    void RefreshPictures()
    {
        if (_edit == null) return;
        foreach (var p in Pictures)
        {
            p.Data = _edit.Picture(p.Tag, _library);
            string source = _edit.PictureSource(p.Tag);
            p.CanRemove = source != "none";
            p.Caption = source switch
            {
                "own" => Loc.F("Entries.Pic.Own", _edit.PictureName(p.Tag)),
                "library" => Loc.T(p.Data == null ? "Entries.Pic.Missing" : "Entries.Pic.FromLibrary"),
                _ => Loc.T("Entries.Pic.None"),
            };
        }
    }

    /// <summary>Set picture: a picture file becomes this picture, as GMP's JPEG. The file is read and decoded off the
    /// screen's thread; meanwhile the picture says so and Save, Set, Choose and Remove wait (<see cref="ReadingPicture"/>).
    /// If the sheet has moved to another entry (or closed) by then, the result is dropped.</summary>
    public async Task SetPictureAsync(EntryPictureViewModel p)
    {
        var edit = _edit;
        if (edit == null || SubOpen || ReadingPicture || await PickPicture() is not { } path || !ReferenceEquals(edit, _edit) || !IsOpen || ReadingPicture) return;
        (byte[]? Jpeg, string Name, string? Error) read;
        ReadingPicture = true;
        PictureProblem = "";
        p.Caption = Loc.T("Entries.Pic.Reading");
        try { var reader = ReadPicture; read = await Task.Run(() => reader(path)); }
        catch (Exception) { read = (null, Path.GetFileName(path), "Entries.Pic.Unreadable"); }   // whatever the decoder threw: said, not lost
        finally { ReadingPicture = false; }
        if (!ReferenceEquals(edit, _edit) || !IsOpen) return;   // a late result never writes into another entry
        if (SubOpen) { RefreshPictures(); return; }
        var (jpeg, name, error) = read;
        if (jpeg == null) { RefreshPictures(); PictureProblem = Loc.F(error ?? "Entries.Pic.NotAPicture", name); return; }
        PictureProblem = "";
        edit.SetPicture(p.Tag, name, jpeg);
        PicturesChanged();
    }

    /// <summary>Remove picture (GMP's Delete picture).</summary>
    public void RemovePicture(EntryPictureViewModel p)
    {
        if (_edit == null || SubOpen || ReadingPicture) return;
        PictureProblem = "";
        _edit.RemovePicture(p.Tag);
        PicturesChanged();
    }

    void PicturesChanged()
    {
        RefreshPictures();
        Check();
    }

    /// <summary>Opens the picture in the system's viewer, as GMP does (a temporary .jpg).</summary>
    public void ShowPicture(EntryPictureViewModel p)
    {
        if (p.Data is not { } data || SubOpen) return;
        string path;
        try { path = EntryLink.WriteTemp(EntryLink.PictureName(_edit?.PictureName(p.Tag) ?? "", Maker.Trim(), Name.Trim(), p.Tag), data); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Fail(Loc.F("Entries.Link.PictureOpenFailed0", Trouble.Reason(e)), e); return; }   // A notice that reads
        if (!OpenTarget(path)) Say(Loc.F("Entries.Link.OpenFailed", path));
    }

    // ---- the chooser of GMP's own pictures

    EntryPictureViewModel? _choosing;
    readonly List<PictureChoice> _allChoices = [];
    public ObservableCollection<PictureChoice> Choices { get; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SubOpen)), NotifyPropertyChangedFor(nameof(MainEnabled))] bool _pickerOpen;
    [ObservableProperty] string _pickerQuery = "";
    [ObservableProperty] PictureChoice? _chosen;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoChosenData))] byte[]? _chosenData;
    /// <summary>The preview is empty: it says to pick a picture.</summary>
    public bool NoChosenData => ChosenData == null && HasLibraryPictures;
    [ObservableProperty] string _pickerTitle = "";
    [ObservableProperty] string _pickerEmpty = "";

    /// <summary>The library has pictures to choose from.</summary>
    public bool HasLibraryPictures => _library != null && _library.Images().Count > 0;

    /// <summary>Choose from the library (GMP's Select picture).</summary>
    public void ChoosePicture(EntryPictureViewModel p)
    {
        if (_edit == null || _library == null || SubOpen || ReadingPicture) return;
        _choosing = p;
        _allChoices.Clear();
        _allChoices.AddRange(_library.Images().Select(i => new PictureChoice(i.Uuid, i.Name)));
        PickerTitle = Loc.F("Entries.Pic.ChooseTitle", p.Title);
        PickerEmpty = Loc.T("Entries.Pic.LibraryEmpty");
        PickerQuery = "";
        FillChoices();
        Chosen = Choices.FirstOrDefault(c => c.Uuid == _edit.PictureUuid(p.Tag));   // the picture as edited, not as stored
        OnPropertyChanged(nameof(HasLibraryPictures));
        OnPropertyChanged(nameof(NoChosenData));
        PickerOpen = true;
    }

    void FillChoices()
    {
        string q = PickerQuery.Trim();
        Choices.Clear();
        foreach (var c in _allChoices)
            if (q.Length == 0 || q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => c.Name.Contains(w, StringComparison.OrdinalIgnoreCase))) Choices.Add(c);
    }

    partial void OnPickerQueryChanged(string value) { if (PickerOpen) FillChoices(); }
    partial void OnChosenChanged(PictureChoice? value) => ChosenData = value == null ? null : _library?.Image(value.Uuid);

    [RelayCommand]
    void UseChosen()
    {
        if (_edit == null || _choosing == null || Chosen == null) return;
        _edit.SelectPicture(_choosing.Tag, Chosen.Uuid);
        PictureProblem = "";
        ClosePicker();
        PicturesChanged();
    }

    [RelayCommand]
    void ClosePicker()
    {
        PickerOpen = false;
        _choosing = null;
        Chosen = null;
        Choices.Clear();
        _allChoices.Clear();
    }

    // ---- the UBCS chart

    EntryExtraViewModel? _chartFor;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SubOpen)), NotifyPropertyChangedFor(nameof(MainEnabled))] UbcsChartViewModel? _chart;

    /// <summary>Something is open on top of the entry (the chooser, the chart or the link for all listed): the entry behind it is not to be touched.</summary>
    public bool SubOpen => PickerOpen || LinkOpen || Chart != null;
    public bool MainEnabled => !SubOpen;
    public bool ChartOpen => Chart != null;
    partial void OnChartChanged(UbcsChartViewModel? value) => OnPropertyChanged(nameof(ChartOpen));

    void OpenChart(EntryExtraViewModel box)
    {
        if (_edit == null || SubOpen) return;
        _chartFor = box;
        string name = string.Join(" ", new[] { Maker, Name }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()));
        Chart = new UbcsChartViewModel(name, _edit.Extra("gUBCS"));
    }

    /// <summary>OK on the chart: the code goes into the box only when a box was changed (GMP's rule).</summary>
    [RelayCommand]
    void ApplyChart()
    {
        if (Chart is { Changed: true } chart && _chartFor != null) _chartFor.Text = chart.Code;
        CloseChart();
    }

    [RelayCommand]
    void CloseChart()
    {
        Chart = null;
        _chartFor = null;
    }

    void Reread()
    {
        foreach (var f in Fields) f.Refresh();
        Check();
    }

    void Check()
    {
        if (_edit == null || _user == null) return;
        foreach (var x in Extras) x.RefreshLink();
        Dirty = _edit.Dirty;
        string? problem = null;
        if (Extras.Any(x => x.Invalid)) problem = Loc.T("Entries.NotANumber");
        else if (Dirty)
            try { problem = _edit.Problem(_user, _library); }
            catch (Exception e) when (UserEntries.IsFileError(e)) { Trouble.Log("Your entries", e); problem = Loc.F("Entries.YourDatabaseCantBeRead", Trouble.Reason(e)); }
        Problem = problem ?? "";
        HasProblem = problem != null;
    }

    partial void OnMakerChanged(string value) => Rename("mname", value);
    partial void OnNameChanged(string value) => Rename(DbEntry.NameInput(Table)!, value);
    partial void OnLotChanged(string value) => Rename("lotid", value);

    void Rename(string input, string value)
    {
        if (_reading || _edit == null || (Table == "caliber" && input != "CaliberName")) return;
        if ((_edit.Doc.Get(Table, input) ?? "") == value.Trim()) return;
        _edit.Doc.Set(Table, input, value.Trim());
        // A name typed, cleared or taken shows at once, and the button follows it; a fresh new entry
        // keeps its quiet start (New clears the problem) until something is typed
        Check();
    }

    partial void OnQueryChanged(string value)
    {
        if (!IsOpen || Dirty) return;   // an edit in hand stays put; the list is filtered once it is saved or dropped
        Fill(_edit?.RowKey);
    }

    /// <summary>True when leaving would lose typed edits: what <see cref="MayLeaveAsync"/> and quitting ask about. A new
    /// entry nothing was typed into is not.</summary>
    public bool HasEditsToLose => Dirty && _edit != null && !(_edit.IsNew && !_edit.Touched);

    /// <summary>True when there is nothing unsaved, or the user agreed to drop it. A new entry that was not touched
    /// is dropped without asking.</summary>
    public async Task<bool> MayLeaveAsync()
    {
        if (!HasEditsToLose || _edit == null) return true;
        string what = _edit.IsNew ? _edit.Names.Name.Trim() : Title(_edit.Entry).Trim();
        return await Ask(Loc.F("Entries.DiscardYourChangesTo0", what.Length > 0 ? what : Loc.T("Entries.TheNewEntry")), Loc.T("Entries.TheChangesYouMadeTo"), Loc.T("Shell.Discard"), Loc.T("Entries.KeepEditing"));
    }

    [RelayCommand]
    public async Task Select(EntryRow? row)
    {
        if (SubOpen || row == null || row.IsSelected && !HasSeveral || !await MayLeaveAsync()) return;
        if (Rows.Contains(row)) Edit(row);
    }

    [RelayCommand]
    public async Task ShowKind(EntryKind? kind)
    {
        if (SubOpen || kind == null || kind.Table == Table || !await MayLeaveAsync()) return;
        Query = "";
        Show(kind.Table, null);
    }

    /// <summary>A blank entry of the table being shown, to fill in and save (GMP's New).</summary>
    [RelayCommand]
    public async Task New()
    {
        if (SubOpen || _user == null || !await MayLeaveAsync()) return;
        foreach (var r in Rows) r.IsSelected = false;
        _anchor = _lead = null;
        HasSeveral = false;
        _session?.Dispose();
        _session = null;
        Fields.Clear();
        Extras.Clear();
        Pictures.Clear();
        HasPictures = false;
        PictureProblem = "";
        Stamp = "";
        Begin(UserEntryEdit.New(Table));
        Problem = "";
        HasProblem = false;
    }

    /// <summary>A copy of the selected entry under a free name, "… Copy1" (GMP's Copy).</summary>
    [RelayCommand]
    public async Task Duplicate()
    {
        if (SubOpen || _edit == null || _user == null || _edit.IsNew || !await MayLeaveAsync()) return;
        if (UserEntries.DuplicateProblem(_user, Table, _edit.Entry) is { } problem) { Say(problem); return; }   // the copy's pictures would not fit
        try
        {
            var copy = UserEntries.Duplicate(_user, Table, _edit.Entry);
            Say(Loc.F("Entries.Copied0", Title(copy).Trim()));
            Show(Table, DbEntry.RowKey(Table, copy));
            Changed();
        }
        catch (Exception e) when (UserEntries.IsFileError(e)) { Fail(Loc.F("Shell.CouldntSaveToYourDatabase", Trouble.Reason(e)), e); }
    }

    [RelayCommand]
    public void Revert()
    {
        if (_edit == null || SubOpen) return;
        if (_edit.IsNew) { Show(Table, null); return; }
        string key = DbEntry.RowKey(Table, _edit.Entry);
        Edit(Rows.FirstOrDefault(r => DbEntry.RowKey(Table, r.Entry) == key));
    }

    [RelayCommand]
    public void Save()
    {
        if (SubOpen || _edit == null || _user == null || !Dirty || ReadingPicture) return;
        if (!CanSave) { Check(); return; }   // Says why (no name yet, a name that is taken)
        try
        {
            var stored = _edit.Save(_user, _library);
            Say(Loc.F("Entries.Saved0InYourDatabase", Title(stored).Trim()));
            Show(Table, DbEntry.RowKey(Table, stored));
            Changed();
        }
        catch (ArgumentException e) { Problem = e.Message; HasProblem = true; }
        catch (UserEntryGoneException)
        {
            Say(Loc.T("Entries.ThatEntryIsNoLonger"));
            Show(Table, null);
            Changed();
        }
        catch (Exception e) when (UserEntries.IsFileError(e)) { Fail(Loc.F("Shell.CouldntSaveToYourDatabase", Trouble.Reason(e)), e); }
    }

    [RelayCommand]
    public async Task Delete()
    {
        if (SubOpen || _edit == null || _user == null || _edit.IsNew) return;
        var entry = _edit.Entry;
        string title = Title(entry).Trim();
        if (!await Ask(Loc.F("Entries.Delete0FromYourDatabase", title),
                Loc.T("Entries.DeleteNote." + Table),
                Loc.T("Entries.Delete"), Loc.T("Shell.KeepIt"))) return;
        try
        {
            Say(_user.Delete(Table, entry) ? Loc.F("Entries.Deleted0FromYourDatabase", title) : Loc.T("Shell.ThatEntryIsNoLonger"));
        }
        catch (Exception e) when (UserEntries.IsFileError(e)) { Fail(Loc.F("Shell.CouldntChangeYourDatabase0", Trouble.Reason(e)), e); return; }
        Show(Table, null);
        Changed();
    }

    /// <summary>Closes the view, asking first when an edit is unsaved.</summary>
    [RelayCommand]
    public async Task Close()
    {
        if (PickerOpen) { ClosePicker(); return; }   // Esc and the scrim close what is on top first
        if (Chart != null) { CloseChart(); return; }
        if (LinkOpen) { CloseLink(); return; }
        if (!IsOpen || !await MayLeaveAsync()) return;
        IsOpen = false;
        Edit(null);
    }
}
