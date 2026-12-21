using System.Globalization;
using Ogive.Core;
using Ogive.Core.Store;

namespace Ogive.Tests;

// The late side files a year of use leaves, made up with a fixed seed for the
// YearOfUseTests year (matches, cans, checklists, weather logs, string conditions, range waits and hands; casts,
// handguns, equipment, optics, bullet lots, ammo labels; group stats, pressure traces, lots, Find marks, database
// choices, typo checks, Downrange and stock). Every value is made up: none is a manual's, a maker's or the database's.

internal static class YearLateA
{
    const int MatchCount = 60, StagesPerMatch = 4, LotCount = 12;
    const int CanCount = 6, EventsPerCan = 500, TaggedLoads = 150, StringsPerTagged = 10, GroupsPerTagged = 3;
    const int ListCount = 25, StepsPerList = 30, RunCount = 1500;
    const int WeatherLogCount = 60, ReadingsPerLog = 330; // 19,800 readings, under WeatherLogs.MaxReadings (20,000)
    const int ShotsPerString = 10;

    static readonly string[] Places = ["Hilltop Rifle Club", "Valley Gun Club", "Pine Ridge Range", "Old Quarry Range", "Lakeside Shooters", "North Field Range"];
    static readonly string[] Disciplines = ["F-Class", "PRS", "Benchrest", "Long range prone", "Practical rifle"];
    static readonly string[] Rifles = ["Falcon .308", "Otter 6.5", "Heron .284", "Badger .223", "Marten .300", "Stoat 6mm"];
    static readonly string[] Words = ["check", "wipe", "weigh", "measure", "sort", "tumble", "trim", "inspect", "label", "log", "gauge", "brush", "stack", "tidy", "verify"];

