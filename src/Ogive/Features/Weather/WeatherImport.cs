using CommunityToolkit.Mvvm.ComponentModel;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Conditions;

namespace Ogive.Features.Weather;

/// <summary>A column of the CSV file to take a value from (-1: not in the file).</summary>
public sealed record ColumnChoice(int Index, string Title)
{
    public override string ToString() => Title;
}

/// <summary>A unit the meter wrote a value in.</summary>
public sealed record UnitChoice(UnitDef Unit, string Title)
{
    public override string ToString() => Title;
}

/// <summary>How the file writes its dates.</summary>
public sealed record OrderChoice(DateOrder Order, string Title)
{
    public override string ToString() => Title;
}

/// <summary>A weather meter's CSV file read and waiting to be mapped: which column holds the time, the date and
/// each value, in which unit; the counts update as the user maps. The file's text is data only: nothing in it is run, a
/// cell that is not a number is skipped (<see cref="WeatherCsv.Apply"/>), and the column names are shown as plain text.</summary>
public sealed partial class WeatherImport : ObservableObject
{
    readonly CsvTable _table;
    bool _quiet;

    public WeatherImport(CsvTable table, string name, CsvMapping guess)
    {
        _table = table;
        _name = name.Length > WeatherLogs.MaxName ? name[..WeatherLogs.MaxName] : name;
        Columns = [new ColumnChoice(-1, Loc.T("Weather.NotInFile")), .. table.Columns.Select((c, i) => new ColumnChoice(i, c.Trim().Length > 0 ? c : Loc.F("Weather.ColumnN", i + 1)))];
        TemperatureUnits = WeatherCsv.TemperatureUnits.Select(u => new UnitChoice(u, Format.Label(u))).ToList();
        PressureUnits = WeatherCsv.PressureUnits.Select(u => new UnitChoice(u, Format.Label(u))).ToList();
        WindUnits = WeatherCsv.WindUnits.Select(u => new UnitChoice(u, Format.Label(u))).ToList();
        Orders = [new(DateOrder.MonthDayYear, Loc.T("Weather.MonthDayYear")), new(DateOrder.DayMonthYear, Loc.T("Weather.DayMonthYear"))];
        _quiet = true;
        try
        {
            TimeColumn = Col(guess.TimeColumn); DateColumn = Col(guess.DateColumn);
            AirColumn = Col(guess.AirColumn); PressureColumn = Col(guess.PressureColumn); HumidityColumn = Col(guess.HumidityColumn);
            WindColumn = Col(guess.WindColumn); DirectionColumn = Col(guess.DirectionColumn); AmmoColumn = Col(guess.AmmoColumn);
            AirUnit = Unit(TemperatureUnits, guess.AirUnit); AmmoUnit = Unit(TemperatureUnits, guess.AmmoUnit);
            PressureUnit = Unit(PressureUnits, guess.PressureUnit); WindUnit = Unit(WindUnits, guess.WindUnit);
            Order = Orders.First(o => o.Order == guess.Order);
            foreach (var k in PressureKinds) k.On = k.Value == guess.PressureKind;
            LineText = guess.LineOfFireDeg is { } l ? Format.Number(l, 0) : "";
        }
        finally { _quiet = false; }
        Update();
    }

    ColumnChoice Col(int i) => Columns.FirstOrDefault(c => c.Index == i) ?? Columns[0];
    static UnitChoice Unit(IReadOnlyList<UnitChoice> list, UnitDef u) => list.FirstOrDefault(c => c.Unit == u) ?? list[0];

    public IReadOnlyList<ColumnChoice> Columns { get; }
    public IReadOnlyList<UnitChoice> TemperatureUnits { get; }
    public IReadOnlyList<UnitChoice> PressureUnits { get; }
    public IReadOnlyList<UnitChoice> WindUnits { get; }
    public IReadOnlyList<OrderChoice> Orders { get; }
    public IReadOnlyList<RangeChoice> PressureKinds { get; } =
        [new(RangeDay.Station, "RangeDay.Station"), new(RangeDay.SeaLevel, "RangeDay.SeaLevel")];

