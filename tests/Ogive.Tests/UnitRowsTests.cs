using Grt.Core;
using Ogive.Core;
using Ogive.Core.Portable;
using Ogive.Core.Profiles;
using Ogive.Core.Store;
using Ogive.Features.Shell;
using U = Grt.Core.UnitCatalog;

namespace Ogive.Tests;

/// <summary>Each unit its own switch (Ogive's first public feature request): the Units panel's rows, the top bar's
/// all-switch, and that a person who never chose sees exactly what they saw before. Display only.</summary>
public class UnitRowsTests
{
    static string Load(int i) => GmpLoads.Path_(GmpLoads.Examples[i]);
    static readonly string[] Others = UnitRows.All.Select(r => r.Id).Where(r => r != UnitRows.Capacity).ToArray();

    static readonly Quantity[] AllQuantities = Enum.GetValues<Quantity>();
    static readonly (string Key, Quantity Q)[] Keyed =
        [("casevol", Quantity.Volume), ("Vb", Quantity.Volume), ("pt", Quantity.Temperature), ("mc", Quantity.Mass), ("xe", Quantity.Length)];

    static void SameUnits(UnitSet expected, UnitSet actual)
    {
        foreach (var q in AllQuantities) Assert.Equal(expected[q], actual[q]);
        foreach (var (key, q) in Keyed) Assert.Equal(expected[key, q], actual[key, q]);
        Assert.Equal(UnitRows.RangeImperial(expected), UnitRows.RangeImperial(actual));
    }

    // ── old prefs: today's units

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void No_rows_chosen_gives_GMPs_own_set(bool imperial)
    {
        var set = UnitRows.Build(imperial, new Dictionary<string, bool>());
        Assert.Same(imperial ? UnitSet.Imperial : UnitSet.Metric, set);
        Assert.Same(set, UnitRows.Build(imperial, null));
        Assert.Same(set, Format.Units(imperial));
    }