    static string Day(int n) => new DateTime(2025, 1, 1).AddDays(Math.Clamp(n, 0, 364)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    static LoadLink Copy(LoadLink l, string path) => new()
    {
        Path = path, Caliber = l.Caliber, Bullet = l.Bullet, Powder = l.Powder, FileName = l.FileName, Fingerprint = l.Fingerprint,
    };

    static T Run<T>(SideBook<T> book, Action<T> edit, string what) where T : SideDoc, new()
    {
        if (!book.Change(edit, out var problem)) throw new InvalidOperationException(what + ": " + (problem?.Message ?? "Change failed"));
        return book.Data;
    }

    public static IReadOnlyList<string> Fill(SideStore store, IReadOnlyList<LoadLink> loads, IReadOnlyList<string> loadPaths, Random rnd)
    {
        var lines = new List<string>();
        LoadLink Link(int i) => Copy(loads[i % loads.Count], loadPaths[i % loadPaths.Count]);
        string Sentence(int n) => string.Join(' ', Enumerable.Range(0, n).Select(_ => Words[rnd.Next(Words.Length)]));

        // ── matches.json
        Run(MatchLog.Open(store), f =>
        {
            var lotIds = new List<string>();
            for (int i = 0; i < LotCount; i++)
            {
                var lot = new AmmoLot
                {
                    Id = MatchLog.NewId(), Name = $"Lot {i + 1}", Loaded = Day(i * 28 + 3), Rounds = 100 + rnd.Next(5) * 50,
                    Notes = "Made up lot: " + Sentence(6), Load = Link(i * 25),
                };
                lotIds.Add(lot.Id);
                f.Lots.Add(lot);
            }
            for (int i = 0; i < MatchCount; i++)
            {
                var m = new MatchEntry
                {
                    Id = MatchLog.NewId(), Date = Day(5 + i * 6), Place = Places[i % Places.Length], Discipline = Disciplines[i % Disciplines.Length],
                    Rifle = Rifles[i % Rifles.Length], AmmoLot = lotIds[i % LotCount], RoundsFired = 20 + rnd.Next(60),
                    AirTempC = Math.Round(5 + rnd.NextDouble() * 20, 1), HumidityPct = Math.Round(30 + rnd.NextDouble() * 50),
                    WindSpeedMs = Math.Round(rnd.NextDouble() * 7, 1), WindFromDeg = rnd.Next(360),
                    ConditionsNote = "Gusty at times, " + Sentence(3), Score = $"{550 + rnd.Next(45)}-{rnd.Next(30)}X",
                    Notes = "Match notes: " + Sentence(12),
                };
                for (int s = 0; s < StagesPerMatch; s++)
                    m.Stages.Add(new MatchStage
                    {
                        Id = MatchLog.NewId(), Name = $"Stage {s + 1}", Score = $"{130 + rnd.Next(20)}-{rnd.Next(10)}X", Notes = Sentence(8),
                        MissWind = rnd.Next(4), MissMe = rnd.Next(4), MissAmmo = rnd.Next(2),
                    });
                f.Matches.Add(m);
            }
        }, "matches");
        var mf = MatchLog.Open(new SideStore(store.Folder)).Data;
        lines.Add($"matches.json: {mf.Matches.Count} matches, {mf.Matches.Sum(m => m.Stages.Count)} stages, {mf.Lots.Count} lots ({mf.Lots.Count(l => l.Load != null)} linked), {mf.Matches.Count(m => m.AmmoLot.Length > 0)} matches with a lot");

        // ── suppressors.json
        Run(Suppressors.Open(store), f =>
        {
            for (int c = 0; c < CanCount; c++)
                f.Cans.Add(new Can
                {
                    Id = Suppressors.NewId(), Name = $"Can {c + 1}", Rifle = Rifles[c % Rifles.Length], Mount = c % 2 == 0 ? "Direct thread" : "Quick detach",
                    LengthM = Math.Round(0.14 + c * 0.01, 3), WeightKg = Math.Round(0.35 + c * 0.03, 3), RemindRounds = 400 + c * 50,
                    Notes = "Made up can: " + Sentence(5),
                });
            // tags first, so some rounds entries can carry a string's tag
            var tagged = new List<(LoadLink L, string Sheet, int Ti, int Ch, double Kg, Can Can)>();
            for (int i = 0; i < TaggedLoads; i++)
            {
                var link = Link(i * 2);
                var tags = new LoadCanTags { Load = link };
                for (int s = 0; s < StringsPerTagged; s++)
                {
                    var can = f.Cans[(i + s) % CanCount];
                    string sheet = "Year " + (i * 2 % 300);
                    double kg = Math.Round(0.0025 + s * 0.00005, 6);
                    tags.Strings.Add(new StringTag { Sheet = sheet, TitleIndex = 0, Charge = s + 1, MassKg = kg, Can = s % 5 == 4 ? Suppressors.Off : can.Id });
                    if (s % 5 != 4 && tagged.Count < 300) tagged.Add((link, sheet, 0, s + 1, kg, can));
                }
                for (int g = 0; g < GroupsPerTagged; g++)
                    tags.Groups.Add(new GroupTag { Sheet = "Year " + (i * 2 % 300), TitleIndex = 0, Group = g + 1, Can = f.Cans[(i + g) % CanCount].Id });
                f.Loads.Add(tags);
            }
            var tagUse = tagged.GroupBy(t => t.Can.Id).ToDictionary(g => g.Key, g => new Queue<(LoadLink L, string Sheet, int Ti, int Ch, double Kg, Can Can)>(g));
            foreach (var can in f.Cans)
            {
                int day = 0;
                for (int e = 0; e < EventsPerCan; e++)
                {
                    day = Math.Min(364, e * 365 / EventsPerCan);
                    var ev = new CanEvent { Id = Suppressors.NewId(), Date = Day(day), Note = "" };
                    if (e % 12 == 11) { ev.Kind = CanEvent.Cleaned; ev.Note = "Baffles soaked, " + Sentence(2); }
                    else if (e % 12 == 0) { ev.Kind = CanEvent.First; ev.State = e % 24 == 0 ? CanEvent.Cold : CanEvent.Clean; ev.VelocityMs = Math.Round(rnd.NextDouble() * 6 - 1, 1); ev.UpMil = Math.Round(rnd.NextDouble() * 0.4 - 0.1, 2); ev.RightMil = Math.Round(rnd.NextDouble() * 0.2 - 0.1, 2); }
                    else
                    {
                        ev.Kind = CanEvent.Fired; ev.Rounds = 5 + rnd.Next(40);
                        if (e % 4 == 1 && tagUse.TryGetValue(can.Id, out var q) && q.Count > 0)
                        {
                            var t = q.Dequeue();
                            ev.Rounds = 10;
                            ev.Tag = Suppressors.StringKey(t.L, t.Sheet, t.Ti, t.Ch, t.Kg);
                        }
                    }
                    can.Events.Add(ev);
                }
            }
        }, "suppressors");
        var sf = Suppressors.Open(new SideStore(store.Folder)).Data;
        lines.Add($"suppressors.json: {sf.Cans.Count} cans, {sf.Cans.Sum(c => c.Events.Count)} events ({sf.Cans.Sum(c => c.Events.Count(e => e.Tag.Length > 0))} tagged), {sf.Loads.Count} loads with tags, {sf.Loads.Sum(l => l.Strings.Count)} string tags, {sf.Loads.Sum(l => l.Groups.Count)} group tags");

        // ── checklists.json
        Run(Checklists.Open(store), f =>
        {
            for (int i = 0; i < ListCount; i++)
            {
                var l = new Checklist { Id = Checklists.NewId(), Name = (i % 2 == 0 ? "Loading session " : "Range day ") + (i + 1), Kind = i % 2 == 0 ? Checklist.Loading : Checklist.Range, Created = Day(i * 3) };
                for (int s = 0; s < StepsPerList; s++)
                {
                    string kind = s % 8 == 0 ? ChecklistStep.Heading : s == 9 ? ChecklistStep.Powder : ChecklistStep.Step;
                    l.Steps.Add(Checklists.NewStep(kind == ChecklistStep.Heading ? "Part " + (s / 8 + 1) : "Step " + (s + 1) + ": " + Sentence(4), kind));
                }
                f.Lists.Add(l);
            }
            for (int r = 0; r < RunCount; r++)
            {
                var list = f.Lists[r % ListCount];
                var run = Checklists.StartRun(list, Day(r * 365 / RunCount), Link(r));
                run.Batch = "Batch " + (r % 40 + 1);
                run.Notes = r % 5 == 0 ? "Run notes: " + Sentence(8) : "";
                foreach (var s in run.Steps) s.Done = s.Kind != ChecklistStep.Heading && rnd.Next(10) < 9;
                f.Runs.Add(run);
            }
        }, "checklists");
        var cf = Checklists.Open(new SideStore(store.Folder)).Data;
        lines.Add($"checklists.json: {cf.Lists.Count} lists ({cf.Lists.Sum(l => l.Steps.Count)} steps), {cf.Runs.Count} runs ({cf.Runs.Sum(r => r.Steps.Count)} run steps, {cf.Runs.Count(r => r.Load.Path.Length > 0)} linked)");

        // ── weather-logs.json
        Run(WeatherLogs.Open(store), f =>
        {
            for (int i = 0; i < WeatherLogCount; i++)
            {
                var start = new DateTime(2025, 1, 1, 8, 0, 0).AddDays(i * 6);
                var log = new WeatherLog { Id = WeatherLogs.NewId(), Name = $"Meter log {i + 1}.csv", Imported = Day(i * 6 + 1) };
                for (int k = 0; k < ReadingsPerLog; k++)
                    log.Readings.Add(new WeatherReading
                    {
                        At = WeatherLogs.Stored(start.AddMinutes(k)), AirTempC = Math.Round(6 + 10 * Math.Sin(i / 9.0) + rnd.NextDouble() * 3, 1),
                        PressurePa = Math.Round(84000 + rnd.NextDouble() * 1200), PressureKind = k % 2 == 0 ? RangeDay.Station : RangeDay.SeaLevel,
                        HumidityPct = Math.Round(35 + rnd.NextDouble() * 40), WindSpeedMs = Math.Round(rnd.NextDouble() * 6, 1),
                        WindFromDeg = rnd.Next(360), AmmoTempC = Math.Round(12 + rnd.NextDouble() * 6, 1),
                    });
                f.Logs.Add(log);
            }
        }, "weather-logs");
        var wf = WeatherLogs.Open(new SideStore(store.Folder)).Data;
        lines.Add($"weather-logs.json: {wf.Logs.Count} logs, {wf.Logs.Sum(l => l.Readings.Count)} readings");

        // ── string-conditions.json
        Run(StringConditions.Open(store), f =>
        {
            for (int i = 0; i < loads.Count; i++)
            {
                var rec = new LoadStringConditions { Load = Link(i) };
                int from = 8 * 60 + rnd.Next(120);
                rec.Strings.Add(new StringCondition
                {
                    Id = StringConditions.NewId(), Sheet = "Year " + i, TitleIndex = 0, Charge = 1, MassKg = 0.0025,
                    Date = Day(i * 365 / loads.Count), From = $"{from / 60:00}:{from % 60:00}", To = $"{(from + 25) / 60:00}:{(from + 25) % 60:00}",
                    AirTempC = Math.Round(5 + rnd.NextDouble() * 20, 1), PressurePa = Math.Round(84000 + rnd.NextDouble() * 1200), PressureKind = RangeDay.Station,
                    HumidityPct = Math.Round(30 + rnd.NextDouble() * 50), WindSpeedMs = Math.Round(rnd.NextDouble() * 6, 1), WindFromDeg = rnd.Next(360),
                    AmmoTempC = Math.Round(10 + rnd.NextDouble() * 10, 1),
                });
                f.Loads.Add(rec);
            }
        }, "string-conditions");
        var scf = StringConditions.Open(new SideStore(store.Folder)).Data;
        lines.Add($"string-conditions.json: {scf.Loads.Count} loads, {scf.Loads.Sum(l => l.Strings.Count)} strings");

        // ── range-waits.json
        Run(RangeWaitsStore.Open(store), f =>
        {
            for (int i = 0; i < loads.Count; i++)
            {
                var rec = new LoadWaits { Load = Link(i) };
                var str = new WaitString { Key = "string-" + i, Title = $"Year {i} string" };
                var at = new DateTimeOffset(2025, 1, 1, 9, 0, 0, TimeSpan.Zero).AddDays(i * 365 / loads.Count);
                double barrel = 18;
                for (int s = 0; s < ShotsPerString; s++)
                {
                    int wait = 25 + rnd.Next(40);
                    at = at.AddSeconds(wait);
                    barrel += 4 + rnd.NextDouble() * 2;
                    str.Shots.Add(new WaitShot { N = s + 1, At = at, WaitS = s == 0 ? null : wait, BarrelC = Math.Round(barrel, 1), VelocityMs = Math.Round(780 + rnd.NextDouble() * 10, 1) });
                }
                rec.Strings.Add(str);
                f.Loads.Add(rec);
            }
        }, "range-waits");
        var rwf = RangeWaitsStore.Open(new SideStore(store.Folder)).Data;
        lines.Add($"range-waits.json: {rwf.Loads.Count} loads, {rwf.Loads.Sum(l => l.Strings.Count)} strings, {rwf.Loads.Sum(l => l.Strings.Sum(s => s.Shots.Count))} shots");

        // ── range-hands.json: one file of settings, at most one key per action (7 actions)
        Run(RangeHandsStore.Open(store), f =>
        {
            f.Voice = true; f.SayShots = true; f.SayStats = true; f.Rate = RangeHandsStore.Fast; f.SayCoolDone = true;
            f.CoolShotS = 45; f.CoolStringS = 600;
            RangeHandsStore.SetBindings(f,
            [
                new(HandsActions.Enter, "Enter"), new(HandsActions.Undo, "Subtract"), new(HandsActions.Next, "Add"), new(HandsActions.Prev, "PageUp"),
                new(HandsActions.Save, "F9"), new(HandsActions.Cool, "Divide"), new(HandsActions.Say, "Multiply"),
            ]);
        }, "range-hands");
        var rhf = RangeHandsStore.Open(new SideStore(store.Folder)).Data;
        lines.Add($"range-hands.json: {rhf.Keys.Count} keys, voice {rhf.Voice}, cool-downs {rhf.CoolShotS}/{rhf.CoolStringS} s");

        return lines;
    }
}

internal static class YearLateB
{
    static readonly string[] Words = ["steady", "tidy", "bright", "slow", "cold", "windy", "quiet", "even", "rough", "clean", "fresh", "dull", "firm", "smooth", "tight"];

