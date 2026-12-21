using System.Globalization;
using Ogive.Core;
using Ogive.Core.Profiles;
using Ogive.Core.Store;
using Ogive.Features.Card;

namespace Ogive.Soak;

/// <summary>The late sheets in the loop. Bullets, Suppressor, Checklists, Insights, Season, Find,
/// Traces and Profiles each open on a side folder and a load of their own (made once, with fixed values and fixed days,
/// so nothing in them moves from loop to loop), and each keeps loop 1's rows and texts: a later loop must give them to the
/// byte. The sheets are the long-lived shell's own, so whatever they keep from one opening to the next stays in the
/// process the soak measures. Every value is made up: none is a manual's, a maker's or the database's.</summary>
public sealed partial class SessionLoop
{
    static readonly DateOnly LateToday = new(2025, 12, 31);
    static readonly double[] LateTemps = [4, 11, 19, 27];
    static readonly double[] Jitter = [-2.6, 1.4, 0.3, 2.1, -1.2];
    const int LateLots = 2, LatePieces = 60, LateCans = 2, LateEvents = 30, LateLists = 2, LateRuns = 6, LateTraces = 3, LateProfiles = 3;

    string _lateFolder = "", _lateLoadPath = "";
    LoadSession? _lateLoad;
    ProfileService? _profiles;

    static void Change<T>(SideBook<T> book, Action<T> edit, string what) where T : SideDoc, new()
    {
        if (!book.Change(edit, out var problem)) throw new SoakFailure($"the late side files: {what}: {problem?.Message ?? "not written"}");
    }

