using System.Text.RegularExpressions;
using Ogive.Core;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>Words: the Library table and every per-language
/// line), in all 27 language files.</summary>
public sealed class Round77WordsTests
{
    static Dictionary<string, Dictionary<string, string>> All => Review170WordsTests.Languages();

    static readonly string[] Translations = ["af", "cs", "da", "de", "el", "es", "es-419", "fi", "fr", "hr", "hu", "it", "ja",
        "ko", "nb", "nl", "pl", "pt", "pt-br", "ro", "ru", "sk", "sl", "sv", "uk", "zh"];

    // ── the English (findings 1, 2, 6, 7) ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_english_lines_say_what_the_code_does()
    {
        var en = All["en"];
        // Edit history keeps a record per load and per sheet that has records; two kinds keep their own.
        foreach (string k in new[] { "Guide.yourfiles.Body", "Editing.Intro" })
        {
            Assert.Contains("each sheet with records of its own", en[k], StringComparison.Ordinal);
            Assert.Contains("Database changes and Hands-free range keep their own record", en[k], StringComparison.Ordinal);
            Assert.DoesNotContain("every change", en[k], StringComparison.Ordinal);
        }
        // N5: a deleted profile is kept 30 days.
        Assert.Contains("A deleted profile stays on this computer for 30 days", en["Guide.yourfiles.Body"], StringComparison.Ordinal);
        Assert.Contains("A deleted profile stays here for 30 days", en["Privacy.Stored.ProfilesWhat"], StringComparison.Ordinal);
        // Explorer's BNP1 lines each use their own powder's burn rate (Explorer finds it per powder).
        Assert.Contains("its own powder's burn rate", en["Explorer.Trade.Bnp1Foot"], StringComparison.Ordinal);
        Assert.DoesNotContain("the load's own burn rate", en["Explorer.Trade.Bnp1Foot"], StringComparison.Ordinal);
        // N2: Your data has five tabs, Open data among them.
        Assert.Contains("Your data has five parts", en["Guide.yourdata.Body"], StringComparison.Ordinal);
        Assert.DoesNotContain("four parts", en["Guide.yourdata.Body"], StringComparison.Ordinal);
        Assert.Contains(en["YourData.Tab.Open"], en["Guide.yourdata.Body"], StringComparison.Ordinal);
        Assert.StartsWith(en["YourData.Tab.Open"] + " writes all of it", en["Guide.yourdata.Body"].Split("\n\n")[^1], StringComparison.Ordinal);
        Assert.Contains("all of your data as plain files", en["YourData.Intro"], StringComparison.Ordinal);
        // N3: spoken shots are Windows only.
        Assert.Contains("on Windows, each shot can be read aloud", en["Guide.atrange.Body"], StringComparison.Ordinal);
        Assert.StartsWith("Spoken shots on Windows", en["RangeHands.Detail"], StringComparison.Ordinal);
    }

    /// <summary>N2: the help's paragraphs stay where the older tests look for them (the bundle and the backup
    /// paragraphs at [3] and [4]); the Open data paragraph is the last, in every file.</summary>
    [Fact]
    public void Every_file_has_the_your_data_paragraphs_of_english()
    {
        int n = All["en"]["Guide.yourdata.Body"].Split("\n\n").Length;
        foreach (var (lang, s) in All)
            Assert.True(s["Guide.yourdata.Body"].Split("\n\n").Length == n, $"{lang} Guide.yourdata.Body has not {n} paragraphs");
    }

    // ── GB-06, text part: the key names are tokens, so a rebound key shows as the user has it ───────────────────

    static readonly string[] TokenKeys = ["Guide.tools.Body", "Guide.start.Body", "Guide.lots.Body", "Guide.files.Body"];