    [Fact]
    public void A_prefs_file_from_before_the_rows_loads_to_the_same_units()
    {
        foreach (bool imperial in new[] { true, false })
        {
            string file = Path.Combine(TestHome.NewFolder("oldprefs"), "prefs.json");
            File.WriteAllText(file, "{ \"Theme\": \"dark\", \"Imperial\": " + (imperial ? "true" : "false") + " }");
            var prefs = Prefs.Load(file);
            Assert.Equal(PrefsProblem.None, prefs.Problem);
            Assert.Empty(prefs.UnitChoices);
            using var shell = new ShellViewModel(prefs, ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")),
                TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
            TestHome.Scope();
            Assert.Same(imperial ? UnitSet.Imperial : UnitSet.Metric, shell.Units);
            Assert.Equal(imperial, shell.AllImperial);
            Assert.Equal(!imperial, shell.AllMetric);
        }
    }

    [Fact]
    public void Metric_today_keeps_grains_of_water_for_the_case_and_cm3_for_a_designed_chamber()
    {
        var metric = UnitRows.Build(false, null);
        Assert.Equal(U.GrainH2O, metric["casevol", Quantity.Volume]);
        Assert.Equal(U.GrainH2O, metric["Vb", Quantity.Volume]);
        Assert.Equal(U.CubicCentimetre, metric[Quantity.Volume]);
        Assert.True(UnitRows.Shows(metric, UnitRows.Capacity));
        Assert.True(UnitRows.Shows(UnitRows.Build(true, null), UnitRows.Capacity));
    }

    // ── each row changes only its own displays

    static readonly Dictionary<string, Quantity[]> RowQuantities = new()
    {
        [UnitRows.Length] = [Quantity.Length, Quantity.Area],
        [UnitRows.Weight] = [Quantity.Mass],
        [UnitRows.Density] = [Quantity.Density],   // Pc and Pcd have their own row
        [UnitRows.Velocity] = [Quantity.Velocity],
        [UnitRows.Pressure] = [Quantity.Pressure],
        [UnitRows.Energy] = [Quantity.Energy],
        [UnitRows.Temperature] = [Quantity.Temperature],
        [UnitRows.GunWeight] = [Quantity.GunMass],
        [UnitRows.Recoil] = [Quantity.Impulse, Quantity.Force],
        [UnitRows.Capacity] = [],
        [UnitRows.Range] = [],
    };

    public static TheoryData<string, bool> EveryRow()
    {
        var data = new TheoryData<string, bool>();
        foreach (var r in UnitRows.All) { data.Add(r.Id, true); data.Add(r.Id, false); }
        return data;
    }

    [Theory]
    [MemberData(nameof(EveryRow))]
    public void One_row_switched_changes_only_its_own_units(string row, bool imperial)
    {
        var all = UnitRows.Build(imperial, null);
        bool flipped = !UnitRows.Of(row, imperial, null);
        var set = UnitRows.Build(imperial, new Dictionary<string, bool> { [row] = flipped });
        var other = UnitRows.Build(!imperial, null);
        foreach (var r in UnitRows.All)
            Assert.Equal(r.Id == row ? flipped : UnitRows.Of(r.Id, imperial, null), UnitRows.Shows(set, r.Id));
        var mine = RowQuantities[row];
        foreach (var q in AllQuantities)
        {
            if (q == Quantity.Volume) continue;   // follows the length and capacity rows together, below
            Assert.Equal(mine.Contains(q) ? other[q] : all[q], set[q]);
        }
        if (row != UnitRows.Length && row != UnitRows.Capacity) Assert.Equal(all[Quantity.Volume], set[Quantity.Volume]);
        if (row != UnitRows.Capacity) Assert.Equal(U.GrainH2O, set["casevol", Quantity.Volume]);
        if (row != UnitRows.Temperature) Assert.Equal(all["pt", Quantity.Temperature], set["pt", Quantity.Temperature]);
    }

    [Fact]
    public void A_field_label_changes_only_for_its_own_row()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        shell.Imperial = true;
        FieldDef[] defs = [Fields.BarrelLength, Fields.Charge, Fields.BulletWeight, Fields.MaxPressure, Fields.Temperature, Fields.CaseVolume, Fields.RifleWeight];
        string Label(FieldDef d) => shell.Canvas.Groups.SelectMany(g => g.Fields).Concat(shell.Canvas.MoreGroups.SelectMany(g => g.Fields))
            .First(f => f.Def == d).UnitLabel;
        var before = defs.ToDictionary(d => d, Label);
        Assert.Equal("gr", before[Fields.Charge]);
        Assert.Equal("gr H₂O", before[Fields.CaseVolume]);

        shell.SetUnitRow(UnitRows.Weight, false);
        foreach (var d in defs)
            Assert.Equal(d == Fields.Charge || d == Fields.BulletWeight ? "g" : before[d], Label(d));

        shell.SetUnitRow(UnitRows.Capacity, false);
        Assert.Equal("cm³", Label(Fields.CaseVolume));
        Assert.Equal(before[Fields.BarrelLength], Label(Fields.BarrelLength));

        shell.SetUnitRow(UnitRows.Pressure, false);
        Assert.Equal("bar", Label(Fields.MaxPressure));
        Assert.Equal(before[Fields.Temperature], Label(Fields.Temperature));
    }