    [ObservableProperty] string _name;
    [ObservableProperty] ColumnChoice? _timeColumn;
    [ObservableProperty] ColumnChoice? _dateColumn;
    [ObservableProperty] ColumnChoice? _airColumn;
    [ObservableProperty] ColumnChoice? _pressureColumn;
    [ObservableProperty] ColumnChoice? _humidityColumn;
    [ObservableProperty] ColumnChoice? _windColumn;
    [ObservableProperty] ColumnChoice? _directionColumn;
    [ObservableProperty] ColumnChoice? _ammoColumn;
    [ObservableProperty] UnitChoice? _airUnit;
    [ObservableProperty] UnitChoice? _ammoUnit;
    [ObservableProperty] UnitChoice? _pressureUnit;
    [ObservableProperty] UnitChoice? _windUnit;
    [ObservableProperty] OrderChoice? _order;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LineBad))] string _lineText = "";

    // what the mapping gives
    [ObservableProperty] string _rowsText = "";
    [ObservableProperty] string _readingsText = "";
    [ObservableProperty] string _skippedText = "";
    [ObservableProperty] string _droppedText = "";
    [ObservableProperty] string _note = "";
    [ObservableProperty] bool _canImport;

    public bool HasNote => Note.Length > 0;
    partial void OnNoteChanged(string value) => OnPropertyChanged(nameof(HasNote));
    public bool LineBad => LineText.Trim().Length > 0 && Line == null;
    double? Line => Format.TryParseShown(LineText, Loc.Culture, out double v) && double.IsFinite(v) && v >= 0 && v <= 360 ? v : null;

    /// <summary>The mapping as chosen.</summary>
    public CsvMapping Mapping => new()
    {
        TimeColumn = TimeColumn?.Index ?? -1, DateColumn = DateColumn?.Index ?? -1, Order = Order?.Order ?? DateOrder.MonthDayYear,
        AirColumn = AirColumn?.Index ?? -1, AirUnit = AirUnit?.Unit ?? UnitCatalog.Celsius,
        PressureColumn = PressureColumn?.Index ?? -1, PressureUnit = PressureUnit?.Unit ?? RangeDays.HectoPascal,
        PressureKind = PressureKinds.FirstOrDefault(k => k.On)?.Value ?? RangeDay.Station,
        HumidityColumn = HumidityColumn?.Index ?? -1,
        WindColumn = WindColumn?.Index ?? -1, WindUnit = WindUnit?.Unit ?? RangeDays.Mps,
        DirectionColumn = DirectionColumn?.Index ?? -1, LineOfFireDeg = Line,
        AmmoColumn = AmmoColumn?.Index ?? -1, AmmoUnit = AmmoUnit?.Unit ?? UnitCatalog.Celsius,
    };

    /// <summary>The readings the mapping gives now.</summary>
    public CsvImport Result { get; private set; } = new([], 0, 0, 0, false);

    public void ChoosePressureKind(RangeChoice c)
    {
        foreach (var k in PressureKinds) k.On = k == c;
        Update();
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_quiet || e.PropertyName is not { } n) return;
        if (n.EndsWith("Column", StringComparison.Ordinal) || n is nameof(AirUnit) or nameof(AmmoUnit) or nameof(PressureUnit) or nameof(WindUnit)
            or nameof(Order) or nameof(LineText))
            Update();
    }

    void Update()
    {
        var m = Mapping;
        Result = WeatherCsv.Apply(_table, m);
        RowsText = Loc.F("Weather.RowsCount", Format.Number(Result.Rows, 0));
        ReadingsText = Loc.F("Weather.ReadingsCount", Format.Number(Result.Readings.Count, 0));
        SkippedText = Loc.F("Weather.SkippedCount", Format.Number(Result.Skipped, 0));
        DroppedText = Loc.F("Weather.DroppedCount", Format.Number(Result.Dropped, 0));
        var notes = new List<string>();
        if (m.TimeColumn < 0) notes.Add(Loc.T("Weather.PickTime"));
        else if (!m.HasValue) notes.Add(Loc.T("Weather.PickValue"));
        if (Result.DirectionsLeftOut) notes.Add(Loc.T("Weather.DirectionNeedsLine"));
        if (_table.Truncated) notes.Add(Loc.F("Weather.Truncated", Format.Number(WeatherCsv.MaxRows, 0)));
        if (Result.Readings.Count > WeatherLogs.MaxPerLog) notes.Add(Loc.F("Weather.Thinned", Format.Number(WeatherLogs.MaxPerLog, 0)));
        Note = string.Join(" ", notes);
        CanImport = Result.Readings.Count > 0 && m.HasValue;
    }

    public void Relocalize()
    {
        foreach (var k in PressureKinds) k.Relocalize();
        Update();
    }
}