    static string Day(Random r) => new DateTime(2025, 1, 1).AddDays(r.Next(365)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    static string Say(Random r, int n = 4) => string.Join(' ', Enumerable.Range(0, n).Select(_ => Words[r.Next(Words.Length)]));
    static double Between(Random r, double lo, double hi) => lo + r.NextDouble() * (hi - lo);
    static T Pick<T>(Random r, IReadOnlyList<T> l) => l[r.Next(l.Count)];

    static void Run<T>(SideBook<T> book, Action<T> edit, string what) where T : SideDoc, new()
    {
        if (!book.Change(edit, out var problem)) throw new InvalidOperationException(what + ": " + problem?.Message);
    }

    public static IReadOnlyList<string> Fill(SideStore store, IReadOnlyList<LoadLink> loads, IReadOnlyList<string> loadPaths, Random rnd)
    {
        _ = loadPaths;
        var lines = new List<string>();

        // CastLog: 40 slugs, 400 castings, 2060 leading notes on 120 loads = 2500 records
        Run(CastLog.Open(store), f =>
        {
            for (int i = 0; i < 40; i++)
                f.Slugs.Add(new CastSlug { Id = CastLog.NewId(), Name = "Slug " + (i + 1) + " " + Say(rnd, 1), ThroatM = Between(rnd, 0.0089, 0.0093), GrooveM = Between(rnd, 0.0088, 0.0092), Date = Day(rnd) });
            for (int i = 0; i < 400; i++)
                f.Casts.Add(new CastEntry
                {
                    Id = CastLog.NewId(), Mix = "alloy " + Say(rnd, 3), Bhn = Math.Round(Between(rnd, 8, 22), 1),
                    Cooling = Pick(rnd, CastEntry.Coolings), Date = Day(rnd), SizedM = Between(rnd, 0.0089, 0.0093),
                    Slug = Pick(rnd, f.Slugs).Id, GasCheck = rnd.Next(2) == 0, Coat = Pick(rnd, CastEntry.Coats),
                    CoatName = Say(rnd, 2), BulletLot = "", Notes = Say(rnd, 8),
                });
            int left = 2060;
            for (int i = 0; i < 120; i++)
            {
                var l = new CastLoad { Load = loads[i] };
                int n = i == 119 ? left : 17;
                left -= n;
                for (int k = 0; k < n; k++)
                {
                    var c = Pick(rnd, f.Casts);
                    l.Notes.Add(new LeadingNote { Id = CastLog.NewId(), Date = Day(rnd), Level = Pick(rnd, LeadingNote.Levels), Cast = c.Id, Mix = c.Mix, Text = Say(rnd, 10) });
                }
                f.Loads.Add(l);
            }
        }, "cast.json");

        // Handguns: 12 guns with 30 checks each; 12 loads with 30 crimps each
        Run(Handguns.Open(store), f =>
        {
            for (int i = 0; i < 12; i++)
            {
                bool rev = i % 2 == 1;
                var g = new Handgun
                {
                    Id = Handguns.NewId(), Name = "Gun " + (i + 1), Kind = rev ? Handguns.Revolver : Handguns.Pistol,
                    BarrelM = Between(rnd, 0.08, 0.2), GapM = rev ? Between(rnd, 0.0001, 0.0004) : null, Notes = Say(rnd, 6),
                };
                for (int k = 0; k < 30; k++)
                    g.Checks.Add(new GunCheck
                    {
                        Id = Handguns.NewId(), Date = Day(rnd), Kind = Pick(rnd, Handguns.CheckKinds), Result = Pick(rnd, Handguns.Results),
                        Load = "load " + rnd.Next(1, 40), Note = Say(rnd, 5),
                    });
                f.Guns.Add(g);
            }
            for (int i = 0; i < 12; i++)
            {
                var l = new LoadHandgun
                {
                    Load = loads[i], VelocityMs = Between(rnd, 250, 420), MeasuredAtC = Between(rnd, 5, 30),
                    Threshold = Between(rnd, 120, 170), ColdC = Between(rnd, -20, 0),
                };
                for (int k = 0; k < 30; k++)
                    l.Crimps.Add(new CrimpEntry { Id = Handguns.NewId(), Date = Day(rnd), Type = Pick(rnd, Handguns.CrimpTypes), DiameterM = Between(rnd, 0.0094, 0.0101), Note = Say(rnd, 4) });
                f.Loads.Add(l);
            }
        }, "handguns.json");

        // Equipment: 10 scales + 20 throw tests + 15 chrono pairs + 20 die sets + 15 upkeep = 80, ~20 rows each
        Run(Equipment.Open(store), f =>
        {
            for (int i = 0; i < 10; i++)
            {
                var s = new ScaleRecord { Id = Equipment.NewId(), Name = "Scale " + (i + 1), CheckKg = 0.01, EveryDays = 30, ToleranceKg = 0.00002 };
                for (int k = 0; k < 20; k++)
                    s.Checks.Add(new ScaleCheck { Id = Equipment.NewId(), Date = Day(rnd), ReadKg = 0.01 + Between(rnd, -0.00001, 0.00001), Note = Say(rnd, 3) });
                f.Scales.Add(s);
            }
            for (int i = 0; i < 20; i++)
            {
                var t = new ThrowTest { Id = Equipment.NewId(), Date = Day(rnd), Thrower = "Thrower " + (i % 3 + 1), Setting = "mark " + rnd.Next(1, 30), Powder = "powder " + (i % 5 + 1), Note = Say(rnd, 4) };
                for (int k = 0; k < 20; k++) t.ThrowsKg.Add(Between(rnd, 0.0019, 0.0021));
                f.Throws.Add(t);
            }
            for (int i = 0; i < 15; i++)
            {
                var c = new ChronoPair { Id = Equipment.NewId(), Date = Day(rnd), NameA = "Chrono A", NameB = "Chrono B", Note = Say(rnd, 4) };
                for (int k = 0; k < 20; k++)
                {
                    double v = Between(rnd, 750, 850);
                    c.Shots.Add(new ChronoShot { A = v, B = k == 19 ? v + 1 : rnd.Next(10) == 0 ? null : v + Between(rnd, -5, 5) });
                }
                f.Chronos.Add(c);
            }
            for (int i = 0; i < 20; i++)
                f.Dies.Add(new DieSet
                {
                    Id = Equipment.NewId(), Cartridge = "cartridge " + (i + 1), Press = "press " + (i % 3 + 1), ShellHolder = "holder " + rnd.Next(1, 20),
                    SizerDie = "sizer " + rnd.Next(1, 9), SizerRing = Say(rnd, 1), SeaterDie = "seater " + rnd.Next(1, 9), SeaterRing = Say(rnd, 1),
                    SeaterSetting = "turn " + rnd.Next(1, 12), Notes = Say(rnd, 6),
                });
            for (int i = 0; i < 15; i++)
            {
                int rounds = rnd.Next(100, 3000);
                f.Upkeep.Add(new UpkeepTask { Id = Equipment.NewId(), What = "Rifle " + (i % 5 + 1), Task = Say(rnd, 3), Every = rnd.Next(50, 500), Rounds = rounds, DoneAt = rnd.Next(0, rounds), DoneDate = Day(rnd), Notes = Say(rnd, 4) });
            }
        }, "equipment.json");

        // Optics: 12 scopes, 6 tall-target tests each, zeros for 100 loads
        Run(OpticsStore.Open(store), f =>
        {
            for (int i = 0; i < 12; i++)
            {
                bool mil = i % 3 == 0;
                f.Scopes.Add(new ScopeRecord
                {
                    Id = OpticsStore.NewId(), Name = "Scope " + (i + 1), Rifle = "Rifle " + (i % 6 + 1), SightHeightM = Between(rnd, 0.04, 0.06),
                    ClickValue = mil ? 0.1 : 0.25, ClickUnit = mil ? "mil" : "moa", Factor = Between(rnd, 0.97, 1.03), Notes = Say(rnd, 5),
                });
            }
            foreach (var s in f.Scopes.ToList())
                for (int k = 0; k < 6; k++)
                {
                    double clicks = rnd.Next(20, 100);
                    f.Tests.Add(new TallTargetTest { Id = OpticsStore.NewId(), Scope = s.Id, Date = Day(rnd), DistanceM = 100, Clicks = clicks, MeasuredM = clicks * 0.0073, Notes = Say(rnd, 4) });
                }
            for (int i = 0; i < 100; i++)
                f.Zeros.Add(new ZeroRecord
                {
                    Id = OpticsStore.NewId(), Scope = f.Scopes[i % 12].Id, Date = Day(rnd), RangeM = Pick(rnd, new[] { 50.0, 100, 200 }),
                    AmmoLot = "lot " + rnd.Next(1, 60), Load = loads[i], ElevationClicks = rnd.Next(-20, 40), WindageClicks = rnd.Next(-10, 10),
                    AirTempC = Between(rnd, -5, 30), PressurePa = Between(rnd, 90000, 102000), HumidityPct = Between(rnd, 20, 80), Notes = Say(rnd, 5),
                });
        }, "optics.json");

        // BulletLots: 25 lots of 400 pieces
        Run(BulletLots.Open(store), f =>
        {
            f.Tools = new SeatingTools { ComparatorOffsetM = 0.0123, MagazineM = 0.09, LandsAs = SeatingTools.Comparator };
            for (int i = 0; i < 25; i++)
            {
                var lot = new BulletLot { Id = BulletLots.NewId(), Name = "Lot " + (i + 1), Bullet = "bullet " + (i % 6 + 1), Date = Day(rnd), Notes = Say(rnd, 5) };
                for (int k = 1; k <= 400; k++)
                    lot.Pieces.Add(new BulletPiece { No = k, WeightKg = Between(rnd, 0.0090, 0.0092), BtoM = Between(rnd, 0.012, 0.016), BearingM = Between(rnd, 0.008, 0.012), LengthM = Between(rnd, 0.025, 0.033) });
                f.Lots.Add(lot);
            }
        }, "bullets.json");

        // AmmoLabels: 200 loads
        Run(AmmoLabels.Open(store), f =>
        {
            f.Format = LabelFormats.All[0].Id;
            f.Qr = true;
            for (int i = 0; i < 200; i++)
                f.Loads.Add(new LoadLabel { Load = loads[i], Date = Day(rnd), Lot = "lot " + rnd.Next(1, 90), Rifle = "Rifle " + rnd.Next(1, 7), Note = Say(rnd, 5), Copies = rnd.Next(1, 100) });
        }, "ammo-labels.json");

        // read each back with a fresh store
        var s2 = new SideStore(store.Folder);
        var c2 = CastLog.Open(s2).Data;
        lines.Add($"cast.json: {c2.Casts.Count} casts, {c2.Slugs.Count} slugs, {c2.Loads.Count} loads, {c2.Loads.Sum(l => l.Notes.Count)} notes");
        var h2 = Handguns.Open(s2).Data;
        lines.Add($"handguns.json: {h2.Guns.Count} guns, {h2.Guns.Sum(g => g.Checks.Count)} checks, {h2.Loads.Count} loads, {h2.Loads.Sum(l => l.Crimps.Count)} crimps");
        var e2 = Equipment.Open(s2).Data;
        lines.Add($"equipment.json: {e2.Scales.Count} scales, {e2.Scales.Sum(s => s.Checks.Count)} checks, {e2.Throws.Count} throws, {e2.Throws.Sum(t => t.ThrowsKg.Count)} throw weights, {e2.Chronos.Count} chronos, {e2.Chronos.Sum(c => c.Shots.Count)} shots, {e2.Dies.Count} dies, {e2.Upkeep.Count} upkeep");
        var o2 = OpticsStore.Open(s2).Data;
        lines.Add($"optics.json: {o2.Scopes.Count} scopes, {o2.Tests.Count} tests, {o2.Zeros.Count} zeros, {o2.Zeros.Count(z => z.Load != null)} zeros with load");
        var b2 = BulletLots.Open(s2).Data;
        lines.Add($"bullets.json: {b2.Lots.Count} lots, {b2.Lots.Sum(l => l.Pieces.Count)} pieces");
        var a2 = AmmoLabels.Open(s2).Data;
        lines.Add($"ammo-labels.json: {a2.Loads.Count} labels");
        return lines;
    }
}

internal static class YearLateC
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static string Day(Random rnd) => new DateTime(2025, 1, 1).AddDays(rnd.Next(365)).ToString("yyyy-MM-dd", Inv);

