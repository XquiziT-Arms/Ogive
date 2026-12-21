using System.Text.Json;
using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Suppressor;
using Xunit;

namespace Ogive.Tests;

/// <summary>The suppressor log. The statistics against reference cases worked by hand (Welch's
/// interval with its fractional degrees of freedom, the one-sample interval, the first shot against the rest), the
/// velocity and point-of-impact change from tagged strings and groups, the side file (tidy, tags, the rounds a tag adds,
/// reminders), the sheet, and its place in the shell. GMP has no suppressor model: nothing here goes into a prediction.</summary>
public sealed class Round72SuppressorTests
{
    const double Gr = 0.00006479891;
    static readonly DateOnly Day = new(2026, 12, 6);

    // ── statistics: reference cases ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Welch_on_one_to_six_against_eleven_to_sixteen_is_minus_ten_with_ten_degrees_of_freedom()
    {
        // means 3.5 and 13.5, each variance 3.5: SE = sqrt(3.5/6 + 3.5/6) = 1.0801, df = 10 exactly,
        // t(0.95; 10) = 1.812461, half-width 1.957682
        var s = SuppressorStats.Welch([1, 2, 3, 4, 5, 6], [11, 12, 13, 14, 15, 16]);
        Assert.Equal(6, s.NOn);
        Assert.Equal(6, s.NOff);
        Assert.Equal(-10, s.Diff!.Value, 12);
        Assert.Equal(Math.Sqrt(7.0 / 6), s.Se!.Value, 12);
        Assert.Equal(10, s.Df!.Value, 9);
        Assert.Equal(-10 - 1.957682, s.Low!.Value, 4);
        Assert.Equal(-10 + 1.957682, s.High!.Value, 4);
        Assert.False(s.Few);
        Assert.True(s.ClearOfZero);
    }

    [Fact]
    public void Welch_with_unequal_counts_and_spreads_takes_the_fractional_degrees_of_freedom()
    {
        // on {2, 4, 9}: mean 5, variance 13; off {1, 2, 3, 6}: mean 3, variance 14/3.
        // a = 13/3, b = 14/12; SE = sqrt(a + b) = 2.345208; df = (a + b)^2 / (a^2/2 + b^2/3) = 3.073377;
        // t(0.95; 3.073377) = 2.330633, half-width 5.465819
        var s = SuppressorStats.Welch([2, 4, 9], [1, 2, 3, 6]);
        Assert.Equal(2, s.Diff!.Value, 12);
        Assert.Equal(2.345208, s.Se!.Value, 5);
        Assert.Equal(3.073377, s.Df!.Value, 5);
        Assert.Equal(2 - 5.465819, s.Low!.Value, 3);
        Assert.Equal(2 + 5.465819, s.High!.Value, 3);
        Assert.True(s.Few);           // fewer than 5 on a side
        Assert.False(s.ClearOfZero);  // the interval crosses zero
    }

    [Fact]
    public void Welch_gives_no_number_under_two_shots_a_side_and_no_spread_gives_a_zero_width_interval()
    {
        var one = SuppressorStats.Welch([800], [790, 795]);
        Assert.False(one.HasNumber);
        Assert.Null(one.Low);
        Assert.True(one.Few);
        Assert.Equal((1, 2), (one.NOn, one.NOff));
        var flat = SuppressorStats.Welch([800, 800], [790, 790, 790]);
        Assert.Equal(10, flat.Diff!.Value, 12);
        Assert.Equal(0, flat.Se!.Value, 12);
        Assert.Equal(3, flat.Df!.Value, 12);
        Assert.Equal(10, flat.Low!.Value, 12);
        Assert.Equal(10, flat.High!.Value, 12);
        Assert.False(SuppressorStats.Welch([], []).HasNumber);
    }