    /// <summary>Every file has exactly English's key tokens in these four help pages, each names a KeyMap command, and
    /// no written Ctrl/Strg key is left beside them.</summary>
    [Fact]
    public void The_help_pages_name_keys_by_their_command_in_every_file()
    {
        static string Tokens(string v) => string.Join(",", Regex.Matches(v, @"\{\{key:([^{}\s]+)\}\}").Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal));
        var bad = new List<string>();
        foreach (string k in TokenKeys)
        {
            string want = Tokens(All["en"][k]);
            Assert.NotEqual("", want);
            foreach (string id in want.Split(','))
                if (KeyMap.Command(id) is null) bad.Add($"en {k}: {{{{key:{id}}}}} is not a KeyMap command");
            foreach (var (lang, s) in All)
            {
                if (Tokens(s[k]) != want) bad.Add($"{lang} {k}: tokens {Tokens(s[k])}, English has {want}");
                if (Regex.IsMatch(s[k], @"(?i)\b(Ctrl|Strg|Ctrl\.)\s*\+\s*(Shift\s*\+\s*)?[A-Z0-9]\b")) bad.Add($"{lang} {k} still writes a key: {s[k]}");
            }
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    /// <summary>Guide.inputs.Body belongs to the verify block, not this one.</summary>
    [Fact]
    public void The_tokens_are_in_the_four_pages_the_finding_names()
    {
        Assert.Contains("{{key:pin}}", All["en"]["Guide.tools.Body"], StringComparison.Ordinal);
        Assert.Contains("{{key:compare}}", All["en"]["Guide.tools.Body"], StringComparison.Ordinal);
        foreach (string id in new[] { "open", "new", "canvas", "library", "palette" })
            Assert.Contains("{{key:" + id + "}}", All["en"]["Guide.start.Body"], StringComparison.Ordinal);
        Assert.Contains("{{key:palette}}", All["en"]["Guide.lots.Body"], StringComparison.Ordinal);
        Assert.Contains("{{key:save}}", All["en"]["Guide.files.Body"], StringComparison.Ordinal);
    }

    // ── GB-08, GB-09, F2 fi, F4 nl ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_lane_words_are_the_right_words()
    {
        // "Nálož" is the file's short charge label (Ladder.Charge, the inputs label Review170 pins the heading
        // to), so the glossary keeps it; the gave the manual sheet the same word (it said "Náplň").
        Assert.Equal(All["sk"]["Ladder.Charge"], All["sk"]["Gloss.charge.Term"]);
        Assert.Equal(All["sk"]["Ladder.Charge"], All["sk"]["Manual.Charge"]);
        Assert.StartsWith(All["sk"]["Ladder.Charge"] + " (", All["sk"]["Manual.ColCharge"], StringComparison.Ordinal);
        Assert.Contains("felterne", All["da"]["Jump.ItIsForTheCase"], StringComparison.Ordinal);
        Assert.DoesNotContain("trækkene", All["da"]["Jump.ItIsForTheCase"], StringComparison.Ordinal);
        Assert.Equal("Keski­määräinen säde", All["fi"]["Group.MeanRadius"]);                       // F2 (fi)
        // found by this round's fit run (Access on), not in the audit: "(standardavvik)" broke inside the word on Group
        Assert.Equal("SD (standard\u00ADavvik)", All["nb"]["Group.Sd"]);
        Assert.Equal("Leeg: kruit van de lading", All["nl"]["Manual.PowderHint"]);                      // F4
    }

    // ── A1: ro in the dvs. register, a third time ───────────────────────────────────────────────────────────────

    /// <summary>A1: W4 recorded "ro tu in 28" as fixed while 27 of them were word for word unchanged; this
    /// search (the audit's own) now finds nothing in the whole file.</summary>
    [Fact]
    public void Romanian_never_says_tu()
    {
        var rx = new Regex(@"\b(tale|tău|ta|tine|îți|te|tu)\b", RegexOptions.IgnoreCase);
        var bad = All["ro"].Where(e => rx.IsMatch(e.Value)).Select(e => $"{e.Key}: {rx.Match(e.Value).Value}").ToList();
        Assert.True(bad.Count == 0, string.Join("\n", bad));
        Assert.Contains("Vorbiți", All["ro"]["RangeHands.VoiceOn"], StringComparison.Ordinal);
        Assert.Equal("Adaugă slugul și compară turnarea aleasă cu el", All["ro"]["Cast.AddSlugTip"]);   // one form, as English "Adds … holds" (ro-10)
    }

    // ── A2: help names the canvas as the screen does ────────────────────────────────────────────────────────────

    /// <summary>The stem of each file's Shell.Canvas as it stands in Guide.model.Body (inflected where the grammar asks).</summary>
    static readonly Dictionary<string, string> CanvasStem = new()
    {
        ["af"] = "Werkvlak", ["da"] = "Arbejdsflade", ["de"] = "Arbeitsfläche", ["el"] = "Πάγκο", ["es"] = "Lienzo",
        ["es-419"] = "Lienzo", ["fi"] = "Työtila", ["fr"] = "Atelier", ["hu"] = "Munkalap", ["it"] = "Area di lavoro",
        ["nb"] = "Arbeidsflate", ["nl"] = "Werkvlak", ["pl"] = "Pulpi", ["pt"] = "Tela", ["ro"] = "Atelier", ["sl"] = "Površin",
        ["sv"] = "Arbetsyta",
    };

    /// <summary>The generic help words A2 found, each against its file's Shell.Canvas.</summary>
    static readonly (string Lang, string Key, string Word)[] OldCanvas =
    [
        ("af", "Guide.model.Body", "doek"), ("da", "Guide.model.Body", "lærred"), ("de", "Guide.model.Body", "Zeichenfläche"),
        ("el", "Guide.model.Body", "καμβά"), ("es", "Guide.model.Body", "pantalla principal"), ("es-419", "Guide.model.Body", "pantalla principal"),
        ("fi", "Guide.model.Body", "piirtoalue"), ("fr", "Guide.model.Body", "canevas"), ("hu", "Guide.model.Body", "vásznon"),
        ("it", "Guide.model.Body", "schermata principale"), ("nb", "Guide.model.Body", "lerret"), ("nl", "Guide.model.Body", "canvas"),
        ("pl", "Guide.model.Body", "kanw"), ("pt", "Guide.model.Body", "ecrã principal"), ("sl", "Guide.model.Body", "platn"),
        ("sv", "Guide.model.Body", "ritytan"), ("ro", "Guide.model.Body", "ecranul principal"),
        ("nl", "Guide.yourdata.Body", "canvas"), ("pl", "Guide.yourdata.Body", "płótn"), ("ro", "Guide.yourdata.Body", "pânza"),
    ];

    [Fact]
    public void The_help_names_the_canvas_as_the_screen_does()
    {
        var bad = new List<string>();
        foreach (var (lang, stem) in CanvasStem)
        {
            Assert.StartsWith(stem, All[lang]["Shell.Canvas"], StringComparison.Ordinal);
            if (!All[lang]["Guide.model.Body"].Contains(stem, StringComparison.OrdinalIgnoreCase)) bad.Add($"{lang} Guide.model.Body lacks \"{stem}\"");
        }
        foreach (var (lang, key, word) in OldCanvas)
            if (All[lang][key].Contains(word, StringComparison.OrdinalIgnoreCase)) bad.Add($"{lang} {key} still says \"{word}\"");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    // ── every line of the audit and of the lane, one row each ───────────────────────────────────────────────────

    /// <summary>One row per key a finding changed: language, finding id, key, a wrong text that must not come back in that
    /// key (or empty) and a text of the fix that must stay (or empty). The id is the audit's (de-3, A4 …) or the lane's
    /// (P1-* are the translations of the English of findings 1, 2, 6 and 7).</summary>
    const string Rows = """
de	P1-yourfiles	Guide.yourfiles.Body		Ein gelöschtes Profil bleibt 30 Tage
de	P1-editing	Editing.Intro	Jede Änderung seit	Datenbankänderungen
de	P1-profiles	Privacy.Stored.ProfilesWhat		30 Tage
de	P1-bnp1	Explorer.Trade.Bnp1Foot	Jeder Punkt	ihres eigenen Pulvers
de	P1-yourdata	Guide.yourdata.Body	vier Teilen	Offene Daten schreibt
de	P1-yourdataintro	YourData.Intro		alle Ihre Daten als einfache Dateien
de	P1-atrange	Guide.atrange.Body		Unter Windows
de	P1-rangedetail	RangeHands.Detail		unter Windows
de	de-1	Guide.bench.Body		Sprung zu den Feldern
de	de-2	Guide.model.Body	Zeichenfläche	Arbeitsfläche
de	A3	Guide.atrange.Body	Schießstandtage	Tage am Schießstand
de	A3	Guide.gear.Body	Schießstandtage	Tage am Schießstand
de	de-3	Gloss.jump.Term		Sprung zu den Feldern
de	de-3	Gloss.jump.Text		Sprung-Planer
de	de-4	Gloss.lots.Text	Charge	Postennummer
de	de-5	Ladder.BarrelTimeMs	Geschoss	Laufzeit (BT)
de	de-5	Synth.Bt	Geschoss	Laufzeit (BT)
de	de-5	Batch.Col.BarrelTime	Geschosslaufzeit	Laufzeit BT
de	de-6	Bullets.Intro	der Abstand zu den Feldern aus	Sprung zu den Feldern aus dem
de	de-6	Bullets.NoLoad	den Abstand zu den Feldern	den Sprung zu den Feldern
de	de-7	Bullets.PlanIntro	Geschosslaufzeit	Geschwindigkeit und Laufzeit
de	de-7	Bullets.Col.Time	Geschoss	Laufzeit
de	de-7	Bullets.StepSpoken	Geschosslaufzeit	Laufzeit
de	de-7	Bullets.ModelEstimate	Geschosslaufzeit	Laufzeit
de	de-8	Trust.Summary.NotYet	Geschossmasse	mit Masse und
de	de-8	Trust.Shots.None	Geschossmasse	mit Masse und
de	de-8	Trust.Shots.Some	Geschossmasse	mit Masse und
de	de-9	Guide.bench.Body	nach Chargennummer	nach Postennummer
de	de-10	Guide.model.Body	Hülseninhalt	Hülsenvolumen
de	de-11	Guide.yourfiles.Body		Ringbuchseiten
de	de-11	LibraryTiles.PaperText		Ringbuchseiten
de	de-11	Paper.Intro		Ringbuchseiten
de	de-11	Paper.Binder		Ringbuchseiten
de	de-11	Paper.BinderAction		Ringbuchseiten
de	de-11	Paper.Binder.FileName		Ringbuchseiten
de	de-11	Paper.Binder.Kind	Ordnerseite	Ringbuchseite
de	de-12	Guide.yourfiles.Body	portable Kopie	tragbare Kopie
de	de-13	Bullets.Intro	Engine	Rechenkern
de	de-13	Bullets.PlanIntro	Engine	Rechenkern
de	de-13	Bullets.ShallowNote	Engine	Rechenkern
de	de-14	Equip.Throw.CostHeader	Seed	Startwert {1}
de	de-15	Optics.NoAmmo	kein Los	kein Posten
de	de-16	Optics.TestDetail	gewandert	verschoben
de	de-17	Lessons.lots.Body	Chargen	Zwei Posten
de	de-18	Lessons.fill.Try	Füllung	Ladeverhältnis
de	de-19	Brass.Life.RemindPockets	Zündhütchentasche	Zündglocke
de	de-20	Suppressor.RoundsShort	Schüsse	Patronen:
de	de-20	Suppressor.RoundsN	Schüsse	Patronen:
de	de-21	Find.NewTag		Neues Schlagwort
de	de-22	Trust.Compressed.Title	Verdichtete	Komprimierte
de	de-22	Trust.Compressed.Yes	verdichtet	komprimiert
de	de-23	Season.NotAdvice	Ladungsrat	Ladeberatung
de	de-24	Season.MatchCostNone	(Charge	(Posten
nl	P1-yourfiles	Guide.yourfiles.Body	elke wijziging sinds	Een verwijderd profiel blijft 30 dagen
nl	P1-editing	Editing.Intro	Elke wijziging	Databasewijzigingen
nl	P1-profiles	Privacy.Stored.ProfilesWhat		30 dagen
nl	P1-bnp1	Explorer.Trade.Bnp1Foot	elk punt	haar eigen kruit
nl	P1-yourdata	Guide.yourdata.Body	vier delen	Open gegevens schrijft
nl	P1-yourdataintro	YourData.Intro		al uw gegevens als gewone bestanden
nl	P1-atrange	Guide.atrange.Body		op Windows kan elk schot
nl	P1-rangedetail	RangeHands.Detail		op Windows
nl	nl-1	Guide.model.Body	Patronen in uw	Verbanden in uw
nl	nl-2	Guide.model.Body	op het canvas	op het werkvlak
nl	A2	Guide.yourdata.Body	het canvas	het werkvlak
nl	nl-3	Guide.explorer.Body	eigen pagina met laadinformatie	de veiligheidspagina
nl	nl-4	Guide.explorer.Body	verhoogt de lading tot	verhoogt de kruitlading tot
nl	nl-5	Guide.model.Body	Elk patroon	Elk verband
nl	nl-6	Guide.atrange.Body	temperatuurpatronen	temperatuurverbanden
nl	nl-7	Guide.atrange.Body	een ladder gelezen	een ladingreeks gelezen
nl	nl-7	Guide.model.Body	gemeten ladder	gemeten ladingreeks
nl	nl-8	Gloss.jump.Term	Sprong tot	Sprong naar
nl	nl-9	Transfer.WriteText	schietjournalen	schietdagboeken
nl	nl-10	Calib.FitRunOfBestScore	Fit: run	Aanpassing: berekening
nl	nl-10	Calib.StoppedAfterRuns	runs	berekeningen
nl	nl-12	RangeHands.Full	evenveel schoten als kan	zoveel schoten als er kunnen
nl	nl-13	MoveIn.Detail	Kolbe-kruit en	Kolbe-kruiten
nl	nl-13	MoveIn.Bring.Powders	Kolbe-kruit (	Kolbe-kruiten
nl	nl-13	MoveIn.Done.Copied	Kolbe-kruit:	Kolbe-kruiten
nl	nl-13	MoveIn.Found.Powders	Kolbe-kruit:	Kolbe-kruiten
nl	nl-14	Equip.Upkeep.Left	te gaan	Nog te schieten patronen
nl	nl-15	Lessons.temperature.Body	de motor	de engine
nl	nl-16	Suppressor.ReminderAt	Nog te gaan	Nog te schieten
nl	F4	Manual.PowderHint	het eigen kruit	Leeg: kruit van de lading
nl	de-8	Trust.Summary.NotYet	kogelmassa	met een massa en
nl	de-8	Trust.Shots.None	kogelmassa	met een massa en
nl	de-8	Trust.Shots.Some	kogelmassa	met een massa en
nl	de-10	Guide.model.Body	hulsinhoud	Het hulsvolume
nl	de-14	Equip.Throw.CostHeader	seed	startwaarde {1}
nl	de-18	Lessons.fill.Try	de vulling	laadratio
nl	de-20	Suppressor.RoundsShort	Schoten	Patronen:
nl	de-20	Suppressor.RoundsN	Schoten	Patronen:
nl	de-22	Trust.Compressed.Title	Samengeperste	Samengedrukte
nl	de-22	Trust.Compressed.Yes	samengeperst	samengedrukt
nl	af-17	Trust.Calibration.Bnp1None		standaardwaarde
af	P1-yourfiles	Guide.yourfiles.Body		30 dae lank
af	P1-editing	Editing.Intro	Elke verandering wat	Databasisveranderinge
af	P1-profiles	Privacy.Stored.ProfilesWhat		30 dae
af	P1-bnp1	Explorer.Trade.Bnp1Foot	elke punt van	sy eie kruit
af	P1-yourdata	Guide.yourdata.Body	vier dele	Oop data skryf
af	P1-yourdataintro	YourData.Intro		al jou data as gewone
af	P1-atrange	Guide.atrange.Body		op Windows
af	P1-rangedetail	RangeHands.Detail		op Windows
af	af-1	Guide.gear.Body	die dyse	die matrysse
af	af-1	Equip.Intro	die dyse	die matrysse
af	af-2	Guide.model.Body	op die doek	op die werkvlak
af	af-3	Guide.model.Body	Patrone in jou data	Tendense in jou data
af	A3	Guide.model.Body	Elke patroon	Elke tendens
af	af-4	Cast.Title	Gegote koeëls	Gegote projektiele
af	af-4	Cast.Intro	lot koeëls	lot projektiele
af	af-4	Cast.TileText	gegote koeëls	gegote projektiele
af	af-5	Weather.ModelNote	gelaat loop	bereken word
af	af-6	Guide.bench.Body	Almal drie	Al drie
af	af-7	Profiles.BinIntro	bly gesluit	bly verseël
af	af-7	PrivacyPage.PrintsWhat	profiel met 'n wagwoord gesluit	verseël word
af	af-7	Profiles.SealSlowNote	ingepak en gesluit	ingepak en verseël
af	af-8	Gloss.lots.Text	Een bondel	Een lot van
af	af-9	Guide.yourfiles.Body	na 'n gids met gewone	na 'n vouer met gewone
af	af-9	Transfer.Bad.Path	sy eie gids	sy eie vouer
af	af-10	Transfer.CopyText		leë vouer
af	af-10	Transfer.CopyPick		leë vouer
af	af-10	Portable.Copy.NotEmpty		leë vouer
af	af-10	Portable.Copy.Inside	'n gids buite	'n vouer buite
af	af-10	Portable.ReadOnly	datagids	datavouer
af	af-10	Portable.On	OgiveData-gids	OgiveData-vouer
af	af-11	Paper.Report.Started	Begonne	Begin
af	af-12	Insights.TempIntro	kruitladingte	kruitladings
af	af-13	RangeHands.SpeedTip	die wag en	die wagtyd en
af	af-14	Guide.atrange.Body	temperatuurpatrone	temperatuurtendense
af	af-15	Guide.bench.Body	die gaskontrole	die gascheck
af	af-16	Cost.NotAdvice	laaiadvies	ladingadvies
af	af-17	Trust.Calibration.Bnp1None	dit is 'n beginwaarde.	saadwaarde of
af	af-18	Season.GroupsIntro	skietbaandae	skietdae
af	de-10	Guide.model.Body	dopinhoud	dopvolume
af	de-14	Equip.Throw.CostHeader	seed {1}	saadwaarde {1}
af	de-20	Suppressor.RoundsShort	Skote:	Patrone:
af	de-20	Suppressor.RoundsN	Skote:	Patrone:
af	de-22	Trust.Compressed.Title	Saamgeperste	Saamgedrukte
af	de-22	Trust.Compressed.Yes	saamgepers	saamgedruk
af	nl-8	Gloss.jump.Term	tot by die velde	na die velde
da	P1-yourfiles	Guide.yourfiles.Body		slettet profil bliver
da	P1-yourfiles	Guide.yourfiles.Body		Håndfri skydebane har deres egen
da	P1-editing	Editing.Intro		Håndfri skydebane
da	P1-profiles	Privacy.Stored.ProfilesWhat		slettet profil
da	P1-bnp1	Explorer.Trade.Bnp1Foot	hvert punkt på en linje	sit eget krudts
da	P1-yourdata	Guide.yourdata.Body	fire dele	Åbne data skriver alle
da	P1-yourdataintro	YourData.Intro		almindelige filer
da	P1-atrange	Guide.atrange.Body		på Windows kan hvert skud
da	P1-rangedetail	RangeHands.Detail		på Windows
da	GB-09	Jump.ItIsForTheCase	trækkene	felterne
da	A2	Guide.model.Body	lærredet	arbejdsfladen
da	A3	Guide.gear.Body	Priser er	Omkostninger er
da	A4	Guide.yourfiles.Body	flytbar kopi	bærbar kopi
da	da-3	Season.MatchesCount	Konkurrencer	Stævner
da	da-3	Season.MatchRifle	skydelog	stævnelog
da	da-3	Privacy.Stored.SideWhat	konkurrencer	stævner
da	da-4	Guide.bench.Body	tændhættepartier	fænghættepartier
da	da-5	Gloss.lots.Text	tændhætter	fænghætter
da	da-6	Guide.yourfiles.Body	USB-nøgle	USB-stik
da	da-6	Readme.Portable	USB-nøgle	USB-stik
da	da-7	Equip.Throw.Intro	række kast	doseringer
da	da-7	Equip.Throw.Throws	Kast	Doseringer
da	da-7	Equip.Throw.Count	Kast:	Doseringer:
da	da-7	Equip.Throw.TooFew	to kast	doseringer
da	da-7	Equip.Throw.RunWhat	kastenes	doseringernes
da	da-7	Equip.Throw.RanSpoken	Kast-SD	Doserings-SD
da	da-7	Equip.Throw.CountLabel	Kast	Doseringer
da	da-7	Equip.Action.ThrowerDetail	Vej kast	Vej doseringer
da	da-7	Equip.Throw.StatsCaps	KASTENE	DOSERINGERNE
da	da-8	Lessons.fill.Body	rumvægt	løse massefylde
da	da-8	Gloss.loadratio.Text	rumvægt	løse massefylde
da	da-8	Assist.PcdEmptyOnly	Rumvægt	Løs massefylde
da	da-8	Assist.PcdSortHint	Rumvægt	Løs massefylde
da	da-9	Guide.gear.Body	tændhættelommer	fænghættehuller
da	da-10	Privacy.Stored.SideWhat	indskydninger	nulpunkter
da	da-11	FlatSpots.Method	dets interval	dens interval
da	da-11	FlatSpots.Found	Stykker	Strækninger
da	da-11	FlatSpots.ChartSpoken	Stykker	Strækninger
da	A3	Guide.model.Body	Flade stykker	Flade strækninger
da	da-12	Trust.Burnout.Early	Udbrænding ved	Brændslut ved
nb	P1-yourfiles	Guide.yourfiles.Body		slettet profil blir
nb	P1-yourfiles	Guide.yourfiles.Body		Håndfri skytebane har sin egen
nb	P1-editing	Editing.Intro		Håndfri skytebane
nb	P1-profiles	Privacy.Stored.ProfilesWhat		slettet profil
nb	P1-bnp1	Explorer.Trade.Bnp1Foot	hvert punkt på en linje	sitt eget krutts
nb	P1-yourdata	Guide.yourdata.Body	fire deler	Åpne data skriver alle
nb	P1-yourdataintro	YourData.Intro		vanlige filer
nb	P1-atrange	Guide.atrange.Body		på Windows kan hvert skudd
nb	P1-rangedetail	RangeHands.Detail		på Windows
nb	A2	Guide.model.Body	på lerretet	på arbeidsflaten
nb	A3	Guide.model.Body	Flate partier	Flate områder
nb	A4	Guide.yourfiles.Body	flyttbar kopi	bærbar kopi
nb	A7	Equip.Throw.CostHeader	seed	frø {1}
nb	nb-1	Guide.bench.Body		Rifler-loggen
nb	nb-1	Gloss.cbto.Text		Rifler-loggen
nb	nb-2	Gloss.jump.Text		Rifler-loggen
nb	nb-4	Equip.Throw.CostHeader	Utvalg	Prøver: {0}
nb	nb-5	Lessons.fill.Body	bulktetthet	fylletetthet
nb	nb-5	Gloss.loadratio.Text	bulktettheten	fylletettheten
nb	nb-6	Guide.gear.Body	fenghettelommer	fenghettehull
nb	nb-6	Gloss.primer.Text	fenghettelommen	fenghettehullet
nb	nb-6	Checklists.Starter.Prime1	fenghettelommene	fenghettehullene
nb	nb-7	Checklists.Starter.Prep4	resize	Kalibrer hylsene i full lengde
nb	nb-8	Checklists.Starter.Prime		Setting av fenghetter
nb	nb-9	Guide.gear.Body	hva hvis	hva om
nb	nb-10	Privacy.Stored.SideWhat	nullinger	nullpunkter
nb	da-12	Trust.Burnout.Early	Utbrenning ved	Brennslutt ved
sv	P1-yourfiles	Guide.yourfiles.Body		borttagen profil ligger kvar
sv	P1-yourfiles	Guide.yourfiles.Body		Handsfree skjutbana har sin egen
sv	P1-editing	Editing.Intro		Handsfree skjutbana
sv	P1-profiles	Privacy.Stored.ProfilesWhat		borttagen profil
sv	P1-bnp1	Explorer.Trade.Bnp1Foot	varje punkt på en linje	sitt eget kruts
sv	P1-yourdata	Guide.yourdata.Body	fyra delar	Öppna data skriver alla
sv	P1-yourdataintro	YourData.Intro		vanliga filer
sv	P1-atrange	Guide.atrange.Body		på Windows kan varje skott
sv	P1-rangedetail	RangeHands.Detail		på Windows
sv	A2	Guide.model.Body	på ritytan	på arbetsytan
sv	A4	Guide.yourfiles.Body	flyttbar kopia	bärbar kopia
sv	A7	Equip.Throw.CostHeader	seed	frö {1}
sv	sv-3	GroupStats.FromCentres	ett siktpunkt	någon siktpunkt
sv	sv-4	Cast.SizingNoSlug		pipprop
sv	sv-4	Cast.UnnamedSlug	Piplugg	Pipprop
sv	sv-4	Cast.NewSlug		pipprop
sv	sv-4	Cast.NewSlugName	Piplugg	Pipprop
sv	sv-4	Cast.AddSlug		pipprop
sv	sv-4	Cast.AddSlugTip	pipluggen	pipproppen
sv	sv-4	Cast.DeleteSlug		pipprop
sv	sv-4	Cast.SlugNotRead	pipluggen	pipproppen
sv	sv-5	Optics.Intro	sin ammunitionsparti	sitt ammunitionsparti
sv	sv-6	Guide.model.Body	Andra åsikt kör	Andra åsikten kör
sv	sv-7	Guide.gear.Body	vad om	tänk om
sv	sv-8	Privacy.Stored.SideWhat	nollställningar	nollpunkter
sv	sv-9	Screens.Tile.Nodes	Piptid	Pipfärdstid
sv	sv-10	FlatSpots.ColRead	Utfall	Avläsning
sv	da-12	Trust.Burnout.Early	Urbrinning	Brinnslut vid
ro	A1	Match.Intro	Concursurile tale	Concursurile dvs.
ro	A1	Match.TileText	Concursurile tale	Concursurile dvs.
ro	A1	Match.DisciplineHint	numești tu	numiți dvs.
ro	A1	Match.LotNameHint	Numele tău	Numele dvs.
ro	A1	Match.ResultsNote	scrise de tine	scrise de dvs.
ro	A1	Trust.Detail		focurile dvs.
ro	A1	Trust.Intro		focurile dvs.
ro	A1	Trust.NotAdvice		focurile dvs.
ro	A1	Trust.Level.Backed		focurile dvs.
ro	A1	Trust.Level.Partly		focurile dvs.
ro	A1	Trust.Level.NotYet		focurile dvs.
ro	A1	Trust.Chip.Backed		focurile dvs.
ro	A1	Trust.Summary.Backed	Focurile tale	Focurile dvs.
ro	A1	Trust.Shots.Title	Focurile tale	Focurile dvs.
ro	A1	Trust.Distance.Title	încărcăturile tale	încărcăturile dvs.
ro	A1	Trust.Distance.Between		măsurată a dvs.
ro	A1	Trust.Distance.Above		măsurată a dvs.
ro	A1	Trust.Distance.Below		măsurată a dvs.
ro	A1	Trust.Distance.Gap	încărcăturile tale	încărcăturile dvs.
ro	A1	Trust.Agree.Title	cronograful tău	cronograful dvs.
ro	A1	Trust.Agree.Close	viteza ta	viteza dvs.
ro	A1	Trust.Agree.Slower	viteza ta	viteza dvs.
ro	A1	Trust.Agree.Faster	viteza ta	viteza dvs.
ro	A1	Trust.Agree.NoNumbers		focurile dvs.
ro	A1	Trust.Burnout.Early	Compară 	Comparați
ro	A1	Trust.Calibration.OwnBa	de tine	de dvs.
ro	A1	Trust.Calibration.OwnEntry	introducerea ta	introducerea dvs.
ro	A1	Trust.Calibration.Bnp1None		focurile dvs.
ro	A1	Trust.Calibration.None		focurile dvs.
ro	A1	Guide.model.Body	Susținut de focurile tale	Susținut de focurile dvs.
ro	A1	Library.Sect.Records.Inside	Intrările tale	Intrările dvs.
ro	A1	RangeHands.VoiceOn	Vorbește	Vorbiți
ro	A1	Cast.AddSlugTip	comparați	Adaugă slugul și compară
fr	GB-10	Bullets.Intro	jusqu'aux champs	jusqu'aux cloisons
fr	GB-10	Bullets.LandsAsCaps	AUX CHAMPS	AUX CLOISONS
fr	GB-10	Bullets.LandsAsName		aux cloisons
fr	GB-10	Bullets.LandsAsTip		aux cloisons
fr	GB-10	Bullets.NoLoad	jusqu'aux champs	jusqu'aux cloisons
fr	GB-10	Bullets.NoBarrel		aux cloisons
fr	GB-10	Bullets.NoLands		aux cloisons
fr	GB-10	Bullets.LandsFrom	Champs à	Cloisons à
fr	GB-10	Bullets.Jump		aux cloisons
fr	GB-10	Bullets.IntoLands	les champs	les cloisons
fr	GB-10	Bullets.JumpNeedsCbto	Les champs	Les cloisons
fr	GB-10	Bullets.PlanIntro	les champs	les cloisons
fr	GB-10	Typo.Kind.lands	champs	cloisons
fr	GB-10	Typo.Why.Lands	les champs de	les cloisons de
fr	GB-10	Jump.ItIsForTheCase	des rayures	des cloisons
fr	GB-10	Jump.ThePrimerAloneCanPush	dans les rayures	dans les cloisons
fr	GB-10	Tips.Help.caliber.ps	dans les rayures	dans les cloisons
fr	GB-10	Tips.Help.gun.gjump	avec les rayures	avec les cloisons
fr	GB-10	Assist.PsDescr	dans les rayures	dans les cloisons
fr	GB-10	Gloss.startpressure.Text	dans les rayures	dans les cloisons
fr	GB-10	Lessons.seating.Body	commencent les rayures	commencent les cloisons
fr	GB-10	Lessons.model.Body	dans les rayures	dans les cloisons
it	GB-10	Bullets.Intro	fino alla rigatura	fino ai pieni
it	GB-10	Bullets.LandsAsCaps	DALLA RIGATURA	DAI PIENI
it	GB-10	Bullets.LandsAsName		dai pieni
it	GB-10	Bullets.LandsAsTip		dai pieni
it	GB-10	Bullets.NoLoad	fino alla rigatura	fino ai pieni
it	GB-10	Bullets.NoBarrel		dai pieni
it	GB-10	Bullets.NoLands		dai pieni
it	GB-10	Bullets.LandsFrom	Rigatura a	Pieni a
it	GB-10	Bullets.Jump	alla rigatura	ai pieni
it	GB-10	Bullets.IntoLands	Dentro la rigatura	Dentro i pieni
it	GB-10	Bullets.JumpNeedsCbto	La rigatura è stata	I pieni sono stati
it	GB-10	Bullets.PlanIntro	né la rigatura	né i pieni
it	GB-10	Typo.Kind.lands		nei pieni
it	GB-10	Typo.Why.Lands		nei pieni
it	GB-10	Jump.ItIsForTheCase	con le righe	con i pieni
it	GB-10	Jump.ThePrimerAloneCanPush	e sulla rigatura	e sui pieni
it	GB-10	Tips.Help.caliber.ps	nelle rigature	nei pieni
it	GB-10	Tips.Help.gun.gjump	tocca la rigatura	tocca i pieni
it	GB-10	Assist.PsDescr	nelle righe	nei pieni
it	GB-10	Gloss.startpressure.Text		nei pieni
it	GB-10	Lessons.seating.Body	dove inizia la rigatura	dove iniziano i pieni
it	GB-10	Lessons.model.Body	dentro la rigatura	dentro i pieni
ro	GB-10	Bullets.Intro		până la câmpuri
ro	GB-10	Bullets.LandsAsCaps	GHINTURI	CÂMPURI
ro	GB-10	Bullets.LandsAsName		până la câmpuri
ro	GB-10	Bullets.LandsAsTip		până la câmpuri
ro	GB-10	Bullets.NoLoad		până la câmpuri
ro	GB-10	Bullets.NoBarrel		până la câmpuri
ro	GB-10	Bullets.NoLands		până la câmpuri
ro	GB-10	Bullets.LandsFrom	Ghinturi la	Câmpuri la
ro	GB-10	Bullets.Jump		până la câmpuri
ro	GB-10	Bullets.IntoLands	În ghinturi	În câmpuri
ro	GB-10	Bullets.JumpNeedsCbto	Ghinturile	Câmpurile
ro	GB-10	Bullets.PlanIntro	nici ghinturile	nici câmpurile
ro	GB-10	Typo.Kind.lands		în câmpuri
ro	GB-10	Typo.Why.Lands	în ghinturi la	în câmpuri la
ro	GB-10	Jump.ItIsForTheCase	aproape de ghinturi	aproape de câmpuri
ro	GB-10	Jump.ThePrimerAloneCanPush		în câmpuri
ro	GB-10	Tips.Help.caliber.ps		în câmpuri
ro	GB-10	Tips.Help.gun.gjump	atinge ghintuirea	atinge câmpurile
ro	GB-10	Assist.PsDescr		în câmpuri
ro	GB-10	Gloss.startpressure.Text		în câmpuri
ro	GB-10	BarrelPlan.ModelNote		în câmpuri
ro	GB-10	Lessons.seating.Body	unde începe ghintuirea	unde încep câmpurile
ro	GB-10	Lessons.model.Body		în câmpuri
fr	P1-yourfiles	Guide.yourfiles.Body		Un profil supprimé reste 30 jours
fr	P1-editing	Editing.Intro	Chaque modification faite	Tir mains libres
fr	P1-profiles	Privacy.Stored.ProfilesWhat		Un profil supprimé reste ici 30 jours
fr	P1-bnp1	Explorer.Trade.Bnp1Foot	chaque point d'une ligne	de sa propre poudre
fr	P1-yourdata	Guide.yourdata.Body	ont quatre parties	Données ouvertes écrit tout cela
fr	fr-3	Guide.yourdata.Body	journées de stand	journées de tir
fr	A2	Guide.yourdata.Body	fait l'atelier	fait l'Atelier
fr	P1-yourdataintro	YourData.Intro	et sauvegardes datées	toutes vos données en fichiers simples
fr	P1-atrange	Guide.atrange.Body		sous Windows, chaque
fr	P1-rangedetail	RangeHands.Detail		sous Windows
fr	fr-1	Guide.model.Body	canevas	dans l'Atelier
fr	fr-2	Transfer.WriteText	journaux de tir	journaux de stand
fr	fr-2	Transfer.Group.Journals	Journaux de tir	Journaux de stand
fr	fr-4	Weather.Intro	profils de température	tendances de température
fr	fr-5	Brass.Life.DaysToAdd	de stand	de tir
fr	fr-5	Brass.Life.DaysAllIn	de stand	de tir
fr	fr-5	Brass.Life.NoDays	de stand	de tir
fr	fr-5	Brass.Life.AddDaysTip	de stand	de tir
fr	fr-5	Brass.Life.DaysName	de stand	de tir
fr	fr-5	Brass.Life.DaysAdded	de stand	de tir
fr	fr-5	Brass.Life.FromRangeDay	de stand	de tir
fr	fr-6	Trust.Summary.NotYet	Le chargement	La charge n
fr	fr-7	Season.GroupsIntro	journées de stand	journées de tir
fr	fr-8	OpenData.ReadMe	donnée de chargement	donnée de charge
it	P1-yourfiles	Guide.yourfiles.Body		Un profilo eliminato resta su questo computer per 30 giorni
it	P1-editing	Editing.Intro	Ogni modifica fatta	Poligono a mani libere
it	P1-profiles	Privacy.Stored.ProfilesWhat		resta qui per 30 giorni
it	P1-bnp1	Explorer.Trade.Bnp1Foot	ogni punto di una linea	della propria polvere
it	P1-yourdata	Guide.yourdata.Body	hanno quattro parti	Dati aperti scrive tutto questo
it	A2	Guide.yourdata.Body	fa l'area	fa l'Area di lavoro
it	P1-yourdataintro	YourData.Intro	e backup datati	tutti i tuoi dati come file semplici
it	P1-atrange	Guide.atrange.Body		su Windows, ogni colpo
it	P1-rangedetail	RangeHands.Detail		su Windows
it	it-1	Guide.model.Body	Schemi nei	Andamenti nei tuoi dati
it	it-3	Guide.model.Body	schermata principale	dell'Area di lavoro
it	it-2	Second.ClosestTip	le tue velocità	le sue velocità
it	it-4	Transfer.WriteText	giornali del poligono	diari del poligono
it	it-4	Transfer.Group.Journals	Giornali	Diari del poligono
it	it-5	MoveIn.Skip.Language	“	«{0}»
it	it-6	Lessons.fill.Body	la palla preme	il proiettile preme
it	it-7	Second.Burnout0	Esaurimento	Combustione completa
it	it-8	Suppressor.Intro	le gruppi	i gruppi
it	it-8	Suppressor.OpenLoadNotSaved	le gruppi	i gruppi
it	it-8	Suppressor.LogFirstHitTip	questa gruppo	questo gruppo
it	it-9	Access.Nodes.Doubtful	dubbioso	incerto
ro	P1-yourfiles	Guide.yourfiles.Body		Un profil șters rămâne 30 de zile
ro	ro-1	Guide.yourfiles.Body	Mutare din GMP	Preluare din GMP sau din Gordon
ro	ro-7	Guide.yourfiles.Body	folder	într-un dosar de fișiere
ro	P1-editing	Editing.Intro	Fiecare modificare făcută	Poligon fără mâini
ro	P1-profiles	Privacy.Stored.ProfilesWhat		rămâne aici 30 de zile
ro	P1-bnp1	Explorer.Trade.Bnp1Foot	fiecare punct al unei linii	a propriei pulberi
ro	P1-yourdata	Guide.yourdata.Body	au patru părți	Date deschise scrie toate acestea
ro	ro-3	Guide.yourdata.Body	pânza	face Atelierul
ro	P1-yourdataintro	YourData.Intro	și copii de rezervă datate	toate datele dvs. ca fișiere simple
ro	P1-atrange	Guide.atrange.Body		pe Windows, fiecare foc
ro	ro-6	Guide.atrange.Body	un pedal pot	o pedală poate înregistra
ro	P1-rangedetail	RangeHands.Detail		pe Windows
ro	ro-4	Guide.model.Body	ecranul principal	din Atelier
ro	ro-2	Transfer.IncludeLoads	fișierele încărcare	de încărcătură
ro	ro-2	Transfer.Group.Loads	Fișiere încărcare	de încărcătură
ro	ro-9	Traces.TraceCaps	CURBĂ	ÎNREGISTRARE
ro	ro-11	Second.Burnout0	glonț	parcursul proiectilului
ro	ro-12	Cost.AddsStockTip	Adăugați pachetul	Adaugă pachetul
ro	ro-13	Match.Rifle	Pușca	Arma
ro	ro-13	Match.RifleCaps	PUȘCA	ARMA
ro	ro-13	Match.RifleHint	Pușca	Arma și țeava
ro	ro-13	Match.RifleRounds	pușcă	această armă
ro	ro-15	Suppressor.Intro	pornit	cu amortizor sau fără amortizor
ro	ro-15	Suppressor.NoOpenLoad	pornit	cu amortizor sau fără amortizor
ro	ro-16	Screens.FullScreenTip	pornit și oprit	Activați sau dezactivați
ro	ro-17	Profiles.CopyChosen	Copiere elemente	Copiați elementele alese
ro	ro-18	OpenData.ReadMe	date de încărcare	date de încărcătură
ro	ro-5	Guide.model.Body		focurile dvs.
es	P1-yourfiles	Guide.yourfiles.Body		durante 30 días
es	es-6	Guide.yourfiles.Body	ordenador	este equipo
es	P1-editing	Editing.Intro		Campo de tiro sin manos
es	P1-profiles	Privacy.Stored.ProfilesWhat		durante 30 días
es	P1-bnp1	Explorer.Trade.Bnp1Foot	cada punto de una línea	de su propia pólvora
es	P1-yourdata	Guide.yourdata.Body		Datos abiertos escribe todo
es	es-6	Guide.yourdata.Body	ordenador	este equipo
es	P1-yourdataintro	YourData.Intro		archivos simples
es	P1-atrange	Guide.atrange.Body		en Windows
es	es-1	Guide.atrange.Body	Campo sin manos	Campo de tiro sin manos le deja
es	P1-rangedetail	RangeHands.Detail		en Windows
es	A2	Guide.model.Body	pantalla principal	del Lienzo
es	es-2	Second.Burnout0	Agotamiento	Combustión completa
es	es-3	Suppressor.RifleHint	en la que	en el que va
es	es-4	PrivacyPage.OpenInWhat	diarios de campo	diarios de tiro
es	es-4	PrivacyPage.OpenOutWhat	diarios de campo	diarios de tiro
es	es-5	Insights.ThinRule	una dosis	carga de pólvora disparadas
es	es-7	GroupStats.Intro	como un objetivo	como un blanco
es	es-7	GroupStats.ChartSpoken	Objetivo de escalera	Blanco de escalera
es	es-7	GroupStats.ModeLadder	Objetivo de escalera	Blanco de escalera
es	es-7	GroupStats.Detail	como objetivo	como blanco
es	es-7	FlatSpots.ShowOnLadder	objetivo de escalera	blanco de escalera
es	es-7	FlatSpots.ShowOnLadderTip	objetivo de escalera	blanco de escalera
es	es-8	Brass.Life.DaysToAdd		Días
es	es-8	Brass.Life.DaysAllIn		día
es	es-8	Brass.Life.NoDays		día
es	es-8	Brass.Life.AddDaysTip		día
es	es-8	Brass.Life.DaysName		Días
es	es-8	Brass.Life.DaysAdded		día
es	es-8	Brass.Life.FromRangeDay		día
es	es-8	Library.Sect.Range.Inside		Días
es	es-9	Cost.WhatIfNote	la dosis	la carga de pólvora sigue
es-419	P1-yourfiles	Guide.yourfiles.Body		durante 30 días
es-419	P1-editing	Editing.Intro		Campo de tiro sin manos
es-419	P1-profiles	Privacy.Stored.ProfilesWhat		durante 30 días
es-419	P1-bnp1	Explorer.Trade.Bnp1Foot	cada punto de una línea	de su propia pólvora
es-419	P1-yourdata	Guide.yourdata.Body		Datos abiertos escribe todo
es-419	P1-yourdataintro	YourData.Intro		archivos simples
es-419	P1-atrange	Guide.atrange.Body		en Windows
es-419	es-1	Guide.atrange.Body	Campo sin manos	Campo de tiro sin manos le deja
es-419	A3	Guide.atrange.Body	Los días de tiro	Los días en el campo de tiro
es-419	P1-rangedetail	RangeHands.Detail		en Windows
es-419	A2	Guide.model.Body	pantalla principal	del Lienzo
es-419	es-2	Second.Burnout0	Agotamiento	Combustión completa
es-419	es-3	Suppressor.RifleHint	en la que	en el que va
es-419	es-4	PrivacyPage.OpenInWhat	diarios de campo	diarios de tiro
es-419	es-4	PrivacyPage.OpenOutWhat	diarios de campo	diarios de tiro
es-419	es-5	Insights.ThinRule	una dosis	carga de pólvora disparadas
es-419	es-7	GroupStats.Intro	como un objetivo	como un blanco
es-419	es-7	GroupStats.ChartSpoken	Objetivo de escalera	Blanco de escalera
es-419	es-7	GroupStats.ModeLadder	Objetivo de escalera	Blanco de escalera
es-419	es-7	GroupStats.Detail	como objetivo	como blanco
es-419	es-7	FlatSpots.ShowOnLadder	objetivo de escalera	blanco de escalera
es-419	es-7	FlatSpots.ShowOnLadderTip	objetivo de escalera	blanco de escalera
es-419	es-9	Cost.WhatIfNote	la dosis	la carga de pólvora sigue
es-419	es-419-1	Guide.lots.Body	pistón	un fulminante
es-419	es-419-2	Shell.PrefsDamaged0	archivo de configuración	archivo de ajustes
es-419	es-419-2	Shell.PrefsUnreadable	archivo de configuración	archivo de ajustes
es-419	es-419-3	Lessons.StepsHint	puntero	con el mouse
es-419	es-419-4	Lessons.fill.Look	juntas	Observe juntos
es-419	es-419-5	Brass.Life.AddDaysTip	Agregue	Agrega un disparo
es-419	es-419-6	Brass.Life.RemindFirings		Su regla
es-419	es-419-6	Brass.Life.RemindAnneal		Su regla
es-419	es-419-6	Brass.Life.RemindTrim		Su regla
es-419	es-419-7	Find.NewTag		Nueva etiqueta
es-419	es-419-8	YourData.Open.Imported0123	añadidas	guardadas agregadas
pt	P1-yourfiles	Guide.yourfiles.Body		durante 30 dias
pt	pt-2	Guide.yourfiles.Body	ficheiro de mudança	ficheiro de transferência
pt	pt-6	Guide.yourfiles.Body	digitação	erros de escrita
pt	pt-7	Guide.yourfiles.Body	sela os	bloqueia os ficheiros
pt	P1-editing	Editing.Intro		Carreira de tiro sem mãos
pt	P1-profiles	Privacy.Stored.ProfilesWhat		durante 30 dias
pt	P1-bnp1	Explorer.Trade.Bnp1Foot	cada ponto de uma linha	da sua própria pólvora
pt	P1-yourdata	Guide.yourdata.Body		Dados abertos escreve tudo
pt	pt-9	Guide.yourdata.Body	supressor	registos do silenciador
pt	P1-yourdataintro	YourData.Intro		ficheiros simples
pt	P1-atrange	Guide.atrange.Body		em Windows
pt	pt-5	Guide.atrange.Body	ficha de tiro	cartão de tiro
pt	P1-rangedetail	RangeHands.Detail		em Windows
pt	A2	Guide.model.Body	ecrã principal	da Tela
pt	pt-1	Guide.bench.Body	moldes de cano	slugs do cano
pt	pt-3	Cast.Intro	moldes de cano	slugs do cano
pt	pt-4	Profiles.DeleteKeptText	cópia de reserva	cópia de segurança
pt	pt-8	Transfer.WriteText	diários de tiro	diários de carreira de tiro
pt	pt-8	Transfer.Group.Journals	Diários de tiro	Diários de carreira de tiro
pt	pt-10	BarrelPlan.RangeHint	é corrido	é executado
pt	pt-10	BarrelPlan.Shotshell	planificador corre	planificador executa
pt	pt-11	Insights.ThinRule	de uma carga de pólvora	quantidade de pólvora
pt	pt-12	Equip.Throw.Intro		osagens
pt	pt-12	Equip.Throw.Throws		osagens
pt	pt-12	Equip.Throw.Count		osagens
pt	pt-12	Equip.Throw.TooFew		osagens
pt	pt-12	Equip.Throw.RunWhat		osagens
pt	pt-12	Equip.Throw.RanSpoken		osagens
pt	pt-12	Equip.Throw.StatsCaps		DOSAGENS
pt	pt-12	Equip.Throw.CountLabel		osagens
pt	pt-12	Equip.Action.ThrowerDetail		osagens
pt	pt-13	Lessons.seating.Title	assent	encaix
pt	pt-13	Lessons.seating.Body	assent	ncaixar
pt	pt-13	Lessons.seating.Try	assent	encaix
pt	pt-14	Suppressor.ReminderDue	em atraso	Limpeza a fazer
pt	pt-15	Cost.LoadGoneNote	dose	carga de pólvora
pt	pt-15	Cost.LadderFromLadder	dose	cargas de pólvora
pt	pt-15	Cost.LadderFromPlan	dose	cargas de pólvora
pt	pt-15	Cost.LadderNone	dose	cargas de pólvora
pt	pt-15	Cost.Charge	Dose	Carga de pólvora
pt	pt-15	Cost.WhatIfNote	a dose	carga de pólvora continua
pt	GB-10	Bullets.Intro	raiado	cheios
pt	GB-10	Bullets.LandsAsCaps	RAIADO	CHEIOS
pt	GB-10	Bullets.LandsAsName	raiado	cheios
pt	GB-10	Bullets.LandsAsTip	raiado	cheios
pt	GB-10	Bullets.NoLoad	raiado	cheios
pt	GB-10	Bullets.NoBarrel	raiado	cheios
pt	GB-10	Bullets.NoLands	raiado	cheios
pt	GB-10	Bullets.LandsFrom	raiado	Cheios a
pt	GB-10	Bullets.Jump	raiado	cheios
pt	GB-10	Bullets.IntoLands	raiado	cheios
pt	GB-10	Bullets.JumpNeedsCbto	raiado	cheios
pt	GB-10	Bullets.PlanIntro	raiado	cheios
pt	GB-10	Typo.Kind.lands	raiado	cheios
pt	GB-10	Typo.Why.Lands	raiado	nos cheios de
pt-br	P1-yourfiles	Guide.yourfiles.Body		por 30 dias
pt-br	pt-br-3	Guide.yourfiles.Body	arquivo de mudança	arquivo de transferência
pt-br	pt-br-4	Guide.yourfiles.Body	Os seus dados	em Seus dados
pt-br	P1-editing	Editing.Intro		Estande sem as mãos
pt-br	P1-profiles	Privacy.Stored.ProfilesWhat		por 30 dias
pt-br	P1-bnp1	Explorer.Trade.Bnp1Foot	cada ponto de uma linha	da sua própria pólvora
pt-br	P1-yourdata	Guide.yourdata.Body		Dados abertos grava tudo
pt-br	P1-yourdataintro	YourData.Intro		arquivos simples
pt-br	P1-atrange	Guide.atrange.Body		no Windows
pt-br	P1-rangedetail	RangeHands.Detail		no Windows
pt-br	A2	Guide.model.Body	tela principal	da Bancada
pt-br	pt-br-2	YourData.Bundle.PartLots0		spoleta
pt-br	pt-br-2	Guide.lots.Body		spoleta
pt-br	pt-br-2	Lots.Detail		spoleta
pt-br	pt-br-2	Lots.Intro		spoleta
pt-br	pt-br-2	Lots.Empty		spoleta
pt-br	pt-br-2	Lots.ListName		spoleta
pt-br	pt-br-2	Lots.NewPrimerLot		spoleta
pt-br	pt-br-2	Lots.PrimerLot		spoleta
pt-br	pt-br-2	Lots.Primer		spoleta
pt-br	pt-br-2	Lots.PrimersCaps		SPOLETA
pt-br	pt-br-2	Lots.Primers		spoleta
pt-br	pt-br-2	Lots.OpenLoadStrings		spoleta
pt-br	pt-br-2	Lots.PrimerLotOf		spoleta
pt-br	pt-br-1	Guide.bench.Body		spoleta
pt-br	pt-br-2	Gloss.lots.Text		spoleta
pt-br	es-4	PrivacyPage.OpenInWhat	diários de estande	diários de tiro
pt-br	es-4	PrivacyPage.OpenOutWhat	diários de estande	diários de tiro
pt-br	es-9	Cost.WhatIfNote	a dose	carga de pólvora continua
pt-br	es-419-7	Find.NewTag		Nova etiqueta
pt-br	pt-br-5	LibraryTiles.MoveInText	definições	configurações
pt-br	pt-br-5	LibraryTiles.BarrelNoLoad	noutros	em outros
pt-br	pt-br-6	Transfer.CopyText	uma no pen	em um pen drive
pt-br	pt-br-7	Portable.StartProblem0	no lugar	em vez disso
pt-br	pt-br-8	Insights.ThinRule	de uma carga de pólvora	peso de pólvora
pt-br	pt-br-9	Second.Burnout0	Queima total	Fim da queima
fi	P1-yourfiles	Guide.yourfiles.Body		pysyy tällä tietokoneella 30 päivää
fi	P1-yourfiles	Guide.yourfiles.Body		Käsivapaa ampumarata pitävät omaa kirjaansa
fi	fi-4	Guide.yourfiles.Body	siirrettävän	kannettavan kopion
fi	P1-editing	Editing.Intro		Käsivapaa ampumarata pitävät omaa kirjaansa
fi	P1-profiles	Privacy.Stored.ProfilesWhat		Poistettu profiili pysyy täällä 30 päivää
fi	P1-bnp1	Explorer.Trade.Bnp1Foot	viivan jokainen piste	jokainen viiva käyttää oman ruutinsa
fi	P1-yourdata	Guide.yourdata.Body	neljästä osasta	Avoimet tiedot kirjoittaa kaiken yhteen kansioon
fi	P1-yourdataintro	YourData.Intro		kaikki tietosi tavallisina tiedostoina
fi	P1-atrange	Guide.atrange.Body		Windowsissa jokaisen laukauksen voi lukea ääneen
fi	fi-1	Guide.atrange.Body	lentoratakortti	ammuntakortti
fi	fi-2	Guide.atrange.Body	muistiinpanoilla	suunnitelmilla
fi	P1-rangedetail	RangeHands.Detail		Puhutut laukaukset Windowsissa
fi	A2	Guide.model.Body	piirtoalueella	työtilassa
fi	fi-3	Guide.bench.Body	nallieräsi	sytytineräsi
fi	fi-3	Guide.gear.Body	nallipesät	sytytinpesät
fi	fi-3	Gloss.lots.Text	nalli	sytytinerät
fi	fi-5	Insights.ThinRule	eri lämpötiloissa	lämpötilaerolla
fi	fi-6	Paper.ReportActionDetail	paineen merkit	painemerkit
fi	fi-7	Lessons.fill.Body	tilavuustiheys	irtotiheydestä
fi	fi-8	Traces.TrendCaps	KEHITYS	TRENDI
fi	fi-8	Traces.TrendNeedsTwo	kehityksen	trendin
fi	fi-8	Traces.TrendNoRun	kehitystä	trendiä
fi	fi-9	Second.Burnout0	palaminen	Palamisen päättyminen
fi	fi-10	Brass.Life.PocketCaps	NALLIPESÄT	SYTYTINPESÄT
fi	fi-10	Brass.Life.DateHelp	hehkutukset, pesämuistiinpanot	sytytinpesämuistiinpanot
fi	fi-10	Brass.Life.RuleLoose	pesämuistiinpano	sytytinpesän muistiinpano
fi	fi-11	FlatSpots.Detail	tikka	portaik
fi	fi-11	FlatSpots.Intro	tikka	portaik
fi	fi-11	FlatSpots.ShowOnLadder	tikka	portaik
fi	fi-11	FlatSpots.ShowOnLadderTip	tikka	portaik
fi	fi-11	FlatSpots.NoSheet	tikka	portaikon nopeudet
fi	fi-11	FlatSpots.StepsIntro	tikka	portaik
fi	fi-11	FlatSpots.CantTell	tikka	portaikon muusta osasta
fi	fi-11	FlatSpots.NoneLess	tikka	portaik
fi	fi-11	FlatSpots.Found	tikka	portaik
fi	fi-11	FlatSpots.LadderNote	tikka	portaik
fi	F2	Group.MeanRadius	Keskimääräinen	Keski­määräinen
hu	P1-yourfiles	Guide.yourfiles.Body		30 napig ezen a számítógépen marad
hu	P1-yourfiles	Guide.yourfiles.Body		Kézmentes lőtér a saját nyilvántartását vezeti
hu	P1-editing	Editing.Intro		Kézmentes lőtér saját nyilvántartást vezet
hu	P1-profiles	Privacy.Stored.ProfilesWhat		A törölt profil itt marad 30 napig
hu	P1-bnp1	Explorer.Trade.Bnp1Foot	magának a töltetnek	a saját lőporának égésisebességét
hu	P1-yourdata	Guide.yourdata.Body	négy részből	A Nyílt adatok mindent egyetlen mappába ír
hu	P1-yourdataintro	YourData.Intro		minden adata sima fájlokként
hu	P1-atrange	Guide.atrange.Body		Windowson minden lövés felolvasható
hu	hu-2	Guide.atrange.Body	röppálya-kártya	lőtábla
hu	hu-3	Guide.atrange.Body	jegyzeteknek	terveknek
hu	P1-rangedetail	RangeHands.Detail		Felolvasott lövések Windowson
hu	A2	Guide.model.Body	vásznon	a munkalapon
hu	hu-13	Guide.model.Body	„Részben”	„Részben alátámasztott”
hu	hu-1	Guide.gear.Body	gyúszegély	gyújtósapka-foglalatok
hu	hu-4	Guide.gear.Body	töltettel töltött	töltettel végzett
hu	hu-5	Typo.NotAdvice	ellenőriztük	ellenőrizték
hu	hu-6	Equip.Throw.CostNote	gyutacs	gyújtósapkák
hu	hu-6	Spreads.Measured.MeasuredBigger	gyújtószerkezet	gyújtósapka
hu	hu-7	Lessons.fill.Body	ömlesztett	halmazsűrűségéből
hu	hu-7	Gloss.loadratio.Text	ömlesztett	halmazsűrűségéből
hu	hu-8	Second.SeededNote	beállítva	kiszámolva
hu	hu-10	Brass.Life.DateHelp	fészek jegyzetek	fészekjegyzetek
hu	hu-10	Brass.Life.PocketsName	fészek jegyzetek	fészekjegyzetek
hu	hu-10	Brass.Life.RemindPockets	fészek jegyzet	fészekjegyzet
hu	hu-10	Brass.Life.RuleLoose	fészek-jegyzet	fészekjegyzet
hu	hu-11	YourData.Open.ImportText01234	Lőgyakorlatok	Lőtéri napok
hu	hu-11	OpenData.ReadMe	lőgyakorlat	lőtéri napok
hu	hu-12	DbChange.NoneChanged	lőszerei	töltényei
el	P1-yourfiles	Guide.yourfiles.Body		μένει σε αυτόν τον υπολογιστή για 30 ημέρες
el	P1-yourfiles	Guide.yourfiles.Body		κρατούν δική τους καταγραφή
el	el-6	Guide.yourfiles.Body	σφραγίζει	κλειδώνει
el	P1-editing	Editing.Intro		κρατούν δική τους καταγραφή
el	P1-profiles	Privacy.Stored.ProfilesWhat		διαγραμμένο προφίλ μένει εδώ για 30 ημέρες
el	P1-bnp1	Explorer.Trade.Bnp1Foot	κάθε σημείο μιας γραμμής	της δικής της πυρίτιδας
el	P1-yourdata	Guide.yourdata.Body	τέσσερα μέρη	Τα Ανοιχτά δεδομένα γράφουν όλα αυτά
el	P1-yourdataintro	YourData.Intro		όλα τα δεδομένα σας ως απλά αρχεία
el	P1-atrange	Guide.atrange.Body		σε Windows, κάθε βολή
el	el-9	Guide.atrange.Body	κάρτα τροχιάς	κάρτα διορθώσεων
el	P1-rangedetail	RangeHands.Detail		βολές σε Windows
el	A2	Guide.model.Body	καμβά	στον πάγκο
el	el-1	Guide.bench.Body	μολυσμού	μολύβδωσης
el	el-2	Guide.gear.Body	πρεσαρίσματος	σύσφιξης στομίου
el	el-3	Guide.bench.Body	καψυλίων	καψυλλίων
el	el-4	Guide.gear.Body	καψουλίου	υποδοχές καψυλλίου
el	el-5	Guide.bench.Body	βάζει τον	βάζουν τον
el	el-7	Gloss.lots.Text	σακί κάλυκες	σακί κάλυκων
el	el-8	Transfer.Detail	cloud	υπολογιστικό νέφος
el	el-8	Transfer.Intro	cloud	υπολογιστικό νέφος
el	el-10	Transfer.TakeTheirs	τα άλλα	του αρχείου
el	el-12	GroupStats.CentreNote	flyer	αποκλίνουσες βολές
el	el-13	GroupStats.SizeSpoken	ακραίο εύρος	ολική διασπορά
el	el-14	Equip.Throw.CostNote	καψύλια	καψύλλια
el	el-15	Optics.LinkOpenLoad	με το ανοιχτή	με την ανοιχτή
el	el-16	Checklists.PowderStepNote	αν το συνδεδεμένη	αν η συνδεδεμένη
el	el-17	Privacy.Stored.SideWhat	σκόπευτρα	διόπτρες
el	el-18	Guide.ifstops.Body	cloud	σε νέφος
el	GB-10	Typo.Kind.lands	ράβδωση	πεδία
el	GB-10	Typo.Why.Lands	ράβδωση	στα πεδία του
el	GB-10	Bullets.Jump	ράβδωση	μέχρι τα πεδία
el	GB-10	Bullets.NoLands	ράβδωση	μέχρι τα πεδία
el	GB-10	Bullets.LandsAsCaps	ΡΑΒΔΩΣΗ	ΠΕΔΙΑ
el	GB-10	Bullets.LandsAsName	ράβδωση	μέχρι τα πεδία
el	GB-10	Bullets.LandsAsTip	ράβδωση	μέχρι τα πεδία
el	GB-10	Bullets.NoBarrel	ράβδωση	μέχρι τα πεδία
el	GB-10	Bullets.NoLoad	ράβδωση	μέχρι τα πεδία
el	GB-10	Bullets.Intro	ράβδωση	μέχρι τα πεδία
el	GB-10	Bullets.LandsFrom	Ράβδωση	Πεδία στα
el	GB-10	Bullets.IntoLands	ράβδωση	στα πεδία
el	GB-10	Bullets.JumpNeedsCbto	Η ράβδωση	Τα πεδία μετρήθηκαν
el	GB-10	Bullets.PlanIntro	ράβδωση	ούτε τα πεδία
cs	P1-yourfiles	Guide.yourfiles.Body		30 dní
cs	P1-editing	Editing.Intro		Střelnice bez rukou
cs	P1-profiles	Privacy.Stored.ProfilesWhat		30 dní
cs	P1-bnp1	Explorer.Trade.Bnp1Foot	samotné laborace	svého prachu
cs	P1-yourdata	Guide.yourdata.Body	čtyři části	Otevřená data
cs	P1-yourdataintro	YourData.Intro		prosté soubory
cs	P1-atrange	Guide.atrange.Body		ve Windows
cs	P1-rangedetail	RangeHands.Detail		ve Windows
cs	cs-1	Guide.bench.Body	z vzdálenosti v deníku	ze vzdálenosti v deníku
cs	cs-2	Guide.gear.Body	Střelecké dny s	Dny na střelnici s
cs	cs-3	Guide.yourfiles.Body	souboru přenosu	přenosovém souboru
cs	cs-4	AutoFit.Help1	doporučuje	navrhuje
cs	cs-5	Entry.InLibrary.projectile	a dávek.	a dávkou.
cs	cs-5	Entry.InLibrary.propellant	a dávek.	a dávkou.
cs	cs-6	Equip.Throw.CostHeader	počáteční hodnota generátoru	semínko {1}
cs	cs-7	Checklists.Starter.Bench2	zastřelovací	kondicionační
cs	cs-8	Lessons.lots.Title		Dávky prachu
cs	cs-9	Lessons.barrel.Try	od o pětinu kratší	hlaveň delší o pětinu
cs	cs-10	Second.MeasuredNote0	náloži	navážce
cs	cs-11	FlatSpots.ChartCaps	A NAVÁŽKA	PROTI NAVÁŽCE
cs	cs-12	Trust.Agree.Title	Model a váš	oproti vašemu
sk	P1-yourfiles	Guide.yourfiles.Body		30 dní
sk	P1-editing	Editing.Intro		Strelnica bez rúk
sk	P1-profiles	Privacy.Stored.ProfilesWhat		30 dní
sk	P1-bnp1	Explorer.Trade.Bnp1Foot	samotnej nálože	svojho prachu
sk	P1-yourdata	Guide.yourdata.Body	štyri časti	Otvorené údaje
sk	P1-yourdataintro	YourData.Intro		obyčajné súbory
sk	P1-atrange	Guide.atrange.Body		vo Windows
sk	P1-rangedetail	RangeHands.Detail		vo Windows
sk	sk-1	Guide.atrange.Body	poznámky a import	plány a import
sk	sk-2	DbChange.Detail		náložiach
sk	sk-2	DbChange.Intro		náloží
sk	sk-2	DbChange.Running		náloží
sk	sk-2	DbChange.AcceptTip		náloží
sk	sk-2	DbChange.NoneChanged		náloží
sk	sk-2	DbChange.Accepted0		náloží
sk	sk-2	DbChange.UndoMissing		náloží
sk	sk-3	Guide.yourfiles.Body		prenosovom súbore
sk	sk-4	AutoFit.Help1	odporúča	navrhuje
sk	sk-5	Equip.Throw.CostHeader	seed	semienko
sk	sk-6	Lessons.model.Body	žliabkovania	drážkovania
sk	sk-7	Weather.DensityNeedsStation		mieste streľby
sk	sk-7	Weather.DensityNeedsAir		mieste streľby
sk	sk-8	Suppressor.RifleHint	nasadený nasadený	nasadený
sk	sk-9	FlatSpots.Detail		náplne
sk	sk-9	FlatSpots.Intro		náplne
sk	sk-9	FlatSpots.ShowOnLadderTip		náplne
sk	sk-9	FlatSpots.SheetTitle		náplne
sk	sk-9	FlatSpots.StepsIntro		náplne
sk	sk-9	FlatSpots.NoneLess	náplňi	náplni
sk	cs-12	Trust.Agree.Title	Model a váš	oproti vášmu
pl	P1-yourfiles	Guide.yourfiles.Body		30 dni
pl	P1-editing	Editing.Intro		Strzelnica bez rąk
pl	P1-profiles	Privacy.Stored.ProfilesWhat		30 dni
pl	P1-bnp1	Explorer.Trade.Bnp1Foot	samej elaboracji	własnego prochu
pl	P1-yourdata	Guide.yourdata.Body	cztery części	Otwarte dane
pl	P1-yourdataintro	YourData.Intro		zwykłe pliki
pl	P1-atrange	Guide.atrange.Body		w Windows
pl	P1-rangedetail	RangeHands.Detail		w Windows
pl	pl-1	Guide.atrange.Body	notatki i import	plany i import
pl	pl-2	Guide.yourdata.Body	robi to płótno	robi to Pulpit
pl	pl-2	Guide.model.Body	kanwie	Pulpicie
pl	pl-3	Guide.model.Body	na kanwie	na Pulpicie
pl	pl-4	Transfer.PasswordNote	każdy z pendrive	każdy, kto ma pendrive
pl	pl-5	Transfer.Detail	na pendrive niesie	na pendrivie
pl	pl-5	Transfer.Intro	na pendrive:	na pendrivie:
pl	pl-6	Guide.yourfiles.Body	hasło zamyka	hasło blokuje
pl	pl-7	Transfer.WriteText	rekordy używanego	zapisy używanego
pl	pl-8	Guide.bench.Body	Chrono vs Sym	Chrono vs Sim
pl	pl-9	Transfer.TakeTheirs	Weź tamto	Weź z pliku
pl	pl-10	Transfer.Group.Other	Pozostałe rekordy	Pozostałe zapisy
pl	pl-11	Portable.Note	wyjmuj pendrive,	pendrive'a,
pl	pl-12	Readme.Open	jego plik	jej plik
pl	pl-13	Guide.gear.Body	(gry ×	(grejny ×
pl	pl-14	Optics.Turrets		znos w klikach
pl	pl-14	Optics.ShiftRight		znos w klikach
pl	pl-14	Optics.ShiftRightClicks		znos w klikach
pl	pl-14	Optics.ShiftRightAngle		znos w klikach
pl	pl-15	Weather.DensityNeedsStation	stacji pogodowej	na stanowisku
pl	pl-15	Weather.DensityNeedsAir	stacji pogodowej	na stanowisku
pl	pl-16	OpenData.ReadMe	twoje	Twoje pliki elaboracji
pl	pl-17	Screens.NoLoad	za nim	za nią
sl	P1-yourfiles	Guide.yourfiles.Body	vsako spremembo	Izbrisan profil ostane
sl	P1-editing	Editing.Intro	Vse spremembe	z lastnimi zapisi
sl	P1-profiles	Privacy.Stored.ProfilesWhat		Izbrisan profil ostane tukaj 30 dni
sl	P1-bnp1	Explorer.Trade.Bnp1Foot	točka črte	svojega smodnika
sl	P1-yourdata	Guide.yourdata.Body	štiri dele	Odprti podatki vse zapišejo
sl	P1-yourdataintro	YourData.Intro		vsi vaši podatki kot navadne datoteke
sl	P1-atrange	Guide.atrange.Body		v sistemu Windows je vsak strel
sl	P1-rangedetail	RangeHands.Detail		v sistemu Windows
sl	A2	Guide.model.Body	platnu	na površini
sl	A4	Guide.yourfiles.Body	za premik	datoteki za prenos
sl	A5	Guide.atrange.Body	opombe in uvoz	načrti
sl	A6	Guide.atrange.Body	kartica poti	strelska tabela
sl	sl-1	Guide.atrange.Body	opombe in uvoz	načrti in uvoz
sl	sl-2	Guide.bench.Body	vsedanja	globin vstavitve
sl	sl-3	Guide.model.Body	izmerjeno lestev	izmerjeno lestvico
sl	sl-4	Gloss.jump.Text	vsedanja	dolžine vstavitve
sl	sl-8	Transfer.NothingChosen	prinos	za prenos
sl	sl-10	Transfer.Intro		za prenos
sl	sl-10	Transfer.WriteText		za prenos
sl	sl-10	Transfer.PasswordNote		za prenos
sl	sl-10	Transfer.Write		za prenos
sl	sl-10	Transfer.Kind		za prenos
sl	sl-10	Transfer.Written0		za prenos
sl	sl-10	Transfer.OpenText		za prenos
sl	sl-10	Transfer.Open		za prenos
sl	sl-10	Transfer.Needed		za prenos
sl	sl-10	Transfer.Bad.TooBig		za prenos
sl	sl-10	Transfer.Bad.TooMany		za prenos
sl	sl-10	Transfer.Bad.Path		za prenos
sl	sl-10	Transfer.Bad.Hash		za prenos
sl	sl-10	Transfer.Bad.Json		za prenos
sl	sl-10	Transfer.Bad.Newer		za prenos
sl	sl-10	Transfer.Bad.Damaged		za prenos
sl	sl-10	Transfer.Bad.Unreadable		za prenos
sl	sl-10	Transfer.From0		za prenos
sl	sl-10	Transfer.Values01		za prenos
sl	sl-10	Transfer.NothingDiffers		za prenos
sl	sl-11	Lots.OffsetLine	nizi:	serije strelov
sl	sl-11	Lots.CheckIntro	niz na	serijo strelov
sl	sl-11	Lots.ResultOffset	nizi:	serije strelov
sl	sl-11	Lots.OtherInLoad	njeni nizi	serije strelov
sl	sl-12	Optics.PlainNote	Ni nasvet za	Ni nasveta
sl	sl-13	Profiles.DeleteText	bo izbrisano	bo izbrisan
hr	P1-yourfiles	Guide.yourfiles.Body	navodi svaku promjenu	Izbrisani profil ostaje
hr	P1-editing	Editing.Intro	Svaka promjena koju	s vlastitim zapisima
hr	P1-profiles	Privacy.Stored.ProfilesWhat		Izbrisani profil ostaje ovdje 30 dana
hr	P1-bnp1	Explorer.Trade.Bnp1Foot	točka linije	vlastitog baruta
hr	P1-yourdata	Guide.yourdata.Body	četiri dijela	Otvoreni podaci sve zapisuju
hr	P1-yourdataintro	YourData.Intro		svi vaši podaci kao obične datoteke
hr	P1-atrange	Guide.atrange.Body		u sustavu Windows svaki se hitac
hr	P1-rangedetail	RangeHands.Detail		u sustavu Windows
hr	A5	Guide.atrange.Body	bilješke i uvozi	planovi i uvozi
hr	A6	Guide.atrange.Body	kartica putanje	strijelna tablica
hr	A4	Guide.yourfiles.Body	za premještanje	datoteci za prijenos
hr	hr-2	Guide.model.Body	po baru,	po barutu
hr	hr-4	Guide.model.Body	Obujam čahure	Volumen čahure
hr	hr-6	Transfer.UndoPartly	napravljena prvo	napravljena prije toga,
hr	hr-7	Guide.yourdata.Body	na strelištu	dani na streljani
hr	hr-7	Guide.files.Body	na strelištu	dani na streljani
hr	hr-8	Lots.OffsetLine	nizovi	serij
hr	hr-8	Lots.CheckIntro	unesite niz	serij
hr	hr-8	Lots.ResultOffset	nizovi	serij
hr	hr-8	Lots.OtherInLoad	nizovi	serij
hr	hr-9	Suppressor.LeftOutNoScale	slike ni	slike ili
hr	hr-11	Transfer.WriteCaps	ponesite sa sobom	PONESITE SA SOBOM
ru	P1-yourfiles	Guide.yourfiles.Body	каждое изменение	Удалённый профиль остаётся
ru	P1-editing	Editing.Intro	Все изменения	со своими записями
ru	P1-profiles	Privacy.Stored.ProfilesWhat		Удалённый профиль остаётся здесь 30 дней
ru	P1-bnp1	Explorer.Trade.Bnp1Foot	каждая точка линии	своего пороха
ru	P1-yourdata	Guide.yourdata.Body	четырёх частей	«Открытые данные» записывают
ru	P1-yourdataintro	YourData.Intro		все ваши данные в виде простых файлов
ru	P1-atrange	Guide.atrange.Body		в Windows каждый выстрел
ru	P1-rangedetail	RangeHands.Detail		в Windows
ru	A4	Guide.yourfiles.Body	переносную копию	портативную копию
ru	ru-2	Guide.yourdata.Body	снаряжение для стрельбы	оборудование
ru	ru-3	Guide.model.Body	Ёмкость гильзы	Объём гильзы
ru	ru-4	Transfer.TakeTheirs	чужое	Взять из файла
ru	ru-5	Guide.bench.Body	через Хроно и симуляция	«Хроно и симуляция»
ru	ru-6	Guide.yourdata.Body	списки проверки	чек-листы
ru	ru-7	Guide.yourdata.Body	выстрелы хронографа	серии хронографа
ru	ru-8	RangeHands.RefuseShortcut		Нажмите другую клавишу.
ru	ru-9	Suppressor.Rounds	Патроны	Выстрелы
ru	ru-11	Profiles.PasswordIntro	профиль закрыт	профиль запечатан
uk	P1-yourfiles	Guide.yourfiles.Body	кожну зміну від	Видалений профіль лишається
uk	P1-editing	Editing.Intro	Усі зміни	зі своїми записами
uk	P1-profiles	Privacy.Stored.ProfilesWhat		Видалений профіль лишається тут 30 днів
uk	P1-bnp1	Explorer.Trade.Bnp1Foot	точка лінії	власного пороху
uk	P1-yourdata	Guide.yourdata.Body	чотирьох частин	«Відкриті дані» записують
uk	P1-yourdataintro	YourData.Intro		всі ваші дані у вигляді простих файлів
uk	P1-atrange	Guide.atrange.Body		у Windows кожен постріл
uk	P1-rangedetail	RangeHands.Detail		у Windows
uk	A4	Guide.yourfiles.Body	переносну копію	портативну копію
uk	ru-3	Guide.model.Body	Місткість гільзи	Об'єм гільзи
uk	ru-4	Transfer.TakeTheirs	чуже	Взяти з файлу
uk	ru-5	Guide.bench.Body	через Хронограф і моделювання	«Хронограф і моделювання»
uk	ru-6	Guide.yourdata.Body	списки перевірки	чек-листи
uk	ru-7	Guide.yourdata.Body	постріли хронографа	серії хронографа
uk	ru-11	Profiles.PasswordIntro	профіль закритий	профіль запечатаний
uk	uk-1	Guide.model.Body	аркуш заряду	одну виміряну драбину
uk	uk-2	LibraryTiles.MoveInText	параметри	налаштування
ja	P1-yourfiles	Guide.yourfiles.Body		30 日間このコンピューターに残り
ja	P1-yourfiles	Guide.yourfiles.Body	起動後のすべての変更	「ハンズフリー射撃場」は独自の記録を持ち
ja	P1-editing	Editing.Intro	すべての変更	独自の記録を持つシート
ja	P1-editing	Editing.Intro		ハンズフリー射撃場は独自の記録
ja	P1-profiles	Privacy.Stored.ProfilesWhat		30 日間ここに残り
ja	P1-bnp1	Explorer.Trade.Bnp1Foot	線の各点	各線は自分の火薬の燃焼速度
ja	P1-yourdata	Guide.yourdata.Body	4 つの部分	5 つの部分
ja	P1-yourdata	Guide.yourdata.Body		バックアップ、オープンデータです
ja	P1-yourdata	Guide.yourdata.Body		通常のファイルとして 1 つのフォルダー
ja	P1-yourdataintro	YourData.Intro		プレーンなファイル
ja	P1-atrange	Guide.atrange.Body		Windows では
ja	P1-rangedetail	RangeHands.Detail		Windows での
ja	A8	AutoFit.Help1	おすすめ	提案する
ja	ja-1	Transfer.WriteText	レコード	プロファイルの記録
ja	ja-1	Transfer.WriteText	射撃日誌	射撃場ジャーナル
ja	ja-1	Transfer.Group.Journals	射撃日誌	射撃場ジャーナル
ja	ja-1	Transfer.OpenText	レコード	記録ごとに
ja	ja-1	Transfer.Group.Other	レコード	その他の記録
ja	ja-1	Transfer.Unanswered	レコード	変更された記録
ja	ja-2	Profiles.BringBack	元に戻す	復元
ja	ja-2	Profiles.BringBackOne	元に戻す	プロファイルを復元
ja	ja-2	Profiles.BroughtBack	元に戻し	復元しました
ja	ja-3	GroupStats.SizeSpoken	最大散布幅	エクストリームスプレッド
ja	ja-3	GroupStats.LadderSpoken	最大散布幅	エクストリームスプレッド
ja	ja-4	WhatIf.LeaveText	取り消しステップ	元に戻す 1 回分
ja	ja-4	WhatIf.KeepTip	取り消しステップ	元に戻す 1 回分
ja	ja-5	Checklists.Starter.Bench3	圧力の兆候	圧力サイン
ja	ja-6	Suppressor.Counts	ショット あり	サプレッサーあり
ja	ja-7	Season.MatchRifle	マッチログ	試合ログ
ja	ja-7	Season.MatchRifle	マッチ {2}	試合 {2}
ja	ja-7	Season.MatchesCount	マッチ	試合: {0}
ko	P1-yourfiles	Guide.yourfiles.Body		30일 동안 이 컴퓨터에 남아
ko	P1-yourfiles	Guide.yourfiles.Body	한 모든 변경	각자 기록을 가진 시트
ko	P1-yourfiles	Guide.yourfiles.Body		'핸즈프리 사격장'은 각자 기록을
ko	P1-editing	Editing.Intro	한 모든 변경	각자 기록을 가진 시트
ko	P1-editing	Editing.Intro		핸즈프리 사격장은 각자 기록을
ko	P1-profiles	Privacy.Stored.ProfilesWhat		30일 동안 남아
ko	P1-bnp1	Explorer.Trade.Bnp1Foot	선의 각 점	각 선은 자기 화약
ko	P1-yourdata	Guide.yourdata.Body	네 부분	다섯 부분
ko	P1-yourdata	Guide.yourdata.Body		백업, 열린 데이터입니다
ko	P1-yourdata	Guide.yourdata.Body		일반 파일 폴더 하나에 씁니다
ko	P1-yourdataintro	YourData.Intro		일반 파일로 된 모든 데이터
ko	P1-atrange	Guide.atrange.Body		Windows에서는
ko	P1-rangedetail	RangeHands.Detail		Windows에서
ko	ko-1	YourData.Bundle.PartLots0		뇌관
ko	ko-1	Lots.Detail		뇌관
ko	ko-1	Lots.Intro		뇌관
ko	ko-1	Lots.Empty		뇌관
ko	ko-1	Lots.ListName		뇌관
ko	ko-1	Lots.NewPrimerLot		뇌관
ko	ko-1	Lots.PrimerLot		뇌관
ko	ko-1	Lots.Primer		뇌관
ko	ko-1	Lots.PrimersCaps		뇌관
ko	ko-1	Lots.Primers		뇌관
ko	ko-1	Lots.OpenLoadStrings		뇌관
ko	ko-1	Lots.PrimerLotOf		뇌관
ko	ko-1	Brass.Life.ActionDetail		뇌관
ko	ko-1	Brass.Life.PocketCaps		뇌관
ko	ko-1	Brass.Life.FeelName		뇌관
ko	ko-1	Brass.Life.PocketsName		뇌관
ko	ko-1	Brass.Life.RemindPockets		뇌관
ko	ko-1	Guide.bench.Body		뇌관
ko	ko-1	Guide.gear.Body		뇌관
ko	ko-1	Gloss.lots.Text		뇌관
ko	ko-2	Readme.Open		로드 데이터
ko	ko-2	Shell.CrashNotice		로드 데이터
ko	ko-2	Trust.NotAdvice		로드 데이터
ko	ko-3	Guide.yourdata.Body	시합	경기 기록
ko	ko-3	Season.MatchesCount	시합	경기
ko	ko-3	Season.MatchRifle	시합	경기
ko	ko-3	Season.MatchCost	시합	경기
ko	ko-3	Season.MatchCostNone	시합	경기
ko	ko-3	Season.MatchCostPart	시합	경기
ko	ko-4	BarrelPlan.NoMatch	「	“
ko	ko-4	BarrelPlan.NoMatch	」	”
ko	ko-4	BarrelPlan.ManyMatch	「	“
ko	ko-4	BarrelPlan.ManyMatch	」	”
ko	ko-5	Lessons.fill.Body		벌크 밀도
ko	ko-5	Gloss.loadratio.Text		벌크 밀도
ko	ko-5	Assist.PcdEmptyOnly		벌크 밀도
ko	ko-5	Assist.PcdSortHint		벌크 밀도
ko	ko-6	Brass.Life.RetireCaps		로트 폐기
ko	ko-7	Brass.Life.Retire		로트 폐기
ko	ko-7	Brass.Life.RetiredShort		폐기됨
ko	ko-7	Brass.Life.RetiredOn		폐기일
ko	ko-8	Match.ResultLeftUnknown	: 장전한	재장전한 발수
ko	ko-9	Suppressor.Counts	있음 발수	소음기 장착
zh	P1-yourfiles	Guide.yourfiles.Body		保留 30 天
zh	P1-yourfiles	Guide.yourfiles.Body	全部更改	“免提射击场”有各自的记录
zh	P1-editing	Editing.Intro	全部更改	有自己记录的工作表
zh	P1-editing	Editing.Intro		免提射击场有各自的记录
zh	P1-profiles	Privacy.Stored.ProfilesWhat		保留 30 天
zh	P1-bnp1	Explorer.Trade.Bnp1Foot	线上的每个点	每条线都使用其自身火药
zh	P1-yourdata	Guide.yourdata.Body	四部分	五部分
zh	P1-yourdata	Guide.yourdata.Body		“开放数据”
zh	P1-yourdata	Guide.yourdata.Body		开放数据把这一切写入
zh	P1-yourdataintro	YourData.Intro		普通文件形式
zh	P1-atrange	Guide.atrange.Body		在 Windows 上
zh	P1-rangedetail	RangeHands.Detail		Windows 上
zh	zh-1	PrivacyPage.PrintsWhat		档案
zh	zh-1	PrivacyPage.OpenOutWhat		档案
zh	zh-2	Guide.yourfiles.Body		档案
zh	zh-1	Win.Setup.RemoveSettings		档案
zh	zh-1	Readme.Portable		档案
zh	zh-1	Library.Sect.Setup.Inside		档案
zh	zh-3	Measure.Stats.EsSame		测速组
zh	zh-3	Measure.Stats.EsMixed		测速组
zh	zh-3	Import.PlanByString		测速组
zh	zh-3	Import.PlanExtra		测速组
zh	zh-3	Import.PlanTip		测速组
zh	zh-3	Import.PlanFailed		测速组
zh	zh-3	Spreads.Measured.Intro		测速组
zh	zh-3	Spreads.Measured.None		测速组
zh	zh-3	Spreads.Measured.Running		测速组
zh	zh-3	Spreads.Measured.Unsaved		测速组
zh	zh-3	Spreads.Measured.NotWritten		测速组
zh	zh-3	Spreads.Measured.DayPick		测速组
zh	zh-3	Spreads.Measured.FromPick		测速组
zh	zh-3	Spreads.Measured.PlanSeveral		测速组
zh	zh-3	Spreads.Measured.NoDay		测速组
zh	zh-3	Spreads.Measured.PickGone		测速组
zh	zh-3	Spreads.Measured.OnlyOneShot		测速组
zh	zh-3	Spreads.Measured.LoadCharge		测速组
zh	zh-3	Spreads.Measured.EsNote		测速组
zh	zh-3	Spreads.Measured.Spoken		测速组
zh	zh-3	Store.Kind.string-days		测速组
zh	zh-3	YourData.Bundle.Intro		测速组
zh	zh-3	YourData.Bundle.PartStrings0		测速组
zh	zh-3	YourData.Backup.Intro		测速组
zh	zh-3	Gloss.sd.Text		测速组
zh	zh-3	Gloss.es.Text		测速组
zh	zh-3	Guide.workup.Body		测速组
zh	zh-3	Guide.tools.Body		测速组
zh	zh-3	Weather.Detail		测速组
zh	zh-3	Weather.Intro		测速组
zh	zh-3	Weather.TabsName		测速组
zh	zh-3	Weather.TabStrings		测速组
zh	zh-3	Weather.StringListName		测速组
zh	zh-3	Weather.OpenALoad		测速组
zh	zh-3	Weather.NoStrings		测速组
zh	zh-3	Weather.SaveLoadFirst		测速组
zh	zh-3	Weather.TypeOrLog		测速组
zh	zh-3	Weather.Clear		测速组
zh	zh-3	Weather.UsedCaps		测速组
zh	zh-3	Weather.UsedName		测速组
zh	zh-3	Weather.LogNeedsTime		测速组
zh	zh-3	Weather.LogNone		测速组
zh	zh-3	Weather.LogNearest		测速组
zh	zh-3	Weather.PowderAt		测速组
zh	zh-3	Weather.PowderNone		测速组
zh	zh-3	Weather.FromConditions		测速组
zh	zh-3	Weather.DownrangeString		测速组
zh	zh-3	Weather.LogsIntro		测速组
zh	zh-3	Weather.ImportDetail		测速组
zh	zh-3	Weather.DownrangeVelocity		测速组
zh	zh-3	Weather.DownrangeTook		测速组
zh	zh-3	Weather.DownrangeTookSeaLevel		测速组
zh	zh-3	Weather.TileText		测速组
zh	zh-3	Store.Kind.string-conditions		测速组
zh	zh-3	Suppressor.Intro		测速组
zh	zh-3	Suppressor.ShiftHint		测速组
zh	zh-3	Suppressor.RoundsTagged		测速组
zh	zh-3	Suppressor.NoOpenLoad		测速组
zh	zh-3	Suppressor.OpenLoadNotSaved		测速组
zh	zh-3	Suppressor.OpenLoad		测速组
zh	zh-3	Suppressor.TagHelp		测速组
zh	zh-3	Suppressor.StringsName		测速组
zh	zh-3	Suppressor.LogFirstShotTip		测速组
zh	zh-3	Suppressor.VelocityEmpty		测速组
zh	zh-3	Suppressor.LeftOutNoMass		测速组
zh	zh-3	Suppressor.ZeroFirst		测速组
zh	zh-3	Guide.bench.Body		测速组
zh	zh-3	Guide.gear.Body		测速组
zh	zh-3	Guide.atrange.Body		测速组
zh	zh-3	Guide.model.Body		测速组
zh	zh-3	Gloss.lots.Text		测速组
zh	zh-4	Paper.Labels.PerSheet	每张标签数	每张纸的标签数
zh	zh-5	Insights.ThinRule	同一药量	同一装药量
zh	zh-5	Insights.OffsetNone	有药量	装药量和速度
zh	zh-5	Insights.WearIntro	同一药量	同一装药量
zh	zh-5	Insights.TempIntro	相同药量	相同装药量
zh	zh-5	Checklists.StarterTip	不含药量	不含装药量
zh	zh-6	Checklists.Starter.Bench3	压力迹象	压力征兆
zh	zh-6	Paper.ReportActionDetail	压力迹象	压力征兆
zh	zh-6	Paper.Report.Intro	压力迹象	压力征兆
zh	zh-7	Optics.NewScopeDetail	表格	工作表
zh	zh-8	Suppressor.ShotsN	发数	射击数
zh	zh-9	Trust.Distance.Above	） 	）
zh	zh-9	Trust.Distance.Below	） 	）
sk	R77C-GB08	Manual.Charge	Náplň	Nálož
sk	R77C-GB08	Manual.ColCharge	Náplň	Nálož
pl	R77C-help	HelpR77.Transfer.WriteTextPortable	rekordy	zapisy używanego
pt	R77C-help	HelpR77.Transfer.WriteTextPortable		diários de carreira de tiro
pt-br	R77C-help	HelpR77.Transfer.WriteTextPortable	no drive	na unidade
sl	R77C-help	HelpR77.Transfer.WriteTextPortable	prenosno datoteko	datoteko za prenos
ja	R77C-help	HelpR77.Transfer.WriteTextPortable	レコード	プロファイルの記録
ja	R77C-help	HelpR77.Transfer.WriteTextPortable	射撃日誌	射撃場ジャーナル
fr	R77C-help	HelpR77.Transfer.WriteTextPortable	journaux de tir	journaux de stand
it	R77C-help	HelpR77.Transfer.WriteTextPortable	giornali	diari del poligono
nl	R77C-help	HelpR77.Transfer.WriteTextPortable	schietjournalen	schietdagboeken
da	R77C-help	HelpR77.inputs.BoreJump	tændhætte	fænghætten
zh	R77C-help	HelpR77.model.Synth	燃速系数	燃烧系数
zh	R77C-help	HelpR77.model.Synth	目标的药量	目标的装药量
zh	R77C-help	HelpR77.model.Synth	每个药量	每个装药量
el	R77C-old	Brass.Kind.pocket	καψυλίου	καψυλλίου
de	R77C-old	Yours.CanvasTitle	Zeichenfläche	Arbeitsfläche
de	R77C-old	Yours.TodaysLookBack	Zeichenfläche	Arbeitsfläche
de	R77C-old	Yours.ShowTileDetail	Zeichenfläche	Arbeitsfläche
af	R77C-old	Yours.CanvasTitle	doek	werkvlak
af	R77C-old	Yours.TodaysLook	doek	werkvlak
af	R77C-old	Yours.TodaysLookBack	doek	werkvlak
af	R77C-old	Yours.OneTileStays	doek	werkvlak
af	R77C-old	Yours.LayoutsNote	doek	werkvlak
af	R77C-old	Yours.ShowTileDetail	doek	werkvlak
pl	R77C-old	Yours.CanvasTitle	Kanwa	Pulpit
pl	R77C-old	Yours.TodaysLook	kanwa	Pulpit
pl	R77C-old	Yours.TodaysLookBack	Kanwa	Pulpit
pl	R77C-old	Yours.OneTileStays	kanwie	Pulpicie
pl	R77C-old	Yours.LayoutsNote	kanwę	Pulpit
pl	R77C-old	Yours.ShowTileDetail	kanwie	Pulpicie
sl	R77C-old	Measure.Stats.Trend	lestev	lestvico
sl	R77C-old	FlatSpots.NoneLess	lestev	lestvica
sl	R77C-old	FlatSpots.Detail	lestvi 	lestvici
ro	R77C-old	Suppressor.LoadCaps	PORNIT	CU SAU FĂRĂ AMORTIZOR
ro	R77C-old	Suppressor.VelocityHead	pornit	cu amortizor minus fără amortizor
ro	R77C-old	Suppressor.PoiHead	pornit	cu amortizor minus fără amortizor
ro	R77C-old	Suppressor.ZeroOff	oprit	fără amortizor
it	R77C-old	Library.Sect.Records.Inside	schemi	andamenti
da	R77C-old	Trust.Burnout.Middle	Udbrænding	Brændslut ved
da	R77C-old	Trust.Burnout.Late	Udbrænding	Brændslut ved
nb	R77C-old	Trust.Burnout.Middle	Utbrenning	Brennslutt ved
nb	R77C-old	Trust.Burnout.Late	Utbrenning	Brennslutt ved
sv	R77C-old	Trust.Burnout.Middle	Urbrinning	Brinnslut vid
sv	R77C-old	Trust.Burnout.Late	Urbrinning	Brinnslut vid
da	R77C-old	BarrelPlan.Col.Burnout	Udbrænding	Brændslut
da	R77C-old	Second.Burnout0	Udbrænding	Brændslut
nb	R77C-old	BarrelPlan.Col.Burnout	Utbrenning	Brennslutt
nb	R77C-old	Second.Burnout0	Utbrenning	Brennslutt
sv	R77C-old	BarrelPlan.Col.Burnout	Utbränning	Brinnslut
sv	R77C-old	Second.Burnout0	Utbrinning	Brinnslut
""";

    /// <summary>A wrong word a finding replaced all through a file: it is nowhere in that file now.</summary>
    const string FileWide = """
af	af-10	leë gids
de	de-1,de-3	Freiflug
de	de-11	Ordnerseiten
es	es-8	jornada
es-419	es-419-6	Tu regla
fr	GB-10	aux champs
it	GB-10	dalla rigatura
it	GB-10	nella rigatura
ko	ko-5	겉보기 밀도
ko	ko-6,ko-7	사용 종료
ko	ko-2	장전 데이터
ko	ko-1	프라이머
nb	nb-1,nb-2	Rifles-loggen
pl	pl-14	kierunek w klikach
pt	pt-12	escarga
pt-br	pt-br-1,pt-br-2	scorva
ro	A1,ro-14,ro-5	focurile tale
ro	A1	măsurată a ta
ro	GB-10	până la ghinturi
ro	GB-10	în ghintuire
ro	GB-10	în ghinturi
sk	pl-15,sk-7	meteostanici
sk	sk-2	náložíí
sk	sk-9	náplňe
sk	A4,cs-3,sk-3	súbore prenosu
sv	sv-4	piplugg
zh	zh-3	发组
zh	zh-1,zh-2	配置文件
el	R77C-old	καψυλί
el	R77C-old	καψύλι
de	R77C-old	Zeichenfläche
pl	R77C-old	kanw
sl	R77C-old	lestev
da	R77C-old	Udbrænding
sv	R77C-old	Urbrinning
""";

    static IEnumerable<string[]> Table(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r').Split('\t'));

    [Fact]
    public void Every_fixed_line_stays_fixed()
    {
        var bad = new List<string>();
        int n = 0;
        foreach (var c in Table(Rows))
        {
            n++;
            string lang = c[0], id = c[1], key = c[2], gone = c[3], has = c.Length > 4 ? c[4] : "";
            if (!All[lang].TryGetValue(key, out var v)) { bad.Add($"{lang} {id}: no key {key}"); continue; }
            if (gone.Length > 0 && v.Contains(gone, StringComparison.Ordinal)) bad.Add($"{lang} {id} {key}: \"{gone}\" is back");
            if (has.Length > 0 && !v.Contains(has, StringComparison.Ordinal)) bad.Add($"{lang} {id} {key}: lacks \"{has}\"");
        }
        Assert.True(n > 1000, $"only {n} rows");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void A_word_replaced_all_through_a_file_is_nowhere_in_it()
    {
        var bad = new List<string>();
        foreach (var c in Table(FileWide))
            foreach (var (k, v) in All[c[0]])
                if (v.Contains(c[2], StringComparison.Ordinal)) bad.Add($"{c[0]} {c[1]} {k}: \"{c[2]}\"");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }
}