    static string Hex64(Random rnd)
    {
        var b = new byte[32];
        rnd.NextBytes(b);
        return Convert.ToHexString(b).ToLowerInvariant();
    }

    static void Run<T>(SideBook<T> book, Action<T> edit) where T : SideDoc, new()
    {
        if (!book.Change(edit, out var problem)) throw new InvalidOperationException(problem?.Message ?? "change failed");
    }

    public static IReadOnlyList<string> Fill(SideStore store, IReadOnlyList<LoadLink> loads, IReadOnlyList<string> loadPaths, Random rnd)
    {
        var report = new List<string>();
        int n = loads.Count;
        string[] words = ["steady", "tight", "clean", "warm", "cold", "fast", "slow", "windy", "quiet", "bright"];
        string Word() => words[rnd.Next(words.Length)];

        // group-stats.json: a few groups on every load, and load 0 with 400 together and 400 charges
        Run(GroupStatsStore.Open(store), f =>
        {
            for (int i = 0; i < n; i++)
            {
                var r = GroupStatsStore.For(f, loads[i]);
                string sheet = "Year " + Day(rnd);
                r.Shown = new GroupPick { Sheet = sheet, Group = "Group 1" };
                r.Shots = rnd.Next(2) == 0 ? 5 : 10;
                r.LadderSheet = sheet;
                int groups = i == 0 ? 400 : 3 + rnd.Next(3);
                for (int g = 0; g < groups; g++)
                {
                    r.Together.Add(new GroupPick { Sheet = sheet, Group = $"Group {g + 1}" });
                    r.Charges.Add(new GroupCharge { Sheet = sheet, Group = $"Group {g + 1}", ChargeKg = Math.Round(0.0025 + 0.00002 * g + rnd.NextDouble() * 0.0002, 6) });
                }
            }
        });

        // pressure-traces.json: 14 loads with 12 traces each = 168 traces, 700 to 1000 points each (under
        // PressureTraces.MaxInFile, 170, the most a file may hold since the A3)
        Run(PressureTraces.Open(store), f =>
        {
            int made = 0;
            for (int li = 0; li < 14; li++)
            {
                var rec = PressureTraces.For(f, loads[li * (n / 14)]);
                for (int t = 0; t < 12; t++, made++)
                {
                    int pts = 700 + rnd.Next(301);
                    double dt = 0.01 + rnd.NextDouble() * 0.02, peakAt = pts * dt * (0.15 + rnd.NextDouble() * 0.1), amp = 200 + rnd.NextDouble() * 300, tail = 0.4 + rnd.NextDouble() * 0.4;
                    var time = new List<double>(pts);
                    var reading = new List<double>(pts);
                    for (int p = 0; p < pts; p++)
                    {
                        double x = p * dt;
                        double y = x < peakAt ? amp * Math.Sin(Math.PI / 2 * x / peakAt) : amp * Math.Exp(-(x - peakAt) / (peakAt * 6 * tail));
                        time.Add(Math.Round(x, 4));
                        reading.Add(Math.Round(y + Math.Sin(p * 0.37) * 0.8, 3));
                    }
                    rec.Traces.Add(new TraceRecord
                    {
                        Id = PressureTraces.NewId(), Name = $"Shot {t + 1} trace {made + 1}", Source = $"gauge-{made + 1:000}.csv", Imported = Day(rnd),
                        ChargeKg = Math.Round(0.0028 + rnd.NextDouble() * 0.0012, 6), Note = $"A {Word()} {Word()} shot.", ReadingLabel = "Strain",
                        TimeMs = time, Reading = reading,
                    });
                }
            }
        });

        // lots.json: 40 lots (20 powder, 20 primer), 300 checks, two strings on every load
        Run(LotsData.Open(store), f =>
        {
            for (int i = 0; i < 40; i++)
            {
                bool powder = i % 2 == 0;
                f.Lots.Add(new Lot
                {
                    Id = LotsData.NewId(), Kind = powder ? Lot.Powder : Lot.Primer, Product = powder ? $"Powder {i / 2 + 1}" : $"Primer {i / 2 + 1}",
                    Number = $"LN{rnd.Next(10000, 99999)}", Bought = Day(rnd), Opened = Day(rnd), Amount = powder ? 0.45 : 1000, Notes = $"A {Word()} lot.",
                });
            }
            var powders = f.Lots.Where(l => l.Kind == Lot.Powder).ToList();
            var primers = f.Lots.Where(l => l.Kind == Lot.Primer).ToList();
            for (int i = 0; i < n; i++)
            {
                var lot = f.Lots[i % f.Lots.Count];
                var other = (lot.Kind == Lot.Powder ? powders : primers)[rnd.Next(20)];
                bool vs = other.Id != lot.Id && rnd.Next(2) == 0;
                lot.Checks.Add(new LotCheck
                {
                    Id = LotsData.NewId(), Date = Day(rnd), Load = loads[i].FileName, Strings = 1 + rnd.Next(3), Shots = 5 + rnd.Next(15),
                    OffsetMs = Math.Round(rnd.NextDouble() * 20 - 10, 1), DevPercent = Math.Round(rnd.NextDouble() * 4 - 2, 2),
                    Against = vs ? other.Id : "", AgainstNumber = vs ? other.Number : "", DiffMs = vs ? Math.Round(rnd.NextDouble() * 8 - 4, 1) : null,
                    Note = $"A {Word()} check.",
                });
                var rec = new LoadLots { Load = loads[i] };
                for (int s = 0; s < 2; s++)
                    rec.Strings.Add(new StringLot
                    {
                        Sheet = "Year " + Day(rnd), TitleIndex = 0, Charge = s, MassKg = Math.Round(0.003 + 0.0001 * s + rnd.NextDouble() * 0.0005, 6),
                        Powder = powders[rnd.Next(powders.Count)].Id, Primer = primers[rnd.Next(primers.Count)].Id,
                    });
                f.Loads.Add(rec);
            }
        });

        // find.json: 300 marks with tags, 30 saved filters
        Run(FindMarks.Open(store), f =>
        {
            string[] sheets = [Find.LoadSheet, "stock", "lots", "range-days", "downrange"];
            for (int i = 0; i < 300; i++)
            {
                string sheet = sheets[i % sheets.Length];
                var m = new FindMark
                {
                    Sheet = sheet, Id = sheet == Find.LoadSheet ? loadPaths[i % n] : FindMarks.NewId(),
                    Colour = i % 3 == 0 ? FindMarks.Colours[rnd.Next(FindMarks.Colours.Length)] : "",
                };
                for (int t = 0, nt = 1 + rnd.Next(4); t < nt; t++) m.Tags.Add($"{Word()}-{rnd.Next(12)}");
                if (i % 10 == 0) { m.Archived = true; m.ArchivedOn = Day(rnd); }
                f.Marks.Add(m);
            }
            for (int i = 0; i < 30; i++)
            {
                var from = new DateTime(2025, 1, 1).AddDays(rnd.Next(200));
                f.Filters.Add(new SavedFilter
                {
                    Id = FindMarks.NewId(), Name = $"Filter {i + 1}", Query = $"{Word()} {Word()}", Sheets = sheets.Take(1 + i % sheets.Length).ToList(),
                    Tag = i % 2 == 0 ? $"{Word()}-{rnd.Next(12)}" : "", Colour = i % 3 == 0 ? FindMarks.Colours[i % FindMarks.Colours.Length] : "",
                    WithArchived = i % 4 == 0, From = EntryDates.Stored(from), To = EntryDates.Stored(from.AddDays(60 + rnd.Next(100))),
                });
            }
        });

        // db-changes.json: 500 choices
        Run(DbChanges.Open(store), f =>
        {
            string[] tables = ["caliber", "projectile", "propellant"];
            for (int i = 0; i < 500; i++)
            {
                bool accepted = i % 2 == 0;
                var c = new DbChoice
                {
                    Id = DbChanges.NewId(), Load = loads[i % n], Choice = accepted ? DbChoice.Accepted : DbChoice.Pinned,
                    Made = new DateTime(2025, 1, 1, 12, 0, 0, DateTimeKind.Utc).AddDays(rnd.Next(365)).AddMinutes(rnd.Next(600)).ToString("o", Inv),
                    OldVersion = 1 + rnd.Next(3), NewVersion = 4 + rnd.Next(3),
                    OldVelocityMs = Math.Round(780 + rnd.NextDouble() * 100, 1), NewVelocityMs = Math.Round(780 + rnd.NextDouble() * 100, 1),
                    OldPressureBar = Math.Round(3000 + rnd.NextDouble() * 400, 0), NewPressureBar = Math.Round(3000 + rnd.NextDouble() * 400, 0),
                };
                if (accepted) { c.BeforeHash = Hex64(rnd); c.AfterHash = Hex64(rnd); c.BeforeVersion = LoadHistory.NewId(); c.AfterVersion = LoadHistory.NewId(); }
                for (int p = 0, np = 1 + rnd.Next(3); p < np; p++)
                    c.Parts.Add(new DbChoicePart { Table = tables[p], Key = $"key-{rnd.Next(100000)}", Name = $"Entry {rnd.Next(1000)}", NewHash = rnd.Next(20) == 0 ? "removed" : Hex64(rnd) });
                f.Choices.Add(c);
            }
        });

        // typo-checks.json: 200 marks over the first 100 loads, two each
        Run(TypoChecks.Open(store), f =>
        {
            var fields = Fields.All.ToList();
            for (int i = 0; i < 200; i++)
            {
                var load = loads[i / 2];
                var rec = f.Loads.FirstOrDefault(l => l.Load.Path == load.Path);
                if (rec == null) f.Loads.Add(rec = new TypoLoadChecks { Load = load });
                var fd = fields[(i * 7) % fields.Count];
                rec.Marks.Add(new TypoMark { Kind = TypoKinds.All[i % TypoKinds.All.Count], Section = fd.Section, Name = fd.Name, Stamp = $"{rnd.Next(1000)}.{rnd.Next(100)}", Date = Day(rnd) });
            }
        });

        // downrange.json: a record for every load
        Run(DownrangeStore.Open(store), f =>
        {
            for (int i = 0; i < n; i++)
            {
                var r = DownrangeStore.For(f, loads[i], () => DownrangeStore.FromState(DownrangeStore.Defaults(false)));
                r.TemperatureC = Math.Round(rnd.NextDouble() * 30, 1);
                r.WindSpeedMs = Math.Round(rnd.NextDouble() * 5, 1);
                r.WindFromDeg = rnd.Next(360);
                r.HumidityPct = Math.Round(30 + rnd.NextDouble() * 50);
                r.Drag = rnd.Next(2) == 0 ? DownrangeStore.G1 : DownrangeStore.G7;
                r.Bc = Math.Round(0.2 + rnd.NextDouble() * 0.4, 3);
            }
        });

        // stock.json: 120 items, 400 buys, a pick for every load, 300 log lines
        Run(Stock.Open(store), f =>
        {
            for (int i = 0; i < 120; i++)
            {
                string kind = StockItem.Kinds[i % 3];
                bool powder = kind == StockItem.Powder;
                double pack = powder ? 0.45359 : kind == StockItem.Primer ? 1000 : 100;
                f.Items.Add(new StockItem
                {
                    Id = Stock.NewId(), Kind = kind, Name = $"{char.ToUpper(kind[0])}{kind[1..]} {i / 3 + 1}", PackSize = pack,
                    PackPrice = Math.Round(powder ? 30m + rnd.Next(30) : kind == StockItem.Primer ? 60m + rnd.Next(30) : 40m + rnd.Next(60), 2),
                    OnHand = powder ? Math.Round(rnd.NextDouble() * 2, 3) : rnd.Next(2000), Low = powder ? 0.1 : 100, Notes = $"A {Word()} supply.",
                });
            }
            for (int b = 0; b < 400; b++)
            {
                var item = f.Items[b % f.Items.Count];
                bool powder = item.Kind == StockItem.Powder;
                (item.Buys ??= []).Add(new StockBuy
                {
                    Id = Stock.NewId(), Date = Day(rnd), Price = Math.Round(item.PackPrice!.Value * (decimal)(0.9 + rnd.NextDouble() * 0.2), 2),
                    Size = item.PackSize, Shop = $"Shop {rnd.Next(1, 9)}", Added = powder ? item.PackSize : item.PackSize,
                });
            }
            for (int i = 0; i < n; i++)
            {
                var load = loads[i];
                Stock.Pick(f, load, StockPart.Powder, f.Items[(i % 40) * 3].Id);
                Stock.Pick(f, load, StockPart.Primer, f.Items[(i % 40) * 3 + 1].Id);
                Stock.Pick(f, load, StockPart.Bullet, f.Items[(i % 40) * 3 + 2].Id);
            }
            for (int u = 0; u < 300; u++)
            {
                int k = rnd.Next(40) * 3;
                int rounds = 5 + rnd.Next(46);
                var use = new StockUse { Id = Stock.NewId(), Date = Day(rnd), Rounds = rounds, Load = loads[u % n].FileName };
                use.Taken.Add(new StockTaken { Item = f.Items[k].Id, Kind = StockItem.Powder, Name = f.Items[k].Name, Amount = Math.Round(rounds * 0.0035, 5) });
                use.Taken.Add(new StockTaken { Item = f.Items[k + 1].Id, Kind = StockItem.Primer, Name = f.Items[k + 1].Name, Amount = rounds });
                use.Taken.Add(new StockTaken { Item = f.Items[k + 2].Id, Kind = StockItem.Bullet, Name = f.Items[k + 2].Name, Amount = rounds });
                f.Log.Add(use);
            }
        });

        // re-open each with a new SideStore and read back
        var fresh = new SideStore(store.Folder);
        var g = GroupStatsStore.Open(fresh).Data;
        report.Add($"group-stats.json: {g.Loads.Count} loads, {g.Loads.Sum(l => l.Together.Count)} together, {g.Loads.Sum(l => l.Charges.Count)} charges");
        var pt = PressureTraces.Open(fresh).Data;
        report.Add($"pressure-traces.json: {pt.Loads.Count} loads, {PressureTraces.Count(pt)} traces, {pt.Loads.Sum(l => l.Traces.Sum(t => t.TimeMs.Count))} points");
        var lt = LotsData.Open(fresh).Data;
        report.Add($"lots.json: {lt.Lots.Count} lots, {lt.Lots.Sum(l => l.Checks.Count)} checks, {lt.Loads.Count} loads, {lt.Loads.Sum(l => l.Strings.Count)} strings");
        var fm = FindMarks.Open(fresh).Data;
        report.Add($"find.json: {fm.Marks.Count} marks, {fm.Marks.Sum(m => m.Tags.Count)} tags, {fm.Filters.Count} filters");
        var dc = DbChanges.Open(fresh).Data;
        report.Add($"db-changes.json: {dc.Choices.Count} choices, {dc.Choices.Sum(c => c.Parts.Count)} parts");
        var tc = TypoChecks.Open(fresh).Data;
        report.Add($"typo-checks.json: {tc.Loads.Count} loads, {tc.Loads.Sum(l => l.Marks.Count)} marks");
        var dr = DownrangeStore.Open(fresh).Data;
        report.Add($"downrange.json: {dr.Loads.Count} loads");
        var st = Stock.Open(fresh).Data;
        report.Add($"stock.json: {st.Items.Count} items, {st.Items.Sum(i => i.Buys?.Count ?? 0)} buys, {st.Loads.Count} load picks, {st.Log.Count} log lines");
        return report;
    }
}