    static string Day(int month, int day) => new DateTime(2025, month, day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Makes the late sheets' side folder, load and profiles, and points the shell's late sheets at them.</summary>
    void SeedLate(string gmpRoot)
    {
        _lateFolder = Path.Combine(_scratch, "late");
        string loads = Path.Combine(_scratch, "late-loads"), profiles = Path.Combine(_scratch, "profiles");
        foreach (var d in new[] { _lateFolder, loads, profiles })
        {
            if (Directory.Exists(d)) Directory.Delete(d, true);
            Directory.CreateDirectory(d);
        }
        var store = new SideStore(_lateFolder);

        // one load, four range days at four temperatures, three charges a day: twelve strings for Insights and Season
        _lateLoadPath = Path.Combine(loads, "Soak late 6.5 CM.grtload");
        var days = new List<RangeDay>();
        var picks = new List<(string Sheet, int Charge, double Kg, string Day)>();
        LoadLink link;
        using (var s = LoadSession.Open(Path.Combine(gmpRoot, "validation", "loads", "000 6.5 CM 144 H4350.grtload")))
        {
            double kg = s.GetBase(Fields.Charge);
            for (int d = 0; d < LateTemps.Length; d++)
            {
                string date = Day(3 + d * 2, 10), id = $"soak-day-{d + 1}";
                days.Add(new RangeDay
                {
                    Id = id, Date = date, Place = "Soak range, 100 m", AirTempC = LateTemps[d], PressurePa = 85_000 + d * 300,
                    HumidityPct = 40 + d * 5, WindSpeedMs = 1 + d, WindFromDeg = 90 * d, Notes = $"Soak day {d + 1}.",
                });
                string title = "Soak " + date;
                long sheet = Measurements.NewSheet(s.Doc, title);
                for (int k = 0; k < 3; k++)
                {
                    double m = Math.Round(kg * (0.97 + 0.015 * k), 7);
                    int c = Measurements.AddCharge(s.Doc, sheet);
                    Measurements.SetChargeMass(s.Doc, sheet, c, m);
                    double v0 = 800 + 14 * k + 0.55 * LateTemps[d];
                    Measurements.AddShots(s.Doc, sheet, c, Jitter.Select(j => (Math.Round(v0 + j, 1), (double?)null)).ToList());
                    picks.Add((title, c, m, id));
                }
            }
            s.Save(_lateLoadPath);
            link = LoadLinks.Of(_lateLoadPath, LoadLinks.IdentityOf(s.Doc, _lateLoadPath));
        }
        days[0].Load = link;
        Change(RangeDays.Open(store), f => f.Days.AddRange(days), "range days");
        Change(StringDays.Open(store), f => { foreach (var p in picks) StringDays.Pick(f, link, p.Sheet, 0, p.Charge, p.Kg, p.Day); }, "string days");

        Change(BulletLots.Open(store), f =>
        {
            f.Tools = new SeatingTools { ComparatorOffsetM = 0.0123, MagazineM = 0.09, LandsAs = SeatingTools.Comparator };
            for (int i = 0; i < LateLots; i++)
            {
                var lot = new BulletLot { Id = BulletLots.NewId(), Name = $"Soak lot {i + 1}", Bullet = $"soak bullet {i + 1}", Date = Day(2 + i, 1), Notes = "Made up." };
                for (int k = 1; k <= LatePieces; k++)
                    lot.Pieces.Add(new BulletPiece
                    {
                        No = k, WeightKg = 0.00933 + (k * 7 % 11 - 5) * 0.000002, BtoM = 0.0140 + (k * 5 % 9 - 4) * 0.00002,
                        BearingM = 0.0100 + (k * 3 % 7 - 3) * 0.00002, LengthM = 0.0350 + (k % 5 - 2) * 0.00003,
                    });
                f.Lots.Add(lot);
            }
        }, "bullet lots");

        Change(Suppressors.Open(store), f =>
        {
            for (int c = 0; c < LateCans; c++)
            {
                var can = new Can
                {
                    Id = Suppressors.NewId(), Name = $"Soak can {c + 1}", Rifle = "Soak rifle", Mount = c == 0 ? "Direct thread" : "Quick detach",
                    LengthM = 0.15 + c * 0.02, WeightKg = 0.4 + c * 0.05, RemindRounds = 500, Notes = "Made up can.",
                };
                for (int e = 0; e < LateEvents; e++)
                {
                    var ev = new CanEvent { Id = Suppressors.NewId(), Date = Day(1 + e * 11 / LateEvents, 1 + e % 27), Note = "" };
                    if (e % 10 == 9) { ev.Kind = CanEvent.Cleaned; ev.Note = "Baffles soaked."; }
                    else if (e % 10 == 0) { ev.Kind = CanEvent.First; ev.State = e % 20 == 0 ? CanEvent.Cold : CanEvent.Clean; ev.VelocityMs = 1.5 + e * 0.1; ev.UpMil = 0.1; ev.RightMil = -0.05; }
                    else { ev.Kind = CanEvent.Fired; ev.Rounds = 10 + e % 7 * 5; }
                    can.Events.Add(ev);
                }
                f.Cans.Add(can);
            }
        }, "suppressors");

        Change(Checklists.Open(store), f =>
        {
            for (int i = 0; i < LateLists; i++)
            {
                var l = new Checklist { Id = Checklists.NewId(), Name = i == 0 ? "Soak loading session" : "Soak range day", Kind = i == 0 ? Checklist.Loading : Checklist.Range, Created = Day(1, 5 + i) };
                for (int s = 0; s < 10; s++)
                    l.Steps.Add(Checklists.NewStep(s == 0 ? "Before" : $"Soak step {s}", s == 0 ? ChecklistStep.Heading : s == 5 ? ChecklistStep.Powder : ChecklistStep.Step));
                f.Lists.Add(l);
            }
            for (int r = 0; r < LateRuns; r++)
            {
                var run = Checklists.StartRun(f.Lists[r % LateLists], Day(2 + r, 15), link);
                run.Batch = $"Soak batch {r + 1}";
                for (int s = 0; s < run.Steps.Count; s++) run.Steps[s].Done = run.Steps[s].Kind != ChecklistStep.Heading && (s + r) % 4 != 0;
                f.Runs.Add(run);
            }
        }, "checklists");

        Change(PressureTraces.Open(store), f =>
        {
            var rec = PressureTraces.For(f, link);
            for (int t = 0; t < LateTraces; t++)
            {
                double amp = 300 + t * 20, peakAt = 0.9 + t * 0.05;
                var time = new List<double>();
                var reading = new List<double>();
                for (int p = 0; p < 400; p++)
                {
                    double x = p * 0.01;
                    time.Add(Math.Round(x, 4));
                    reading.Add(Math.Round(x < peakAt ? amp * Math.Sin(Math.PI / 2 * x / peakAt) : amp * Math.Exp(-(x - peakAt) / 2.5), 3));
                }
                rec.Traces.Add(new TraceRecord
                {
                    Id = PressureTraces.NewId(), Name = $"Soak trace {t + 1}", Source = $"soak-{t + 1}.csv", Imported = Day(6, 1 + t),
                    ChargeKg = picks[t].Kg, Note = "Made up.", ReadingLabel = "Strain", TimeMs = time, Reading = reading,
                });
            }
        }, "pressure traces");

        _profiles = new ProfileService(profiles);
        for (int i = 0; i < LateProfiles; i++) _profiles.Create($"Soak profile {i + 1}", new Prefs(), new DateTime(2025, 6, 1 + i));

        _lateLoad = LoadSession.Open(_lateLoadPath);
        var sh = _shell;
        string folder = _lateFolder;
        string[] lateLoads = [_lateLoadPath];
        SideStore Late() => new(folder);
        DateOnly Today() => LateToday;
        sh.Bullets.Store = Late; sh.Bullets.Today = Today; sh.Bullets.CurrentLoad = () => _lateLoad;
        sh.Suppressor.Store = Late; sh.Suppressor.Today = Today; sh.Suppressor.CurrentLoad = () => _lateLoad;
        sh.Checklists.Store = Late; sh.Checklists.Today = Today;
        sh.Insights.Store = Late; sh.Insights.OpenLoads = () => []; sh.Insights.LoadPaths = () => lateLoads; sh.Insights.SettingsNow = () => sh.Settings;
        sh.Season.Store = Late; sh.Season.OpenLoads = () => []; sh.Season.LoadPaths = () => lateLoads; sh.Season.SettingsNow = () => sh.Settings;
        sh.Season.Today = () => LateToday.ToDateTime(TimeOnly.MinValue);
        sh.Find.Store = Late; sh.Find.LoadPaths = () => lateLoads; sh.Find.Today = Today;
        sh.Traces.Store = Late; sh.Traces.CurrentLoad = () => _lateLoad;
        var service = _profiles;
        sh.Profiles.Service = () => service;
        sh.Profiles.InUse = () => "";
        sh.Profiles.Today = () => LateToday.ToDateTime(TimeOnly.MinValue);
        sh.Transfer.Store = Late;   // Sheet reads the late folder, writes nothing on opening
    }

    static string Lines(params IEnumerable<string>[] parts) => string.Join("\n¶\n", parts.Select(p => string.Join("\n", p)));

    /// <summary>The late sheets, opened, read and closed; each keeps loop 1's text.</summary>
    void LateSteps()
    {
        var shell = _shell;
        var units = shell.Units;

        Step("bullets", () =>
        {
            var b = shell.Bullets;
            b.Open(units);
            Settle(150);
            Check(b.Lots.Count == LateLots && b.Pieces.Count == LatePieces, "the bullet lots and the chosen lot's pieces are listed");
            Same("bullets", Lines(b.Lots.Select(r => r.Spoken), b.Pieces.Select(r => r.Spoken), b.Groups.Select(r => r.Spoken), [b.StatsText]));
            b.Close();
            Check(!b.IsOpen, "Bullets closed");
        });

        Step("suppressor", () =>
        {
            var s = shell.Suppressor;
            s.Open(units);
            Settle(150);
            Check(s.Cans.Count == LateCans && s.Events.Count > 0, "the cans and the chosen can's log are listed");
            Same("suppressor", Lines(s.Cans.Select(r => r.Spoken), s.Events.Select(r => r.Spoken), s.Strings.Select(r => r.Spoken),
                s.Groups.Select(r => r.Spoken), s.VelocityLines.Select(r => r.Spoken), s.PoiLines.Select(r => r.Spoken),
                s.FirstLines.Select(r => r.Spoken), [s.RoundsText, s.SinceText, s.ReminderText]));
            s.Close();
            Check(!s.IsOpen, "Suppressor closed");
        });

        Step("checklists", () =>
        {
            var c = shell.Checklists;
            c.Open(null, CardPaper.A4);
            Settle(100);
            Check(c.Lists.Count == LateLists, "the checklists are listed");
            string lists = Lines(c.Lists.Select(r => r.Spoken), c.Steps.Select(r => r.Kind + " " + r.Text), [c.StepCountText]);
            c.ShowRunsTab();
            Settle(100);
            Check(c.Runs.Count == LateRuns, "the runs are listed");
            Same("checklists", lists + "\n¶\n" + Lines(c.Runs.Select(r => r.Spoken), c.RunSteps.Select(r => (r.Done ? "x " : "- ") + r.Text), [c.DoneText]));
            c.ShowListsTab();
            c.Close();
            Check(!c.IsOpen, "Checklists closed");
        });

        Step("insights", () =>
        {
            var i = shell.Insights;
            i.Open(units);
            Settle(100);
            Until(() => !i.Running, 120_000);
            Check(i.Summary.Length > 0 && i.Offsets.Count > 0, "the patterns were read");
            Same("insights", Lines([i.Summary], i.Offsets.Select(c => c.Spoken), i.Temperature.Select(c => c.Spoken), i.Wear.Select(c => c.Spoken)));
            i.Close();
            Check(!i.IsOpen, "Insights closed");
        });

        Step("season", () =>
        {
            var s = shell.Season;
            s.Open(units);
            Settle(100);
            Until(() => !s.Running, 120_000);
            Check(s.Sections.Count > 0, "the season summary was read");
            Same("season", Lines([s.Summary, s.RangeText, s.FromText, s.ToText],
                s.Sections.Select(x => $"{x.Heading}|{x.Intro}|{string.Join(";", x.Heads)}|{x.Empty}\n{string.Join("\n", x.Rows.Select(r => r.Spoken + "|" + r.Line))}\n{x.LinesText}")));
            s.Close();
            Check(!s.IsOpen, "Season closed");
        });

        Step("find", () =>
        {
            var f = shell.Find;
            f.Open(units);
            Settle(100);
            Until(() => !f.Running, 120_000);
            Check(f.Rows.Count > 0, "Find lists the records");
            string all = Lines([f.CountText], f.Rows.Select(r => r.Spoken));
            f.Query = "Soak can";
            Settle(100);
            Until(() => !f.Running, 60_000);
            Same("find", all + "\n¶\n" + Lines([f.CountText], f.Rows.Select(r => r.Spoken)));
            f.Query = "";
            Settle(50);
            f.Close();
            Check(!f.IsOpen, "Find closed");
        });

        Step("traces", () =>
        {
            var t = shell.Traces;
            t.Open(units);
            Settle(100);
            Until(() => !t.Running, 120_000);
            Check(t.Items.Count == LateTraces, "the load's traces are listed");
            Same("traces", Lines(t.Items.Select(x => $"{x.Title}|{x.Detail}|{x.On}"), [t.CompareSummary, t.RunText, t.TrendNote]));
            t.Close();
            Check(!t.IsOpen, "Traces closed");
        });

        Step("profiles", () =>
        {
            var p = shell.Profiles;
            shell.OpenProfiles();
            Settle(50);
            Check(p.Rows.Count + p.Others.Count >= LateProfiles, "the profiles are listed");
            Same("profiles", Lines(p.Rows.Select(r => r.Spoken), p.Others.Select(r => r.Spoken)));
            p.Close();
            Check(!p.IsOpen, "Profiles closed");
        });

        // Sheet, opened from the shell as a user does; nothing is written or read in
        Step("transfer", () =>
        {
            var t = shell.Transfer;
            shell.OpenTransfer();
            Settle(50);
            Check(t.IsOpen && !t.Busy && t.Merge == null, "Move to another computer opened with nothing in progress");
            Same("transfer", Lines([t.PortableState, t.Status, t.CanCopyProgram ? "copy" : "no copy"]));
            t.Close();
            Check(!t.IsOpen, "Move to another computer closed");
        });
    }

    void DisposeLate()
    {
        _lateLoad?.Dispose();
        _lateLoad = null;
    }
}