    [Fact]
    public void Switching_a_row_changes_no_value()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        double charge = shell.Session!.GetBase(Fields.Charge), barrel = shell.Session.GetBase(Fields.BarrelLength);
        foreach (var r in UnitRows.All) shell.SetUnitRow(r.Id, !shell.UnitRowImperial(r.Id));
        shell.SetAllUnits(true);
        Assert.Equal(charge, shell.Session!.GetBase(Fields.Charge));
        Assert.Equal(barrel, shell.Session.GetBase(Fields.BarrelLength));
    }

    // ── the case capacity

    [Fact]
    public void Capacity_is_grains_of_water_by_default_and_the_all_buttons_leave_it()
    {
        using var shell = TestHome.Shell();
        shell.SetAllUnits(false);
        Assert.True(shell.UnitRowImperial(UnitRows.Capacity));
        Assert.Equal(U.GrainH2O, shell.Units["casevol", Quantity.Volume]);

        shell.SetUnitRow(UnitRows.Capacity, false);
        Assert.Equal(U.CubicCentimetre, shell.Units["casevol", Quantity.Volume]);
        Assert.Equal(U.CubicCentimetre, shell.Units[Quantity.Volume]);
        Assert.True(shell.AllMetric);                  // the capacity does not count for the top bar
        shell.SetAllUnits(true);
        Assert.True(shell.AllImperial);
        Assert.False(shell.UnitRowImperial(UnitRows.Capacity));   // kept through Imperial
        Assert.Equal(U.CubicCentimetre, shell.Units["casevol", Quantity.Volume]);
        Assert.Equal(U.CubicCentimetre, shell.Units[Quantity.Volume]);
        shell.SetAllUnits(false);
        Assert.False(shell.UnitRowImperial(UnitRows.Capacity));   // and back through Metric
        shell.SetUnitRow(UnitRows.Capacity, true);
        Assert.Empty(shell.Prefs.UnitChoices);
        Assert.Same(UnitSet.Metric, shell.Units);
    }

    // ── the all-buttons

    [Fact]
    public void The_all_buttons_set_every_row_and_light_only_when_every_row_agrees()
    {
        using var shell = TestHome.Shell();
        shell.SetAllUnits(true);
        Assert.True(shell.AllImperial);
        Assert.False(shell.AllMetric);

        shell.SetUnitRow(UnitRows.Velocity, false);
        Assert.False(shell.AllImperial);
        Assert.False(shell.AllMetric);
        Assert.True(shell.Imperial);                       // the all-switch itself stays
        Assert.Equal(U.MetrePerSecond, shell.Units[Quantity.Velocity]);
        Assert.Equal(U.Inch, shell.Units[Quantity.Length]);

        shell.SetAllUnits(true);                           // already Imperial: clears the row
        Assert.True(shell.AllImperial);
        Assert.Empty(shell.Prefs.UnitChoices);
        Assert.Same(UnitSet.Imperial, shell.Units);

        shell.SetUnitRow(UnitRows.Velocity, false);
        shell.SetAllUnits(false);
        Assert.True(shell.AllMetric);
        Assert.Empty(shell.Prefs.UnitChoices);
        Assert.Same(UnitSet.Metric, shell.Units);
    }

    [Fact]
    public void Every_row_switched_one_by_one_turns_the_all_switch()
    {
        using var shell = TestHome.Shell();
        shell.SetAllUnits(true);
        foreach (var r in Others) shell.SetUnitRow(r, false);
        Assert.False(shell.Imperial);
        Assert.True(shell.AllMetric);
        Assert.Empty(shell.Prefs.UnitChoices);
        Assert.Same(UnitSet.Metric, shell.Units);
    }

    [Fact]
    public void A_row_change_tells_the_open_screens()
    {
        using var shell = TestHome.Shell();
        shell.SetAllUnits(true);
        var heard = new List<string?>();
        shell.PropertyChanged += (_, e) => heard.Add(e.PropertyName);
        var line = shell.UnitRowChoices.First(c => c.Id == UnitRows.Pressure);
        var lineHeard = new List<string?>();
        line.PropertyChanged += (_, e) => lineHeard.Add(e.PropertyName);
        line.UseMetricCommand.Execute(null);
        Assert.Contains(nameof(ShellViewModel.Units), heard);
        Assert.Contains(nameof(ShellViewModel.AllImperial), heard);
        Assert.NotEmpty(lineHeard);
        Assert.True(line.IsMetric);
        Assert.Equal(U.Bar, shell.Units[Quantity.Pressure]);
    }

    // ── range row against length row

    [Fact]
    public void The_range_row_follows_length_until_set_on_its_own()
    {
        var imperial = UnitRows.Build(true, null);
        Assert.True(RangeDays.Imperial(imperial));
        Assert.Equal(RangeDays.InHg, RangeDays.PressureUnit(imperial));

        // metric lengths, range left alone: range follows length (today's metric)
        var mmOnly = UnitRows.Build(true, new Dictionary<string, bool> { [UnitRows.Length] = false });
        Assert.Equal(U.Millimetre, mmOnly[Quantity.Length]);
        Assert.True(RangeDays.Imperial(mmOnly));           // the range row is still imperial on its own
        Assert.Equal(RangeDays.Mph, RangeDays.WindUnit(mmOnly));

        // range metric, lengths in inches
        var rangeMetric = UnitRows.Build(true, new Dictionary<string, bool> { [UnitRows.Range] = false });
        Assert.Equal(U.Inch, rangeMetric[Quantity.Length]);
        Assert.False(RangeDays.Imperial(rangeMetric));
        Assert.Equal(RangeDays.HectoPascal, RangeDays.PressureUnit(rangeMetric));
        Assert.Equal(RangeDays.Mps, RangeDays.WindUnit(rangeMetric));
        Assert.True(UnitRows.LengthImperial(rangeMetric));

        // range weather temperature is the temperature row, not the range row
        Assert.Equal(U.Fahrenheit, RangeDays.TemperatureUnit(rangeMetric));
        var cel = UnitRows.Build(true, new Dictionary<string, bool> { [UnitRows.Temperature] = false });
        Assert.Equal(U.Celsius, RangeDays.TemperatureUnit(cel));
        Assert.True(RangeDays.Imperial(cel));
    }

    [Fact]
    public void A_shot_group_shows_its_size_by_the_length_row_and_its_distance_by_the_range_row()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Load(0)));
        var doc = shell.Session!.Doc;
        Assert.Equal(CardExtras.ShotGroup(doc, true), CardExtras.ShotGroup(doc, UnitRows.Build(true, null)));
        Assert.Equal(CardExtras.ShotGroup(doc, false), CardExtras.ShotGroup(doc, UnitRows.Build(false, null)));
    }

    // ── prefs: saved, cleaned, carried

    [Fact]
    public void Rows_are_saved_and_read_back_and_unknown_rows_are_dropped()
    {
        string file = Path.Combine(TestHome.NewFolder("rows"), "prefs.json");
        var prefs = new Prefs { Imperial = true, UnitChoices = new() { [UnitRows.Pressure] = false, [UnitRows.Capacity] = false } };
        prefs.Save(file);
        var back = Prefs.Load(file);
        Assert.True(back.Imperial);
        Assert.Equal(2, back.UnitChoices.Count);
        Assert.False(back.UnitChoices[UnitRows.Pressure]);
        Assert.False(back.UnitChoices[UnitRows.Capacity]);

        File.WriteAllText(file, "{ \"Imperial\": false, \"UnitChoices\": { \"weight\": true, \"warp\": true } }");
        var odd = Prefs.Load(file);
        Assert.False(odd.Imperial);
        Assert.Single(odd.UnitChoices);
        Assert.True(odd.UnitChoices[UnitRows.Weight]);

        File.WriteAllText(file, "{ \"Imperial\": false, \"UnitChoices\": null }");
        Assert.Empty(Prefs.Load(file).UnitChoices);
    }

    [Fact]
    public void Rows_travel_with_the_move_file_and_into_a_new_profile()
    {
        Assert.Contains(nameof(Prefs.UnitChoices), MoveFile.TravellingSettings);
        var from = new Prefs { Imperial = false, UnitChoices = new() { [UnitRows.Velocity] = true } };
        var copy = ProfileService.StartPrefs(from);
        Assert.False(copy.Imperial);
        Assert.True(copy.UnitChoices[UnitRows.Velocity]);
        Assert.NotSame(from.UnitChoices, copy.UnitChoices);
    }

    [Fact]
    public void Every_row_has_its_name_in_every_language()
    {
        foreach (var r in UnitRows.All) Assert.NotEqual(r.NameKey, Loc.T(r.NameKey));
        Assert.NotEqual("Units.Button", Loc.T("Units.Button"));
        Assert.NotEqual("Units.Note", Loc.T("Units.Note"));
    }
}
