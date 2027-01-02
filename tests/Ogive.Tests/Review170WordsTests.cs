using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Ogive.Tests;

/// <summary>The wording findings: Compare names GMP's engine (S8), counts in the colon form (S9), the
/// glossary headings name their inputs' labels (S10), one muzzle velocity heading (S11) and the smaller slips (N15),
/// in all 27 languages.</summary>
public sealed class Review170WordsTests
{
    static string LangFolder()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src", "Ogive", "Lang");
    }

    static readonly Lazy<Dictionary<string, Dictionary<string, string>>> All = new(() =>
        Directory.GetFiles(LangFolder(), "*.json").ToDictionary(f => Path.GetFileNameWithoutExtension(f)!,
            f => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(f))!));

    internal static Dictionary<string, Dictionary<string, string>> Languages() => All.Value;

    // ── W2: Slavic counts for 1-5, 11-14 and 21-25 ───────────────────────────────────────────────────────────────

    /// <summary>The count placeholder of each key the audit lists under W2; the count is never followed by a noun, so
    /// no Slavic number agreement is needed (the colon form "label: {0}").</summary>
    static readonly (string Key, int Count)[] SlavicCountKeys =
    [
        ("Measure.Stats.RowSpoken", 1), ("Spreads.TooFew", 0), ("Stock.How.Brass", 2), ("Spreads.RefusedNote", 0),
        ("Spreads.OutOfRangeNote", 0), ("Spreads.Dist.PastLeftOut", 0), ("Spreads.ChargeTooHighNote", 0),
        ("Stock.Used", 0), ("Brass.FiredLeftShort", 0),
        ("GroupStats.RankOfShots", 0), ("GroupStats.RankLeftOut", 0), ("GroupStats.RankFew", 0),
    ];

    [Fact]
    public void Slavic_small_counts_need_no_noun_agreement()
    {
        int[] counts = [1, 2, 3, 4, 5, 11, 12, 13, 14, 21, 22, 23, 24, 25];
        foreach (var lang in new[] { "pl", "ru", "sk", "sl", "uk" })
            foreach (var (key, idx) in SlavicCountKeys)
            {
                string v = Languages()[lang][key];
                if (!v.Contains("{" + idx + "}", StringComparison.Ordinal)) continue;
                foreach (int n in counts)
                {
                    string f = v.Replace("{" + idx + "}", "#" + n + "#");
                    f = Regex.Replace(f, @"\{\d\}", "§");
                    Assert.False(Regex.IsMatch(f, @"#" + n + @"#\s+\p{L}{3,}"),
                        $"{lang} {key} ({n}): a noun follows the count: {v}");
                }
            }
    }

    // ── S8: Compare runs GMP's engine ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Compare_names_GMPs_engine_in_every_language()
    {
        foreach (var (lang, s) in Languages())
        {
            string v = s["YourData.Compare.Intro"];
            Assert.True(v.Contains("GMP", StringComparison.Ordinal), $"{lang}: {v}");
            Assert.False(v.Contains("Gordon", StringComparison.Ordinal), $"{lang}: {v}");
        }
    }

    /// <summary>"Gordon's Reloading Tool" is named only where English names it, as many times.</summary>
    [Fact]
    public void Gordons_Reloading_Tool_is_named_where_English_names_it()
    {
        const string name = "Gordon's Reloading Tool";
        static int Count(string v) => Regex.Matches(v, Regex.Escape(name)).Count;
        var all = Languages();
        foreach (var (lang, s) in all)
            foreach (var (k, v) in all["en"].Where(e => !e.Key.StartsWith("Guide.tribute.")))   // English only
                Assert.True(Count(v) == Count(s[k]), $"{lang} {k}: {s[k]}");
    }

    /// <summary>The texts that say what "Gordon's" is, by its full name: About, the READ ME, the first help page and
    /// the file type other programs show.</summary>
    static readonly string[] FullName = ["About.EveryResultIsComputedBy", "About.Gordon", "About.XquizitArmsOgiveIsNot",
        "Guide.start.Body", "Readme.DbIntro", "Win.Setup.LoadType"];

    /// <summary>Everywhere else the name is the short "Gordon's", in every language.</summary>
    [Fact]
    public void The_full_name_stands_only_where_it_says_what_the_program_is()
    {
        foreach (var (lang, s) in Languages())
        {
            var full = s.Where(p => p.Value.Contains("Gordon's Reloading Tool", StringComparison.OrdinalIgnoreCase)).Select(p => p.Key);
            Assert.True(FullName.SequenceEqual(full.Order(StringComparer.Ordinal)), $"{lang}: {string.Join(", ", full)}");
        }
    }

    // ── S9: counts in the colon form ─────────────────────────────────────────────────────────────────────────────

    static readonly string[] CountNamespaces = ["Explorer.", "Downrange.", "YourData.", "Explain.", "Learn.", "Gloss.", "Guide.", "Match."];

    /// <summary>Unit symbols may follow a number.</summary>
    static readonly HashSet<string> Units = new(StringComparer.OrdinalIgnoreCase)
        { "s", "с", "秒", "초", "mil", "MOA", "KB", "MB", "Mo", "ko", "КБ", "МБ", "BC" };

    /// <summary>Placeholders that hold a name, a value with its unit, a date or a sentence, not a count: a word may
    /// follow them (a case ending, a particle, a noun).</summary>
    static readonly Dictionary<string, string> NotCounts = new()
    {
        ["Downrange.CondAir"] = "3", ["Downrange.ScopeFactor"] = "02", ["Downrange.ScopePlain"] = "02", ["Downrange.TookScopeSight"] = "0", ["Downrange.FileName"] = "0", ["Downrange.NoBc"] = "0", ["Downrange.Transonic"] = "01",
        ["Downrange.TransonicOnly"] = "0", ["Downrange.VelocityDay"] = "0", ["Downrange.VelocityOwn"] = "0",
        // The load's twist, bullet diameter and length, each a value with its unit
        ["Downrange.AeroJumpFrom"] = "012", ["Downrange.AeroJumpFromEstimate"] = "012",
        // BC truing's row number ("Row 3"), the date it was trued, the drag table (G1, G7) and the BC bounds
        ["Downrange.TruingRowBad"] = "0", ["Downrange.TruingSameRange"] = "0", ["Downrange.TruingNotSlower"] = "0", ["Downrange.TruingInsideZero"] = "0",
        ["Downrange.TruingNotBelow"] = "0", ["Downrange.TruingNoBc"] = "012", ["Downrange.TruingNoScale"] = "012", ["Downrange.BcTruedSpeeds"] = "1",
        ["Downrange.BcTruedDrops"] = "1", ["Downrange.TruingFor"] = "0", ["Downrange.TruedKind"] = "0",
        ["Explain.Spoken"] = "0", ["Explain.Title"] = "0", ["Explorer.CsvFileName"] = "0", ["Explorer.FromYou"] = "1",
        ["Explorer.OpenRowName"] = "0", ["Explorer.Opened"] = "0", ["Explorer.Seek.CeilingFirst"] = "01",
        ["Explorer.Seek.ChargeForPressure"] = "0", ["Explorer.Seek.ChargeForVelocity"] = "0",
        ["Explorer.Seek.ChargeNotInCase"] = "0", ["Explorer.Seek.ChargeReached"] = "0", ["Explorer.Seek.ChargeSpoken"] = "5",
        ["Explorer.Seek.LoadTiming"] = "0", ["Explorer.Seek.LoadTimingNoNode"] = "0", ["Explorer.Seek.NeedsShallower"] = "0",
        ["Explorer.Seek.PressureAboveCeiling"] = "0", ["Explorer.Seek.Range"] = "1", ["Explorer.Seek.SeatingSpoken"] = "46",
        ["Explorer.Seek.SeatingTolerance"] = "0", ["Explorer.SortBy"] = "0", ["Explorer.Tolerance"] = "0",
        ["Explorer.Trade.Added"] = "0", ["Explorer.Trade.Already"] = "0", ["Explorer.Trade.FileName"] = "0",
        ["Explorer.Trade.LadderRange"] = "2", ["Explorer.Trade.LineSpoken"] = "13", ["Explorer.Trade.RemoveName"] = "0",
        // {0} is the pressure ceiling with its unit, not a count
        ["Explorer.Seek.PressureReached"] = "0",
        ["Explorer.Trade.Removed"] = "0", ["Explorer.Trade.StepsBad"] = "1", ["Learn.Inputs.Span"] = "1",
        ["YourData.Backup.RestoreText"] = "0", ["YourData.Backup.Restored0"] = "0", ["YourData.Bundle.Exported0"] = "0",
        // {0} is a file's name (Store.Kind.*) or the bundle's, not a count
        ["YourData.Bundle.ExportedGaps0"] = "0", ["YourData.Bundle.GapFromBak0"] = "0", ["YourData.Bundle.GapSalvaged0"] = "0",
        ["YourData.Bundle.GapLost0"] = "0", ["YourData.Bundle.GapHeld0"] = "0", ["YourData.Bundle.GapHeldNone0"] = "0",
        ["YourData.Bundle.Imported0"] = "0", ["YourData.Bundle.ImportedBackup01"] = "01", ["YourData.Backup.RestoredBefore01"] = "01", ["YourData.Bundle.PartLoad0"] = "0", ["YourData.Compare.Version0"] = "1",
        ["YourData.History.RestoreText"] = "1", ["YourData.History.Restored0"] = "0", ["YourData.How.RestoredFrom0"] = "0",
        ["Match.BrassLinked"] = "0", ["Match.DateHint"] = "0", ["Match.FoundAt"] = "0", ["Match.LotShot"] = "0", ["Match.NotFound"] = "0",
        // The version or backup a row's button acts on ("#3, 12/6/2026 12:00:03 PM"), not a count
        ["YourData.History.CompareSpoken0"] = "0", ["YourData.History.RestoreSpoken0"] = "0", ["YourData.Backup.RestoreSpoken0"] = "0",
    };

    /// <summary>A placeholder, then (after one space at most) the word that follows it, and whether that word is a
    /// connector straight to the next placeholder ("{0} of {1}").</summary>
    static readonly Regex AfterPlaceholder = new(@"\{(\d)\}(?=[  ]?(\w+)([  ]\{\d\})?)");

    /// <summary>The words after each count placeholder that make it a counted noun ("{0} samples", "{0}개", "{0} ajoa").</summary>
    internal static IEnumerable<string> CountNouns(string key, string value)
    {
        NotCounts.TryGetValue(key, out var skip);
        foreach (Match m in AfterPlaceholder.Matches(value))
        {
            string word = m.Groups[2].Value;
            if (!char.IsLetter(word[0]) || Units.Contains(word) || m.Groups[3].Success) continue;
            if (skip != null && skip.Contains(m.Groups[1].Value[0])) continue;
            yield return $"{{{m.Groups[1].Value}}} {word}";
        }
    }

    /// <summary>Counts read "Loads: 3", so no plural forms are needed. No count placeholder in the newer
    /// sheets is followed by a word, in any language: the stricter form few-shots test.</summary>
    [Fact]
    public void Counts_are_in_the_colon_form_in_every_language()
    {
        var bad = new List<string>();
        foreach (var (lang, s) in Languages())
            foreach (var (k, v) in s.Where(e => CountNamespaces.Any(n => e.Key.StartsWith(n, StringComparison.Ordinal))))
                foreach (var hit in CountNouns(k, v))
                    bad.Add($"{lang} {k}: {hit}");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    /// <summary>The older sheets' count strings too, in all 27 languages (the list
    /// stopped at "it", and 14 languages kept "{0} shots").</summary>
    static readonly string[] OlderCountNamespaces = ["Spreads.", "Stock.", "Measure.", "Brass.", "Import.", "Plan."];

    /// <summary>Values and names, not counts: a word follows them ("{0} per case", a file name, a date).</summary>
    static readonly Dictionary<string, string> OlderNotCounts = new()
    {
        ["Measure.PasteHere"] = "01",
        ["Import.OnMeasured"] = "0",
        ["Brass.NotALot"] = "0",
        ["Brass.LeftOfLost"] = "2",
        ["Brass.FiredLeftShort"] = "1",
        ["Brass.OpenLoadUsesNone"] = "0",
        ["Brass.NowUses"] = "0",
        ["Brass.NotFound"] = "0",
        ["Plan.FileName"] = "0",
        ["Import.PlanByString"] = "2",
        ["Stock.LoadCharge"] = "01",
        ["Stock.OnHandShort"] = "0",
        ["Stock.PerPiece"] = "0",
        ["Stock.PerFiring"] = "0",
        ["Spreads.Dist.FileName"] = "0",
        ["Spreads.Dist.CsvFileName"] = "0",
        ["Spreads.Budget.Sum"] = "0",
        ["Import.NothingFound"] = "0",
        ["Spreads.Budget.WhatIfVelocity"] = "1",
        ["Spreads.Budget.WhatIfPressure"] = "1",
        ["Measure.Stats.Trend"] = "1",
        ["Stock.PerUnit"] = "0",
        ["Stock.How.Brass"] = "0",
        ["Stock.Used"] = "1",
        ["Spreads.Dist.ChartName"] = "04",
        ["Measure.Stats.FlatSpot"] = "012",
        ["Brass.TrimmedTo"] = "01",
        ["Brass.LengthNeeded"] = "0",
        ["Brass.OpenLoadUses"] = "01",
        ["Plan.ForLoad"] = "0",
        ["Stock.How.Powder"] = "012",
        ["Stock.How.Piece"] = "01",
        ["Spreads.Budget.Alone"] = "0",
        ["Spreads.Measured.FromPick"] = "0",
        ["Spreads.Measured.FromPlan"] = "0",
        // In ja, ko and zh a particle follows a file name, a date format, a seed or a value
        ["Brass.Exported"] = "0",
        ["Brass.DateNotRead"] = "0",
        ["Brass.FoundAt"] = "0",
        ["Stock.DateNotRead"] = "0",
        ["Plan.SeedNote"] = "0",
        ["Plan.ChargesHint"] = "0",
        ["Spreads.Dist.FromYou"] = "0",
        ["Spreads.CentredOn"] = "0",
        ["Spreads.Large"] = "0",   // The load's value, not a count
        ["Spreads.Measured.DayPickFor"] = "0",
        ["Stock.LogRoundsOf"] = "1",
        // ro: "{0} până la {1}", an interval of two values
        ["Measure.Stats.SdInterval"] = "0",
        ["Spreads.Measured.Interval"] = "0",
        ["Spreads.Measured.FromSheetPicked"] = "0",
        ["Spreads.Measured.PlanSeveral"] = "0",
        ["Spreads.Measured.NoDay"] = "0",
        ["Spreads.Measured.PickGone"] = "01",
    };

    [Fact]
    public void Counts_in_Spreads_Stock_Measure_Brass_Import_and_Plan_are_in_the_colon_form()
    {
        var bad = new List<string>();
        foreach (var (lang, s) in Languages())
            foreach (var (k, v) in s.Where(e => OlderCountNamespaces.Any(n => e.Key.StartsWith(n, StringComparison.Ordinal))))
                foreach (var hit in CountNouns(k, v))
                    if (!(OlderNotCounts.TryGetValue(k, out var skip) && skip.Contains(hit[1])))
                        bad.Add($"{lang} {k}: {hit}");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void The_older_English_counts_read_without_a_noun_after_the_number()
    {
        var en = Languages()["en"];
        Assert.Equal("Shots: {0}", en["Import.ShotsN"]);
        Assert.Equal("Rounds: {0}", en["Stock.LogRounds"]);
        Assert.Equal("Samples: {0} of {1}", en["Spreads.Progress"]);
        Assert.Equal("Shots: {0}, average {1}, SD {2}, ES {3}", en["Measure.RowSpoken"]);
    }

    [Fact]
    public void The_count_check_catches_a_counted_noun_and_passes_the_colon_form()
    {
        Assert.NotEmpty(CountNouns("Downrange.SpreadSetup", "Uses the load's spreads from the Spreads sheet, {0} samples."));
        Assert.NotEmpty(CountNouns("Explorer.Trade.Progress", "{1}회 중 {0}회"));
        Assert.NotEmpty(CountNouns("Explorer.Trade.Progress", "{0} of {1} runs"));
        Assert.Empty(CountNouns("Downrange.SpreadSetup", "Uses the load's spreads from the Spreads sheet. Samples: {0}."));
        Assert.Empty(CountNouns("Downrange.SpreadSummary", "Samples run: {0} of {1}; muzzle velocity SD: {2} {3}."));
        Assert.Empty(CountNouns("Downrange.Short", "The table stops early: the flight is followed for {0} s at most."));
    }

    [Fact]
    public void The_spread_counts_read_as_the_review_asked_in_English()
    {
        var en = Languages()["en"];
        Assert.Equal("Uses the load's spreads from the Spreads sheet. Samples: {0}.", en["Downrange.SpreadSetup"]);
        Assert.Equal("Samples run: {0} of {1}; muzzle velocity SD: {2} {3}.", en["Downrange.SpreadSummary"]);
        Assert.Equal("Samples with no result, left out: {0}.", en["Downrange.SpreadLeftOut"]);
    }

    /// <summary>The placeholders English puts after a colon ("muzzle velocity SD: {2}") that have one, or none, before
    /// them in a translation.</summary>
    static IEnumerable<string> MissingColons(string english, string value)
    {
        foreach (Match m in Regex.Matches(english, @"[:：]\s?\{(\d)\}"))
            if (!Regex.IsMatch(value, @"[:：]\s?\{" + m.Groups[1].Value + @"\}"))
                yield return $"{{{m.Groups[1].Value}}}";
    }

    /// <summary>Ru (and uk) <c>Downrange.SpreadSummary</c> read "SD их дульной скорости {2} {3}",
    /// with no colon before the SD value. The count test does not see it (the SD is not a count), so the spread lines
    /// are checked here: every value English gives after a colon has a colon before it in every language.</summary>
    [Theory]
    [InlineData("Downrange.SpreadSetup")]
    [InlineData("Downrange.SpreadSummary")]
    [InlineData("Downrange.SpreadLeftOut")]
    public void The_spread_values_follow_a_colon_in_every_language(string key)
    {
        string english = Languages()["en"][key];
        var bad = Languages().SelectMany(l => MissingColons(english, l.Value[key]).Select(p => $"{l.Key} {p}")).ToList();
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void The_colon_check_catches_the_old_russian_spread_summary()
    {
        const string en = "Samples run: {0} of {1}; muzzle velocity SD: {2} {3}.";
        Assert.Equal(new[] { "{2}" }, MissingColons(en, "Выполнено выборок: {0} из {1}; SD их дульной скорости {2} {3}."));
        Assert.Empty(MissingColons(en, "Выполнено выборок: {0} из {1}; SD их дульной скорости: {2} {3}."));
        Assert.Empty(MissingColons(en, "Échantillons calculés : {0} sur {1} ; écart type de la vitesse initiale : {2} {3}."));
        Assert.Empty(MissingColons(en, "已运行的样本：{0} / {1}；枪口速度 SD：{2} {3}。"));
    }

    // ── S10: glossary headings name their inputs' labels ─────────────────────────────────────────────────────────

    /// <summary>Glossary id → the labels its heading names, all of them. Entries with inputs use their fields' labels;
    /// the others the label the same thing has on the sheet that shows it. Energy, pin, model estimate, the models and
    /// the chronograph have no one label.</summary>
    static readonly Dictionary<string, string[]> HeadingLabels = new()
    {
        ["charge"] = ["Ladder.Charge"], ["casecapacity"] = ["Fields.CaseCapacity"], ["bulletweight"] = ["Fields.Weight"],
        ["bulletlength"] = ["Fields.Length", "Fields.Diameter"], ["seatingdepth"] = ["Ladder.SeatingDepth"],
        ["oal"] = ["Fields.OverallLength", "Fields.CaseLength"], ["boattail"] = ["Fields.BoatTail"],
        ["barrel"] = ["Ladder.BarrelLength", "Fields.Twist"], ["bore"] = ["Bore.BoreCrossSection"],
        ["startpressure"] = ["Fields.StartPressure"], ["friction"] = ["Fields.BoreResistance"], ["primerjump"] = ["Jump.PrimerJump"],
        ["burnrate"] = ["Fields.BurnRateBa", "Fields.PressureExponent"], ["progressivity"] = ["Fields.ProgressivityA0"],
        ["heat"] = ["Fields.HeatOfExplosionQex", "Fields.HeatRatioK"], ["covolume"] = ["Fields.CovolumeEta"],
        ["density"] = ["Fields.GrainDensity", "Fields.BulkDensity"], ["powdertemp"] = ["Fields.PowderTemperature"],
        ["pressurelimit"] = ["Fields.PressureLimit"], ["peakpressure"] = ["Canvas.PeakPressure"],
        ["velocity"] = ["Explorer.Seek.MuzzleVelocity"], ["loadratio"] = ["Explorer.Seek.CaseFill"],
        ["burnout"] = ["Explorer.Trade.Axis.Burnout"], ["barreltime"] = ["Canvas.BarrelTime"], ["node"] = ["Explorer.Seek.NodeLabel"],
        ["ladder"] = ["Canvas.Ladder"], ["sensitivity"] = ["Sense.Sensitivity"], ["together"] = ["Learn.Why.Together"],
        ["sd"] = ["Measure.StandardDeviation"], ["es"] = ["Measure.ExtremeSpread"], ["spreads"] = ["Spreads.Title"],
        // the help entries name the label their sheet shows
        ["mach"] = ["Downrange.ColMach"], ["seed"] = ["Spreads.Seed"], ["zero"] = ["Downrange.Zero"],
        ["sightheight"] = ["Downrange.Sight"], ["bc"] = ["Downrange.Bc"], ["samples"] = ["Spreads.Samples"],
        ["goalseek"] = ["Explorer.Tab.Seek"], ["tradeoff"] = ["Explorer.Tab.Tradeoff"], ["history"] = ["YourData.Tab.History"],
        ["dope"] = ["Downrange.CardHeading"],
    };

    static readonly HashSet<string> Small =
        ["de", "del", "della", "dell", "dei", "di", "da", "do", "du", "des", "la", "le", "el", "l", "d", "of", "the"];

    static string[] Words(string s) =>
        Regex.Matches(s.ToLowerInvariant().Replace('\'', ' ').Replace('’', ' '), @"[\w.]+")
            .Select(m => m.Value).Where(w => !Small.Contains(w)).ToArray();

    /// <summary>Whether the heading holds the label's words in order: a trailing symbol in brackets ("(Qex)") and a
    /// colon are dropped, a word ending in "." is an abbreviation of a longer one, and a word may change its last
    /// letter or be part of a compound ("Gewicht" in "Geschossgewicht").</summary>
    internal static bool Names(string heading, string label)
    {
        label = Regex.Replace(label.Trim().TrimEnd(':').Trim(), @"\s*\([^)]*\)\s*$", "");
        var l = Words(label);
        var h = Words(heading).Select(w => w.TrimEnd('.')).ToArray();
        static bool Same(string lw, string hw) => lw.EndsWith('.')
            ? hw.StartsWith(lw[..^1], StringComparison.Ordinal)
            : hw.Contains(lw.Length >= 5 ? lw[..^1] : lw, StringComparison.Ordinal);
        for (int i = 0; i + l.Length <= h.Length; i++)
            if (Enumerable.Range(0, l.Length).All(j => Same(l[j], h[i + j]))) return true;
        return false;
    }

    [Fact]
    public void Glossary_headings_name_their_inputs_labels_in_every_language()
    {
        var ids = Ogive.Core.Glossary.Terms.Select(t => t.Id).ToHashSet();
        Assert.Subset(ids, HeadingLabels.Keys.ToHashSet());
        var bad = new List<string>();
        foreach (var (lang, s) in Languages())
            foreach (var (id, keys) in HeadingLabels)
            {
                string heading = s[$"Gloss.{id}.Term"];
                foreach (var key in keys)
                    if (!Names(heading, s[key])) bad.Add($"{lang} {id}: \"{heading}\" does not name \"{s[key]}\"");
            }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void The_heading_check_reads_abbreviations_compounds_and_symbols()
    {
        Assert.True(Names("Initial pressure (shot start)", "Initial pressure"));
        Assert.False(Names("Shot-start pressure", "Initial pressure"));
        Assert.True(Names("Geschossgewicht", "Gewicht"));
        Assert.True(Names("Vitesse de combustion (Ba) et exposant de pression", "Vit. combustion (Ba)"));
        Assert.True(Names("Covolume", "Covolume (η)"));
        Assert.False(Names("뇌관 충격 점프", "뇌관 점프"));
    }

    /// <summary>N15: the primer jump heading is the field's own label, with no "impulse" added.</summary>
    [Fact]
    public void The_primer_jump_heading_is_the_fields_label()
    {
        foreach (var (lang, s) in Languages())
            Assert.True(s["Gloss.primerjump.Term"] == s["Jump.PrimerJump"], $"{lang}: {s["Gloss.primerjump.Term"]} / {s["Jump.PrimerJump"]}");
    }

    // ── S11: one muzzle velocity heading ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_dope_card_velocity_heading_is_the_canvas_one()
    {
        foreach (var (lang, s) in Languages())
            Assert.True(s["Downrange.VelocityCaps"] == s["Canvas.MuzzleVelocityCaps"], $"{lang}: {s["Downrange.VelocityCaps"]} / {s["Canvas.MuzzleVelocityCaps"]}");
    }

    // ── N15: smaller slips ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The stems of each file's "model estimate" phrase, so plural and inflected forms count
    /// (cs "Odhady modelu", es "Estimaciones del modelo", pl "szacunkiem modelu").</summary>
    static readonly Dictionary<string, string[]> EstimateStems = new()
    {
        ["af"] = ["model", "skatting"], ["cs"] = ["odhad", "model"], ["da"] = ["model", "estimat"], ["de"] = ["modell", "schätzung"],
        ["el"] = ["εκτ", "μοντέλ"], ["en"] = ["model estimate"], ["es"] = ["estima", "modelo"], ["es-419"] = ["estima", "modelo"],
        ["fi"] = ["mallin", "arvi"], ["fr"] = ["estimation", "modèle"], ["hr"] = ["procjen", "model"], ["hu"] = ["modell", "becslés"],
        ["it"] = ["stim", "modell"], ["ja"] = ["モデル", "推定"], ["ko"] = ["모델", "추정"], ["nb"] = ["modell", "estimat"],
        ["nl"] = ["model", "schatting"], ["pl"] = ["szacun", "model"], ["pt"] = ["estimativa", "modelo"],
        ["pt-br"] = ["estimativa", "modelo"], ["ro"] = ["estim", "model"], ["ru"] = ["оценк", "модел"], ["sk"] = ["odhad", "model"],
        ["sl"] = ["ocen", "model"], ["sv"] = ["modell", "skattning"], ["uk"] = ["оцінк", "модел"], ["zh"] = ["模型", "估算"],
    };

    /// <summary>Lower case without accents: Greek capitals drop their accents ("ΜΟΝΤΕΛΟΥ" for "μοντέλου"), so a
    /// heading in capitals still holds the stem (the Workup guide's capital headings).</summary>
    static string Plain(string text) =>
        new string(text.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());

    [Fact]
    public void Every_string_that_says_model_estimate_in_English_says_it_in_every_language()
    {
        var all = Languages();
        var keys = all["en"].Where(e => e.Value.Contains("model estimate", StringComparison.OrdinalIgnoreCase)).Select(e => e.Key).ToList();
        Assert.NotEmpty(keys);
        Assert.Equal(all.Keys.Order(), EstimateStems.Keys.Order());
        var bad = new List<string>();
        foreach (var (lang, s) in all)
        {
            Assert.All(EstimateStems[lang], st => Assert.Contains(Plain(st), Plain(s["Explorer.ModelEstimate"])));
            foreach (var k in keys)
                if (EstimateStems[lang].Any(st => !Plain(s[k]).Contains(Plain(st)))) bad.Add($"{lang} {k}");
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void The_dope_card_row_says_velocity_as_the_why_sheet_does()
    {
        foreach (var (lang, s) in Languages())
            Assert.True(s["Downrange.RowSpoken"].Contains(s["Learn.Why.Velocity"], StringComparison.OrdinalIgnoreCase),
                $"{lang}: {s["Downrange.RowSpoken"]} / {s["Learn.Why.Velocity"]}");
    }

    [Fact]
    public void The_polish_and_german_slips_are_fixed()
    {
        var all = Languages();
        Assert.Contains("zanim mu zaufasz", all["pl"]["Downrange.ModelNote"]);
        Assert.DoesNotContain("na nim zaufasz", all["pl"]["Downrange.ModelNote"]);
        Assert.Contains("und ist keine Ladedaten", all["de"]["Gloss.estimate.Text"]);
        Assert.DoesNotContain("gilt nie als", all["de"]["Gloss.estimate.Text"]);
    }

    [Fact]
    public void The_words_audit_term_fixes_hold_in_af_to_it()
    {
        var all = Languages();
        Assert.Equal("Rapport de chargement", all["fr"]["Explorer.Col.Fill"]);
        Assert.Equal("Rapporto di carico", all["it"]["Explorer.Col.Fill"]);
        Assert.Equal("Omjer punjenja", all["hr"]["Explorer.Col.Fill"]);
        Assert.Equal("Λόγος πλήρωσης", all["el"]["Explorer.Col.Fill"]);
        Assert.Equal("Pression de pointe", all["fr"]["Spreads.Pressure"]);
        Assert.Equal("Pressione di picco", all["it"]["Spreads.Pressure"]);
        Assert.Equal("Töltési arány", all["hu"]["Explorer.Col.Fill"]);
        Assert.Equal("Σπόρος", all["el"]["Spreads.Seed"]);
        Assert.Equal("Startwert", all["de"]["Spreads.Seed"]);
        Assert.Contains("motor GMP", all["hr"]["Spreads.Budget.Method"]);
        foreach (var l in new[] { "de", "el", "es", "es-419", "fi", "fr", "hr", "hu", "it" })
            Assert.DoesNotContain("tringhe", all[l]["Import.PlanTip"]);
        Assert.DoesNotContain("Strings", all["de"]["YourData.Bundle.PartStrings0"]);
        Assert.DoesNotContain("Enter", all["it"]["Guide.inputs.Body"]);
        Assert.DoesNotContain("számítómag", string.Join(" ", all["hu"].Values));
    }
}