    [Fact]
    public void The_mean_of_logged_first_rounds_has_a_one_sample_interval()
    {
        // {0.5, -0.2, 0.9, 0.1}: mean 0.325, SE = 0.239357, t(0.95; 3) = 2.353363, half-width 0.563293
        var m = SuppressorStats.Mean([0.5, -0.2, 0.9, 0.1]);
        Assert.Equal(4, m.N);
        Assert.Equal(0.325, m.Mean!.Value, 12);
        Assert.Equal(0.239357, m.Se!.Value, 5);
        Assert.Equal(0.325 - 0.563293, m.Low!.Value, 4);
        Assert.Equal(0.325 + 0.563293, m.High!.Value, 4);
        Assert.True(m.Few);
        var single = SuppressorStats.Mean([1.5]);
        Assert.Equal(1.5, single.Mean!.Value, 12);
        Assert.Null(single.Se);
        Assert.Null(single.Low);
        Assert.Equal(MeanShift.None.N, SuppressorStats.Mean([]).N);
    }

    [Fact]
    public void The_first_shot_is_taken_against_the_mean_of_the_rest_and_needs_three_shots()
    {
        Assert.Equal(812 - 800.5, SuppressorStats.FirstShot([812, 800, 801])!.Value, 12);
        Assert.Null(SuppressorStats.FirstShot([812, 800]));
        Assert.Null(SuppressorStats.FirstShot([]));
    }

    // ── from the load: strings and groups ──────────────────────────────────────────────────────────────────────────

    static (long Id, int C) String(LoadDocument doc, long sheet, double grains, params double[] ms)
    {
        int c = Measurements.AddCharge(doc, sheet);
        if (grains > 0) Assert.True(Measurements.SetChargeMass(doc, sheet, c, grains * Gr));
        Assert.True(Measurements.AddShots(doc, sheet, c, ms.Select(v => (v, (double?)null)).ToList()));
        return (sheet, c);
    }

    [Fact]
    public void Strings_at_the_same_charge_are_pooled_by_tag_and_a_string_with_no_mass_is_counted_out()
    {
        using var s = LoadSession.New();
        long a = Measurements.NewSheet(s.Doc, "Day 1"), b = Measurements.NewSheet(s.Doc, "Day 2");
        String(s.Doc, a, 41, 1, 2, 3);
        String(s.Doc, b, 41, 4, 5, 6);
        String(s.Doc, a, 41.0000000001, 11, 12, 13);     // the same mass, within MeasuredSpread.SameMassKg
        String(s.Doc, b, 41, 14, 15, 16);
        String(s.Doc, b, 0, 700, 701, 702);               // no mass
        String(s.Doc, b, 42, 900, 901, 902);              // tagged with another can: not counted
        var strings = SuppressorStats.Strings(s.Doc);
        Assert.Equal(6, strings.Count);
        Assert.All(strings, x => Assert.Equal(3, x.Fired));
        // tag each string by its first velocity: 1 and 4 on the can, 11 and 14 off, 700 (no mass) on, 900 another can
        string TagOf(CanString x) => x.Velocities[0] switch { 1 or 4 or 700 => "can", 11 or 14 => "off", _ => "other" };
        var tagged = strings.Select(x => (x, TagOf(x))).ToList();
        var (rows, noMass) = SuppressorStats.Velocity(tagged, "can");
        Assert.Equal(1, noMass);
        var row = Assert.Single(rows);
        Assert.Equal(41 * Gr, row.MassKg, 9);
        // the same numbers as the reference case: on {1..6}, off {11..16}
        Assert.Equal(-10, row.Shift.Diff!.Value, 9);
        Assert.Equal(10, row.Shift.Df!.Value, 6);
    }

    [Fact]
    public void An_excluded_shot_is_left_out_of_the_strings_velocities()
    {
        using var s = LoadSession.New();
        long a = Measurements.NewSheet(s.Doc, "Day 1");
        var (_, c) = String(s.Doc, a, 41, 830, 800, 801, 802);
        Assert.True(Measurements.SetShotExcluded(s.Doc, a, c, 0, true));
        var one = Assert.Single(SuppressorStats.Strings(s.Doc));
        Assert.Equal([800.0, 801, 802], one.Velocities);
        Assert.Equal(800 - 801.5, SuppressorStats.FirstShot(one.Velocities)!.Value, 9);
    }

    static ShotGroupSheet Hits(string title, double distM, (double Right, double Up)? poaMm, params (double Right, double Up)[] mm)
    {
        var sheet = ShotGroups.NewSheet(title, "G", distM);
        var g = sheet.Groups[0];
        if (poaMm is { } p) g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, p.Right, p.Up)! with { PointOfAim = true }] };
        foreach (var (r, u) in mm) g = g with { Points = [.. g.Points, ShotGroups.FromMm(sheet, g, r, u)!] };
        return sheet with { Groups = [g] };
    }

    [Fact]
    public void Group_hits_are_read_in_MIL_from_the_point_of_aim_and_on_minus_off_is_taken_up_and_right()
    {
        using var s = LoadSession.New();
        // at 100 m one MIL is 100 mm; the point of aim 20 mm right and 10 mm up of the picture centre
        ShotGroups.Add(s.Doc, Hits("On", 100, (20, 10), (20, 60), (30, 70), (10, 50), (20, 80), (20, 40)));
        ShotGroups.Add(s.Doc, Hits("Off", 100, null, (0, 0), (10, 10), (-10, -10), (0, 20), (0, -20)));
        ShotGroups.Add(s.Doc, Hits("No distance", 0, null, (0, 0), (1, 1)));
        var groups = SuppressorStats.Groups(s.Doc);
        Assert.Equal(3, groups.Count);
        Assert.True(groups[0].FromPoa);
        Assert.False(groups[1].FromPoa);
        Assert.False(groups[2].Scaled);
        Assert.Equal(0.0, groups[0].HitsMil[0].Right, 4);
        Assert.Equal(0.5, groups[0].HitsMil[0].Up, 4);
        var poi = SuppressorStats.Poi([(groups[0], "can"), (groups[1], "off"), (groups[2], "can")], "can");
        Assert.Equal(1, poi.Unscaled);
        Assert.Equal(5, poi.Up.NOn);
        Assert.Equal(5, poi.Up.NOff);
        // on up: {0.5, 0.6, 0.4, 0.7, 0.3}, mean 0.5; off up: {0, 0.1, -0.1, 0.2, -0.2}, mean 0
        Assert.Equal(0.5, poi.Up.Diff!.Value, 6);
        Assert.Equal(0.0, poi.Right.Diff!.Value, 6);
        Assert.True(poi.Up.ClearOfZero);
        Assert.False(poi.Right.ClearOfZero);
        // the first hit against the rest: up 0.5 − mean(0.6, 0.4, 0.7, 0.3) = 0
        var first = SuppressorStats.FirstHit(groups[0])!.Value;
        Assert.Equal(0, first.Up, 6);
        Assert.Equal(0 - 0.0, first.Right, 6);
        Assert.Null(SuppressorStats.FirstHit(groups[2]));
    }

    // ── the side file ──────────────────────────────────────────────────────────────────────────────────────────────

    static LoadLink Link(string path = "/loads/a.grtload") => LoadLinks.Of(path, new LoadIdentity("6.5 Test", "B", "P", Path.GetFileNameWithoutExtension(path)));

    [Fact]
    public void A_tag_adds_the_strings_shots_to_the_can_and_a_new_tag_or_none_takes_them_away()
    {
        var f = new SuppressorFile { Schema = Suppressors.Schema };
        f.Cans.Add(new Can { Id = "a", Name = "A" });
        f.Cans.Add(new Can { Id = "b", Name = "B" });
        var link = Link();
        Suppressors.Tag(f, link, "S", 0, 1, 41 * Gr, "a", 10, "2026-12-01", _ => false);
        Assert.Equal("a", Suppressors.TagOf(f, link, "S", 0, 1, 41 * Gr));
        Assert.Equal(10, Suppressors.Rounds(f.Cans[0]));
        Suppressors.Tag(f, link, "S", 0, 1, 41 * Gr, "b", 10, "2026-12-02", _ => false);
        Assert.Equal(0, Suppressors.Rounds(f.Cans[0]));
        Assert.Equal(10, Suppressors.Rounds(f.Cans[1]));
        Suppressors.Tag(f, link, "S", 0, 1, 41 * Gr, Suppressors.Off, 10, "2026-12-02", _ => false);
        Assert.Equal(0, Suppressors.Rounds(f.Cans[1]));
        Assert.Equal(Suppressors.Off, Suppressors.TagOf(f, link, "S", 0, 1, 41 * Gr));
        Suppressors.Tag(f, link, "S", 0, 1, 41 * Gr, "", 10, "2026-12-02", _ => false);
        Assert.Equal("", Suppressors.TagOf(f, link, "S", 0, 1, 41 * Gr));
        Assert.Empty(f.Loads);
        // a can that is not there is not tagged
        Suppressors.Tag(f, link, "S", 0, 1, 41 * Gr, "gone", 10, "2026-12-02", _ => false);
        Assert.Empty(f.Loads);
        // groups add no rounds; deleting a can takes its tags
        Suppressors.TagGroup(f, link, "G", 0, 0, "a", _ => false);
        Assert.Equal("a", Suppressors.GroupTagOf(f, link, "G", 0, 0));
        Assert.Equal(0, Suppressors.Rounds(f.Cans[0]));
        Suppressors.Delete(f, "a");
        Assert.Empty(f.Loads);
        Assert.Single(f.Cans);
    }

    [Fact]
    public void The_reminder_counts_rounds_since_the_last_cleaning_and_says_due_without_stopping_anything()
    {
        var can = new Can { Id = "a", RemindRounds = 100 };
        Assert.False(Suppressors.CleaningDue(can));
        can.Events.Add(new CanEvent { Id = "1", Kind = CanEvent.Fired, Date = "2026-11-01", Rounds = 80 });
        can.Events.Add(new CanEvent { Id = "2", Kind = CanEvent.Cleaned, Date = "2026-11-10" });
        can.Events.Add(new CanEvent { Id = "3", Kind = CanEvent.Fired, Date = "2026-11-10", Rounds = 30 });   // same day, after the cleaning
        can.Events.Add(new CanEvent { Id = "4", Kind = CanEvent.Fired, Date = "2026-11-20", Rounds = 60 });
        Assert.Equal(170, Suppressors.Rounds(can));
        Assert.Equal(90, Suppressors.RoundsSinceCleaned(can));
        Assert.False(Suppressors.CleaningDue(can));
        can.Events.Add(new CanEvent { Id = "5", Kind = CanEvent.Fired, Date = "2026-11-21", Rounds = 10 });
        Assert.True(Suppressors.CleaningDue(can));
        Assert.Equal("2026-11-10", Suppressors.LastCleaned(can));
        Assert.Equal("5", Suppressors.Log(can)[0].Id);   // newest first
        can.RemindRounds = null;
        Assert.False(Suppressors.CleaningDue(can));
    }

    [Fact]
    public void Tidy_holds_values_in_range_and_the_file_round_trips_through_the_store()
    {
        var store = new SideStore(TestHome.NewFolder("suppressors-store"));
        File.WriteAllText(store.PathOf(Suppressors.Name), """
            {"schema":1,"cans":[
              {"id":"a","name":"A","lengthM":-1,"weightKg":1e9,"remindRounds":0,"events":[{"id":"e","kind":"rounds","rounds":-5},{"id":"e","kind":"first","velocityMs":9999,"upMil":0.4},null]},
              {"id":"a","name":"dup id"},
              null
            ],"loads":[
              {"load":{"path":"/x.grtload"},"strings":[{"sheet":"S","charge":1,"massKg":0.0026,"can":"gone"},{"sheet":"S","charge":2,"massKg":0.0026,"can":"off"},{"sheet":"S","charge":-1,"massKg":0.0026,"can":"off"}],"groups":[{"sheet":"G","group":0,"can":"a"}]},
              {"load":{"path":""},"strings":[{"can":"off"}]}
            ]}
            """);
        var book = Suppressors.Open(store);
        var f = book.Data;
        Assert.Equal(2, f.Cans.Count);
        Assert.NotEqual(f.Cans[0].Id, f.Cans[1].Id);
        var a = f.Cans[0];
        Assert.Null(a.LengthM);
        Assert.Null(a.WeightKg);
        Assert.Null(a.RemindRounds);
        Assert.Equal(2, a.Events.Count);
        Assert.NotEqual(a.Events[0].Id, a.Events[1].Id);
        Assert.Equal(0, a.Events[0].Rounds);
        Assert.Null(a.Events[1].VelocityMs);
        Assert.Equal(0.4, a.Events[1].UpMil);
        var l = Assert.Single(f.Loads);
        Assert.Equal(2, Assert.Single(l.Strings).Charge);
        Assert.Single(l.Groups);
        // what it writes reads back the same
        Assert.True(book.Change(x => x.Cans[0].Name = "A2", out _));
        var back = store.Read(Suppressors.Kind);
        Assert.Equal(SideProblem.None, back.Problem);
        Assert.Equal("A2", back.Data.Cans[0].Name);
        Assert.Equal(JsonSerializer.Serialize(book.Data, SideStore.Json), JsonSerializer.Serialize(back.Data, SideStore.Json));
    }

    // ── the sheet ──────────────────────────────────────────────────────────────────────────────────────────────────

    sealed class Sheet
    {
        public readonly SuppressorViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("suppressor-sheet"));
        public readonly List<string> Said = [], Problems = [];
        public LoadSession? Load;
        public Sheet(bool open = true)
        {
            Vm.Store = () => Store;
            Vm.Today = () => Day;
            Vm.CurrentLoad = () => Load;
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            if (open) Vm.Open(UnitSet.Metric);
        }
        public Can Can => Suppressors.Find(Vm.Data!, Vm.SelectedId)!;
    }

    [Fact]
    public void A_new_can_takes_its_boxes_as_one_step_and_a_box_that_does_not_read_stays_marked()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        Assert.True(vm.NoCans);
        vm.NewCan();
        Assert.True(vm.HasSelected);
        vm.Name = "Can 1";
        vm.Rifle = "Krieger 284";
        vm.Mount = "direct thread";
        vm.LengthText = "180";
        vm.WeightText = "0.45";
        vm.RemindText = "500";
        Assert.True(vm.HasDraft);
        Assert.True(vm.Commit());
        Assert.False(vm.HasDraft);
        Assert.Equal(("Can 1", "Krieger 284", "direct thread", 500), (sheet.Can.Name, sheet.Can.Rifle, sheet.Can.Mount, sheet.Can.RemindRounds));
        Assert.Equal(0.180, sheet.Can.LengthM!.Value, 9);
        Assert.Equal(0.45, sheet.Can.WeightKg!.Value, 9);
        Assert.Equal(Loc.F("Suppressor.ReminderAt", 500, 500), vm.ReminderText);
        vm.Undo();
        Assert.Equal(Loc.T("Suppressor.NewCanName"), sheet.Can.Name);
        vm.Redo();
        Assert.Equal("Can 1", vm.Name);
        // a length that does not read is not written and stays in its box, marked; Close keeps the sheet open
        vm.LengthText = "long";
        Assert.True(vm.LengthBad);
        Assert.False(vm.Commit());
        Assert.Equal("long", vm.LengthText);
        Assert.Equal(0.180, sheet.Can.LengthM!.Value, 9);
        vm.Close();
        Assert.True(vm.IsOpen);
        vm.LengthText = "";
        vm.Close();
        Assert.False(vm.IsOpen);
        Assert.Null(sheet.Can.LengthM);
    }

    [Fact]
    public void Lengths_and_weights_are_typed_in_the_units_shown()
    {
        var sheet = new Sheet(open: false);
        sheet.Vm.Open(UnitSet.Imperial);
        var vm = sheet.Vm;
        vm.NewCan();
        vm.LengthText = "7";
        vm.WeightText = "1";
        vm.Commit();
        Assert.Equal(7 * 0.0254, sheet.Can.LengthM!.Value, 9);
        Assert.Equal(0.45359237, sheet.Can.WeightKg!.Value, 6);
        Assert.Equal("in", vm.LengthUnit);
        Assert.Equal("MOA", vm.AngleUnit);
    }

    [Fact]
    public void The_log_takes_rounds_cleanings_and_first_rounds_and_a_due_cleaning_is_only_said()
    {
        var sheet = new Sheet();
        var vm = sheet.Vm;
        vm.NewCan();
        vm.RemindText = "50";
        vm.Commit();
        vm.PickKind(CanEvent.Fired);
        vm.NewRounds = "60";
        vm.AddEvent();
        Assert.Equal(60, Suppressors.Rounds(sheet.Can));
        Assert.True(vm.IsDue);
        Assert.Equal(Loc.F("Suppressor.ReminderDue", 60, 50), vm.ReminderText);
        Assert.True(sheet.Vm.Cans[0].Due);
        // nothing is stopped: more rounds still go in
        vm.NewRounds = "5";
        vm.AddEvent();
        Assert.Equal(65, Suppressors.Rounds(sheet.Can));
        vm.CleanedToday();
        Assert.False(vm.IsDue);
        Assert.Equal("2026-12-06", Suppressors.LastCleaned(sheet.Can));
        // rounds need a count
        vm.NewRounds = "";
        vm.AddEvent();
        Assert.Contains(Loc.T("Suppressor.RoundsNeeded"), sheet.Said);
        // a first round, cold: velocity and shift up
        vm.PickKind(CanEvent.First);
        vm.PickState(CanEvent.Cold);
        vm.NewVelocity = "12";
        vm.NewUp = "0.3";
        vm.AddEvent();
        var first = sheet.Can.Events.Single(e => e.Kind == CanEvent.First);
        Assert.Equal((CanEvent.Cold, 12.0, 0.3), (first.State, first.VelocityMs!.Value, first.UpMil!.Value));
        Assert.Null(first.RightMil);
        Assert.True(vm.HasFirst);
        Assert.All(vm.FirstLines, l => Assert.True(l.Few));
        Assert.Equal(4, vm.Events.Count);
        vm.DeleteEvent(vm.Events.First(e => e.Id == first.Id));
        Assert.DoesNotContain(sheet.Can.Events, e => e.Kind == CanEvent.First);
    }

    static string SavedLoad(string name)
    {
        string path = Path.Combine(TestHome.NewFolder("suppressor-load"), name + ".grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return path;
    }

    [Fact]
    public void Tagging_the_open_loads_strings_adds_rounds_and_shows_the_change_with_too_few_shots()
    {
        var sheet = new Sheet(open: false);
        using var load = LoadSession.Open(SavedLoad("load a"));
        sheet.Load = load;
        long a = Measurements.NewSheet(load.Doc, "Day 1");
        String(load.Doc, a, 41, 801, 802, 803);
        String(load.Doc, a, 41, 811, 812, 813);
        ShotGroups.Add(load.Doc, Hits("Group on", 100, (0, 0), (0, 10), (0, 20), (0, 30)));
        var vm = sheet.Vm;
        vm.Open(UnitSet.Metric);
        vm.NewCan();
        vm.Name = "Can 1";
        vm.Commit();
        Assert.True(vm.CanTag);
        Assert.Equal(2, vm.Strings.Count);
        Assert.Single(vm.Groups);
        var row = vm.Strings[0];
        row.Pick = row.Choices.Single(c => c.Id == sheet.Can.Id);
        Assert.Equal(3, Suppressors.Rounds(sheet.Can));
        Assert.Contains(Loc.F("Suppressor.RoundsAdded", 3, row.Pick!.Title), sheet.Said);
        Assert.Same(row, vm.Strings[0]);   // the row (and its picker) stays across the refill
        vm.Strings[1].Pick = vm.Strings[1].Choices.Single(c => c.Id == Suppressors.Off);
        Assert.Equal(3, Suppressors.Rounds(sheet.Can));
        var line = Assert.Single(vm.VelocityLines);
        Assert.True(line.Few);
        Assert.Equal(Loc.T("Suppressor.TooFew"), line.FewText);
        Assert.Contains(Loc.F("Suppressor.Counts", 3, 3), line.Spoken);
        Assert.Contains(Format.Signed("-10.0"), line.Change);
        Assert.True(line.HasInterval);
        var chartRow = Assert.Single(vm.VelocityChart.Rows);
        Assert.Equal(-10, chartRow.Value!.Value, 6);
        Assert.True(chartRow.Few);
        // undo takes the off tag back, and the change goes
        vm.Undo();
        Assert.Empty(vm.VelocityLines);
        // a first shot logged from a string: 801 − 802.5
        vm.LogFirstShot(vm.Strings[0]);
        var first = sheet.Can.Events.Single(e => e.Kind == CanEvent.First);
        Assert.Equal(-1.5, first.VelocityMs!.Value, 9);
        // the group tag
        vm.Groups[0].Pick = vm.Groups[0].Choices.Single(c => c.Id == sheet.Can.Id);
        Assert.Equal(sheet.Can.Id, Suppressors.GroupTagOf(vm.Data!, LoadLinks.For(load)!, "Group on", 0, 0));
        Assert.Equal(3, Suppressors.Rounds(sheet.Can));   // a group adds no rounds
    }

    [Fact]
    public void Without_a_saved_load_nothing_can_be_tagged_and_the_sheet_says_why()
    {
        var sheet = new Sheet();
        Assert.Equal(Loc.T("Suppressor.NoOpenLoad"), sheet.Vm.OpenLoadText);
        Assert.False(sheet.Vm.CanTag);
        using var fresh = LoadSession.New();
        sheet.Load = fresh;
        sheet.Vm.Relocalize();
        Assert.Equal(Loc.T("Suppressor.OpenLoadNotSaved"), sheet.Vm.OpenLoadText);
        Assert.False(sheet.Vm.CanTag);
    }

    [Fact]
    public void Deleting_a_can_says_so_and_undo_brings_it_back_with_its_tags()
    {
        var sheet = new Sheet(open: false);
        using var load = LoadSession.Open(SavedLoad("load b"));
        sheet.Load = load;
        long a = Measurements.NewSheet(load.Doc, "Day 1");
        String(load.Doc, a, 41, 801, 802, 803);
        var vm = sheet.Vm;
        vm.Open(UnitSet.Metric);
        vm.NewCan();
        string id = sheet.Can.Id;
        vm.Strings[0].Pick = vm.Strings[0].Choices.Single(c => c.Id == id);
        vm.DeleteCan();
        Assert.Contains(Loc.T("Suppressor.Deleted"), sheet.Said);
        Assert.True(vm.NoCans);
        Assert.Empty(vm.Data!.Loads);
        vm.Undo();
        Assert.Equal(id, vm.SelectedId);
        Assert.Equal(id, vm.Strings[0].Pick!.Id);
    }

    [Fact]
    public void A_damaged_file_is_said_once_and_shown_on_the_sheet()
    {
        var sheet = new Sheet(open: false);
        File.WriteAllText(sheet.Store.PathOf(Suppressors.Name), "{ not json");
        sheet.Vm.Open(UnitSet.Metric);
        Assert.True(sheet.Vm.HasFileNote);
        Assert.Single(sheet.Problems);
        sheet.Vm.Close();
        sheet.Vm.Open(UnitSet.Metric);
        Assert.Single(sheet.Problems);
    }

    [Fact]
    public void The_shift_chart_axis_always_holds_zero_and_every_interval()
    {
        var (lo, hi) = ShiftChart.Scale(new ShiftChartModel([new("a", 5, 1, 3, 7, false)], "m/s"));
        Assert.True(lo < 0 && hi > 7);
        (lo, hi) = ShiftChart.Scale(new ShiftChartModel([new("a", -5, 1, -9, -1, true), new("b", null, null, null, null, true)], "m/s"));
        Assert.True(lo < -9 && hi > 0);
        (lo, hi) = ShiftChart.Scale(ShiftChartModel.Empty);
        Assert.True(hi > lo);
    }

    // ── the shell and the words ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Suppressor_opens_from_the_search_box_closes_with_Escape_and_a_draft_asks_before_quitting()
    {
        var shell = TestHome.Shell();
        shell.Suppressor.Store = () => new SideStore(TestHome.NewFolder("shell-suppressor"));
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Suppressor.NewCanAction");
        var item = shell.Palette.Items.First(i => i.Title == Loc.T("Suppressor.NewCanAction"));
        item.Run();
        Assert.True(shell.Suppressor.IsOpen);
        Assert.True(shell.Suppressor.HasSelected);
        Assert.True(shell.AnyOverlay);
        shell.Suppressor.Name = "typed, not left";
        Assert.True(shell.MustAskToQuit);
        Assert.True(shell.Escape());
        Assert.False(shell.Suppressor.IsOpen);
        Assert.Equal("typed, not left", shell.Suppressor.Data!.Cans[0].Name);
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Suppressor.Title");
        Assert.Contains(shell.Palette.Items, i => i.Title == Loc.T("Suppressor.Title"));
        shell.OpenSuppressor();
        Assert.True(shell.Suppressor.IsOpen);
        shell.CloseSheets();
        Assert.False(shell.Suppressor.IsOpen);
    }

    static string LangFolder()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src", "Ogive", "Lang");
    }

    [Fact]
    public void Every_key_made_from_a_name_exists_in_every_language_with_the_same_placeholders()
    {
        foreach (var k in CanEvent.Kinds) Assert.True(Loc.Has("Suppressor.Kind." + k), k);
        foreach (var k in CanEvent.States.Append("all")) Assert.True(Loc.Has("Suppressor.State." + k), k);
        Assert.True(Loc.Has("Store.Kind." + Suppressors.Name));
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(LangFolder(), "en.json")))!;
        var mine = en.Where(p => p.Key.StartsWith("Suppressor.") || p.Key == "Store.Kind.suppressors").ToList();
        Assert.True(mine.Count > 100);
        var files = Directory.GetFiles(LangFolder(), "*.json");
        Assert.Equal(27, files.Length);
        static string Holes(string v) => string.Join(",", Regex.Matches(v, @"\{\d\}").Select(m => m.Value).Order());
        foreach (var file in files)
        {
            var keys = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            string lang = Path.GetFileNameWithoutExtension(file);
            foreach (var (k, v) in mine)
            {
                Assert.True(keys.TryGetValue(k, out var t), $"{lang} {k}");
                Assert.False(string.IsNullOrWhiteSpace(t), $"{lang} {k}");
                Assert.Equal(Holes(v), Holes(t!));
                Assert.DoesNotMatch(@"\bGRT\b", t!);
                if (lang != "en" && v.Length > 12 && !v.Contains('{')) Assert.True(t != v, $"{lang} {k} is not translated");
            }
            // GMP has no suppressor model, said plainly, naming Gordon's
            Assert.Contains("Gordon's", keys["Suppressor.NoModel"]);
        }
    }

    [Fact]
    public void The_words_give_no_load_advice()
    {
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(LangFolder(), "en.json")))!;
        foreach (var (k, v) in en.Where(p => p.Key.StartsWith("Suppressor.")))
            Assert.DoesNotMatch(new Regex(@"\b(safe|safely|best|recommended|optimal|correction factor)\b", RegexOptions.IgnoreCase), v);
        Assert.Contains("no correction", en["Suppressor.NoModel"]);
    }
}
