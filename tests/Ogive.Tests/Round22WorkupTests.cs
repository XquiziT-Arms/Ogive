using System.Text.RegularExpressions;
using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Workup;
using Xunit;
using WorkupStore = Ogive.Core.Store.Workups;

namespace Ogive.Tests;

/// <summary>The Workup guide. The stop rules flag a step from the signs the user logged and from
/// GMP's own pressure check; the logged statistics are GMP's ChargeStats to the last digit; the model estimate is GMP's
/// engine at the step's charge to the last digit; the guide never picks or suggests a charge and every flag says "stop
/// and check"; the logged velocities go into the load as one GMP undo step; workups.json is a side file of its own.</summary>
[Collection("Language")]
public class Round22WorkupTests
{
    static int _copies;

    static LoadSession OpenCopy(string? example = null)
    {
        string path = Path.Combine(TestHome.NewFolder("workup-load"), $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(example ?? GmpLoads.Examples[0]), path);
        return LoadSession.Open(path);
    }

    sealed class Sheet : IDisposable
    {
        public readonly WorkupViewModel Vm = new();
        public readonly SideStore Store;
        public readonly List<string> Said = [], Problems = [];
        public readonly List<WorkupGo> Went = [];
        public LoadSession? Load;
        public List<(string Id, string Title, double[] Charges)> PlanList = [];
        public Sheet(LoadSession? load, UnitSet? units = null, Func<Func<Dictionary<double, Simulation?>>, Task<Dictionary<double, Simulation?>>>? run = null)
        {
            Loc.Use("en");
            Load = load;
            Store = new SideStore(TestHome.NewFolder("workup-sheet"));
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => Load;
            Vm.Today = () => new DateOnly(2026, 12, 6);
            Vm.Say = Said.Add;
            Vm.SayProblem = (t, _) => Problems.Add(t);
            Vm.Plans = _ => PlanList.Select(p => new WorkupPlanChoice(p.Id, p.Title)).ToList();
            Vm.PlanCharges = id => PlanList.FirstOrDefault(p => p.Id == id).Charges;
            Vm.PlanTitle = id => PlanList.FirstOrDefault(p => p.Id == id).Title;
            Vm.Go = Went.Add;
            Vm.RunWork = run ?? (work => Task.FromResult(work()));
            Vm.Open(units ?? UnitSet.Metric);
        }
        public Workup Stored => WorkupStore.Find(SideStore.ReadOne(WorkupStore.Kind, Store.PathOf(WorkupStore.Name))!, Vm.SelectedId)!;
        public void Dispose() { Vm.Close(); Load?.Dispose(); }
    }

    static double[] Ladder(LoadSession s, int n = 5)
    {
        double kg = Simulation.Run(s.Doc.Snapshot(), s.Settings).ChargeKg;
        return Enumerable.Range(0, n).Select(i => kg * (0.94 + 0.02 * i)).ToArray();
    }

    // ── the stop rules ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Each_stop_rule_flags_a_shot_that_meets_it_and_only_that()
    {
        var r = new StopRules { Primer = Signs.Cratered, Ejector = true, Bolt = Signs.Hard, ExpansionMaxM = 0.0127e-3, VelocityMaxMs = 900 };
        Assert.Empty(WorkupGuide.ReasonsOf(r, new WorkupShot { VelocityMs = 850 }));
        Assert.Empty(WorkupGuide.ReasonsOf(r, new WorkupShot { Primer = Signs.Flattened, Bolt = Signs.Sticky, ExpansionM = 0.0127e-3, VelocityMs = 900 }));
        Assert.Equal([StopReason.Primer], WorkupGuide.ReasonsOf(r, new WorkupShot { Primer = Signs.Cratered }));
        Assert.Equal([StopReason.Primer], WorkupGuide.ReasonsOf(r, new WorkupShot { Primer = Signs.Pierced }));
        Assert.Equal([StopReason.Ejector], WorkupGuide.ReasonsOf(r, new WorkupShot { Ejector = true }));
        Assert.Equal([StopReason.Bolt], WorkupGuide.ReasonsOf(r, new WorkupShot { Bolt = Signs.Hard }));
        Assert.Equal([StopReason.Expansion], WorkupGuide.ReasonsOf(r, new WorkupShot { ExpansionM = 0.013e-3 }));
        Assert.Equal([StopReason.Velocity], WorkupGuide.ReasonsOf(r, new WorkupShot { VelocityMs = 900.1 }));
        Assert.Equal([StopReason.Primer, StopReason.Ejector, StopReason.Bolt, StopReason.Expansion, StopReason.Velocity],
            WorkupGuide.ReasonsOf(r, new WorkupShot { Primer = Signs.Pierced, Ejector = true, Bolt = Signs.Hard, ExpansionM = 1e-4, VelocityMs = 1000 }));
        // rules off: nothing flags, whatever the signs
        var off = new StopRules { Primer = Signs.Off, Ejector = false, Bolt = Signs.Off, ModelLimit = false };
        Assert.Empty(WorkupGuide.ReasonsOf(off, new WorkupShot { Primer = Signs.Pierced, Ejector = true, Bolt = Signs.Hard, ExpansionM = 1e-4, VelocityMs = 1000 }));
        // the defaults: a flattened primer, any ejector mark, a sticky bolt
        var d = new StopRules();
        Assert.Equal([StopReason.Primer], WorkupGuide.ReasonsOf(d, new WorkupShot { Primer = Signs.Flattened }));
        Assert.Equal([StopReason.Bolt], WorkupGuide.ReasonsOf(d, new WorkupShot { Bolt = Signs.Sticky }));
    }

    [Fact]
    public void A_flag_stops_every_step_at_or_above_it_and_the_pick_is_refused_there()
    {
        var w = new Workup { Load = new LoadLink { Path = "/x.grtload" } };
        WorkupStore.SetCharges(w, [0.0025, 0.0026, 0.0027, 0.0028]);
        foreach (var s in w.Strings) s.Shots.Add(new WorkupShot { VelocityMs = 800 + s.MassKg * 1e4 });
        w.Strings.Single(s => WorkupStore.Same(s.MassKg, 0.0027)).Shots.Add(new WorkupShot { VelocityMs = 830, Ejector = true });
        var rows = WorkupGuide.Rows(w, _ => null, []);
        Assert.Equal(0.0027, WorkupGuide.StopAt(rows)!.Value, 12);
        Assert.Equal([false, false, true, true], rows.Select(r => r.PastStop));
        Assert.Equal([false, false, true, false], rows.Select(r => r.Flagged));
        Assert.True(WorkupGuide.CanPick(rows, 0.0026));
        Assert.False(WorkupGuide.CanPick(rows, 0.0027));
        Assert.False(WorkupGuide.CanPick(rows, 0.0028));
        Assert.False(WorkupGuide.CanPick(rows, 0.0024));   // not a step that was shot
        var states = WorkupGuide.States(w, rows);
        Assert.Equal(StepState.Flagged, states[(int)WorkupStep.Shoot]);
        w.PickedKg = 0.0028;
        Assert.Equal(StepState.Flagged, WorkupGuide.States(w, rows)[(int)WorkupStep.Pick]);
    }

    [Fact]
    public void The_model_rule_is_GMPs_own_pressure_check()
    {
        using var s = OpenCopy();
        var snap = s.Doc.Snapshot();
        double kg = Simulation.Run(snap, s.Settings).ChargeKg;
        int met = 0;
        foreach (var f in new[] { 0.85, 0.95, 1.0, 1.05, 1.1, 1.15, 1.2, 1.25 })
        {
            var sim = Simulation.RunAt(snap, s.Settings, kg * f);
            bool gmp = sim.HasNumbers && (sim.Level == PressureLevel.Over || Status.AtLimit(sim));
            Assert.Equal(gmp, WorkupGuide.ModelMeets(new StopRules(), sim));
            Assert.False(WorkupGuide.ModelMeets(new StopRules { ModelLimit = false }, sim));
            if (gmp) met++;
        }
        Assert.True(met > 0, "no charge in the sweep reached GMP's limit");
        Assert.False(WorkupGuide.ModelMeets(new StopRules(), Simulation.RunAt(snap, s.Settings, kg * 0.85)));
        Assert.False(WorkupGuide.ModelMeets(new StopRules(), null));
    }

    // ── GMP first ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_logged_statistics_are_GMPs_ChargeStats_to_the_last_digit()
    {
        var str = new WorkupString { MassKg = 0.0027 };
        foreach (var v in new double[] { 812.3, 815.9, 809.1, 818.4, 811.0 }) str.Shots.Add(new WorkupShot { VelocityMs = v });
        str.Shots.Add(new WorkupShot { Primer = Signs.Flattened });   // a shot with signs but no velocity counts for the signs only
        var gmp = ChargeStats.For(new Charge("", 0.0027, "", true, str.Shots.Where(x => x.VelocityMs != null).Select(x => new Shot("", x.VelocityMs!.Value, 0, "")).ToList()), null)!;
        var ours = WorkupGuide.LoggedStats(str);
        Assert.Equal(5, ours.Shots);
        Assert.Equal(gmp.Velocity.Avg, ours.VelocityMs);
        Assert.Equal(gmp.Velocity.Sd, ours.SdMs);
        Assert.Equal(gmp.Velocity.Es, ours.EsMs);
        Assert.Null(ours.PressureBar);
        Assert.Equal(6, WorkupGuide.SignsOf(str).Shots);
        Assert.Equal(Signs.Flattened, WorkupGuide.SignsOf(str).Primer);
    }

    [Fact]
    public void The_model_estimate_beside_each_step_is_GMPs_engine_at_its_charge_to_the_last_digit()
    {
        using var sheet = new Sheet(OpenCopy());
        var s = sheet.Load!;
        var charges = Ladder(s);
        sheet.PlanList.Add(("p1", "Ladder", charges));
        sheet.Vm.NewWorkup();
        Assert.True(sheet.Vm.HasWorkup);
        Assert.Equal(charges.Length, sheet.Vm.Rows.Count);
        var snap = s.Doc.Snapshot();
        foreach (var row in sheet.Vm.Read)
        {
            var direct = Simulation.RunAt(snap, s.Settings, row.String.MassKg);
            Assert.NotNull(row.Model);
            Assert.Equal(direct.Result.MuzzleVelocity, row.Model!.Result.MuzzleVelocity);
            Assert.Equal(direct.Result.MaxPressure, row.Model.Result.MaxPressure);
            Assert.Equal(direct.Level, row.Model.Level);
        }
        Assert.Equal(Format.Velocity(Simulation.RunAt(snap, s.Settings, charges[0]).Result.MuzzleVelocity, UnitSet.Metric) + " " + sheet.Vm.SpeedUnit, sheet.Vm.Rows[0].ModelSpeed);
        Assert.Contains("model estimate", sheet.Vm.Rows[0].Spoken + " " + Loc.T("Workup.ColModel").ToLowerInvariant());
    }

    [Fact]
    public void A_late_model_estimate_never_writes_into_a_closed_sheet()
    {
        var gate = new TaskCompletionSource<Dictionary<double, Simulation?>>();
        Func<Dictionary<double, Simulation?>>? pending = null;
        using var sheet = new Sheet(OpenCopy(), run: work => { pending = work; return gate.Task; });
        sheet.PlanList.Add(("p1", "Ladder", Ladder(sheet.Load!)));
        sheet.Vm.NewWorkup();
        Assert.NotNull(pending);
        Assert.True(sheet.Vm.Running);
        Assert.All(sheet.Vm.Read, r => Assert.Null(r.Model));
        sheet.Vm.Close();
        gate.SetResult(pending!());
        Assert.False(sheet.Vm.IsOpen);
        Assert.All(sheet.Vm.Read, r => Assert.Null(r.Model));
        Assert.All(sheet.Vm.Rows, r => Assert.Equal("", r.ModelSpeed));
    }

    // ── never suggests a charge ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Nothing_is_ever_picked_for_the_user_and_a_flagged_charge_cannot_be_picked()
    {
        using var sheet = new Sheet(OpenCopy());
        var charges = Ladder(sheet.Load!, 4);
        sheet.PlanList.Add(("p1", "Ladder", charges));
        var vm = sheet.Vm;
        vm.NewWorkup();
        Assert.Null(sheet.Stored.PickedKg);
        Assert.DoesNotContain(vm.Rows, r => r.Picked);
        Assert.DoesNotContain(vm.Rows, r => r.CanPick);   // nothing shot yet: nothing can be picked
        Assert.Equal(Loc.T("Workup.PickNone"), vm.PickText);
        // log two shots on each of the first three steps; the third has an ejector mark
        for (int i = 0; i < 3; i++)
        {
            vm.LogShots(vm.Rows[i]);
            vm.AddShot();
            vm.AddShot();
            vm.Shots[0].VelocityText = (800 + 10 * i).ToString(Loc.Culture);
            vm.Shots[1].VelocityText = (803 + 10 * i).ToString(Loc.Culture);
            Assert.True(vm.Commit());
            if (i == 2) vm.Shots[1].Ejector = true;
        }
        Assert.Null(sheet.Stored.PickedKg);   // shooting, logging and flagging never pick
        Assert.True(vm.Stopped);
        Assert.Contains("Stop here and check", vm.StopText);
        Assert.Contains("ejector mark", vm.StopText);
        Assert.StartsWith("Stop and check", vm.Rows[2].Flag);
        Assert.Contains("stop and check", vm.Rows[3].Flag);   // above the flag
        Assert.StartsWith("Stop and check", vm.StringFlag);
        Assert.True(vm.Shots[1].Flagged);
        Assert.Equal([true, true, false, false], vm.Rows.Select(r => r.CanPick));
        vm.Pick(vm.Rows[2]);
        Assert.Null(sheet.Stored.PickedKg);
        Assert.Contains(sheet.Said, t => t.Contains("Stop and check"));
        vm.Pick(vm.Rows[1]);
        Assert.Equal(charges[1], sheet.Stored.PickedKg!.Value, 12);
        Assert.True(vm.Rows[1].Picked);
        Assert.Equal(StepState.Done, vm.Steps[(int)WorkupStep.Pick].State);
        // confirm: a string at the pick, shot clean, and the user's own check
        vm.LogConfirm();
        Assert.Contains(vm.Rows, r => r.Confirm);
        vm.AddShot();
        vm.Shots[0].VelocityText = "812";
        Assert.True(vm.Commit());
        Assert.NotEqual(StepState.Done, vm.Steps[(int)WorkupStep.Confirm].State);
        vm.CheckedBox = true;
        Assert.True(sheet.Stored.Checked);
        Assert.Equal(StepState.Done, vm.Steps[(int)WorkupStep.Confirm].State);
        // a sign on the confirmation string flags it
        vm.Shots[0].PrimerIndex = Signs.PrimerLevel(Signs.Flattened);
        Assert.Equal(StepState.Flagged, vm.Steps[(int)WorkupStep.Confirm].State);
        Assert.StartsWith("Stop and check", vm.ConfirmText);
    }

    [Fact]
    public void The_workup_words_give_no_advice_and_never_suggest_a_charge_in_any_language()
    {
        var banned = new Regex(@"\b(safe|safely|best|recommend\w*|optimal|ideal|better|good|suggest\w*|should)\b", RegexOptions.IgnoreCase);
        string dir = SourceLang();
        var en = Lang(Path.Combine(dir, "en.json"));
        var mine = en.Where(e => e.Key.StartsWith("Workup.")).ToList();
        Assert.True(mine.Count > 100);
        foreach (var (k, v) in mine)
        {
            Assert.False(banned.IsMatch(v.Replace("never suggests a charge", "")), $"{k}: {v}");
            Assert.DoesNotContain("CUP", v);
            Assert.DoesNotContain("GRT", v);
        }
        Assert.Equal("STOP AND CHECK", en["Workup.StopAndCheck"]);
        Assert.StartsWith("Stop and check", en["Workup.StopAndCheckBecause"]);
        Assert.Contains("stop and check", en["Workup.State.Flagged"]);
        Assert.Contains("Stop and check", en["Workup.CannotPick"]);
        Assert.Contains("never suggests a charge", en["Workup.Intro"]);
        Assert.Contains("Model estimate", en["Workup.ModelEstimateNote"]);
        Assert.Contains("model estimate", en["Workup.Reason.Model"]);
        Assert.Contains("Not load advice", en["Workup.NotAdvice"]);
        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var t = Lang(file);
            foreach (var (k, _) in mine)
            {
                Assert.True(t.ContainsKey(k), $"{Path.GetFileName(file)}: {k}");
                Assert.DoesNotContain("GRT", t[k]);
                Assert.DoesNotContain("CUP", t[k]);
            }
            // the flag is said in every language, and differs from a plain state word
            Assert.NotEqual(t["Workup.State.Done"], t["Workup.State.Flagged"]);
            Assert.True(t.ContainsKey("Store.Kind.workups"), file);
        }
    }

    // ── the sheet ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Without_a_saved_load_the_sheet_says_so_and_starts_nothing()
    {
        using (var none = new Sheet(null))
        {
            Assert.False(none.Vm.HasLoad);
            Assert.Equal(Loc.T("Workup.OpenALoad"), none.Vm.NoLoadText);
            none.Vm.NewWorkup();
            Assert.False(none.Vm.HasWorkup);
        }
        using var unsaved = new Sheet(LoadSession.New());
        Assert.False(unsaved.Vm.HasLoad);
        Assert.Equal(Loc.T("Workup.SaveTheLoad"), unsaved.Vm.NoLoadText);
        unsaved.Vm.NewWorkup();
        Assert.False(File.Exists(unsaved.Store.PathOf(WorkupStore.Name)));
    }

    [Fact]
    public void Each_change_is_one_undo_step_and_the_boxes_read_in_the_users_units()
    {
        using var sheet = new Sheet(OpenCopy(), UnitSet.Imperial);
        var vm = sheet.Vm;
        sheet.PlanList.Add(("p1", "Ladder", Ladder(sheet.Load!, 3)));
        vm.NewWorkup();
        Assert.Contains("Ladder", vm.PlanText);
        Assert.Equal("in", vm.LengthUnit);
        Assert.Equal("ft/s", vm.SpeedUnit);
        vm.ExpansionMaxText = "0.0005";
        vm.VelocityMaxText = "2900";
        vm.NameText = "New barrel";
        Assert.True(vm.HasDraft);
        Assert.True(vm.Commit());
        Assert.False(vm.HasDraft);
        var w = sheet.Stored;
        Assert.Equal("New barrel", w.Name);
        Assert.Equal(0.0005 * 0.0254, w.Rules.ExpansionMaxM!.Value, 12);
        Assert.Equal(2900 * 0.3048, w.Rules.VelocityMaxMs!.Value, 9);
        Assert.Equal("0.0005", vm.ExpansionMaxText);
        vm.Undo();
        Assert.Null(sheet.Stored.Rules.ExpansionMaxM);
        Assert.Equal("", sheet.Stored.Name);
        vm.Redo();
        Assert.Equal("New barrel", sheet.Stored.Name);
        // a box that does not read stays marked, is not written, and keeps the sheet open
        vm.VelocityMaxText = "fast";
        Assert.True(vm.VelocityMaxBad);
        vm.Close();
        Assert.True(vm.IsOpen);
        Assert.Equal(2900 * 0.3048, sheet.Stored.Rules.VelocityMaxMs!.Value, 9);
        vm.VelocityMaxText = "";
        vm.Close();
        Assert.False(vm.IsOpen);
        Assert.Null(sheet.Stored.Rules.VelocityMaxMs);   // an emptied box clears the rule
        // the rule choices
        vm.Open(UnitSet.Metric);
        vm.ChoosePrimerRule(vm.PrimerRules.Single(o => o.Value == Signs.Pierced));
        vm.ChooseBoltRule(vm.BoltRules.Single(o => o.Value == Signs.Off));
        vm.EjectorRule = false;
        vm.ModelRule = false;
        var r = sheet.Stored.Rules;
        Assert.Equal((Signs.Pierced, Signs.Off, false, false), (r.Primer, r.Bolt, r.Ejector, r.ModelLimit));
    }

    [Fact]
    public void Taking_a_plan_keeps_the_steps_that_were_shot()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        var a = Ladder(sheet.Load!, 3);
        sheet.PlanList.Add(("p1", "First", a));
        vm.NewWorkup();
        vm.LogShots(vm.Rows[0]);
        vm.AddShot();
        sheet.PlanList.Add(("p2", "Second", [a[1] * 1.001, a[2] * 1.001]));
        vm.Close();
        vm.Open(UnitSet.Metric);   // the plans are read when the sheet opens
        vm.PlanChoice = vm.PlanChoices.Single(p => p.Id == "p2");
        vm.TakePlan();
        var w = sheet.Stored;
        Assert.Equal("p2", w.Plan);
        Assert.Equal(3, w.Strings.Count);   // the shot step stays, the two new ones are added
        Assert.Contains(w.Strings, s => WorkupStore.Same(s.MassKg, a[0]) && s.Shots.Count == 1);
        Assert.Contains("Second", vm.PlanText);
    }

    [Fact]
    public void The_logged_velocities_go_into_the_load_as_one_undo_step_of_GMPs()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        var doc = sheet.Load!.Doc;
        var charges = Ladder(sheet.Load!, 2);
        sheet.PlanList.Add(("p1", "Ladder", charges));
        vm.NewWorkup();
        Assert.False(vm.CanAddToLoad);
        vm.LogShots(vm.Rows[1]);
        vm.AddShot(); vm.AddShot(); vm.AddShot();
        vm.Shots[0].VelocityText = "801.5";
        vm.Shots[2].VelocityText = "806";
        Assert.True(vm.Commit());
        Assert.True(vm.CanAddToLoad);
        int before = Measurements.Sheets(doc).Count;
        string xmlBefore = doc.Snapshot().ToString();
        vm.AddToLoad();
        var sheets = Measurements.Sheets(doc);
        Assert.Equal(before + 1, sheets.Count);
        var added = sheets[^1];
        var charge = Assert.Single(added.Charges);
        Assert.Equal(charges[1], charge.MassKg, 12);
        Assert.Equal([801.5, 806.0], charge.Shots.Select(x => x.VelocityMs));
        Assert.Contains(sheet.Said, t => t == Loc.T("Workup.AddedToLoad"));
        // the guide now sees the load's measured string at that charge
        Assert.NotEqual("", vm.Rows[1].Measured);
        doc.Undo();
        Assert.Equal(before, Measurements.Sheets(doc).Count);
        Assert.Equal(xmlBefore, doc.Snapshot().ToString());
    }

    [Fact]
    public void The_steps_open_the_sheets_that_do_the_work()
    {
        using var sheet = new Sheet(OpenCopy());
        var vm = sheet.Vm;
        sheet.PlanList.Add(("p1", "Ladder", Ladder(sheet.Load!, 2)));
        vm.NewWorkup();
        Assert.Equal(StepState.Done, vm.Steps[0].State);
        Assert.Equal(StepState.Here, vm.Steps[1].State);
        vm.GoTo(vm.Steps[(int)WorkupStep.Shoot]);
        Assert.True(vm.HasString);   // Shoot opens the first step's shot log
        Assert.True(vm.IsOpen);
        vm.GoTo(vm.Steps[(int)WorkupStep.Import]);
        Assert.False(vm.IsOpen);
        vm.Open(UnitSet.Metric);
        vm.GoTo(vm.Steps[(int)WorkupStep.Stats]);
        vm.Open(UnitSet.Metric);
        vm.GoTo(vm.Steps[(int)WorkupStep.Plan]);
        Assert.Equal([WorkupGo.Import, WorkupGo.Stats, WorkupGo.Plan], sheet.Went);
    }

    [Fact]
    public void The_shell_lists_the_sheet_and_closes_it_with_the_others()
    {
        Loc.Use("en");
        using var shell = new Ogive.Features.Shell.ShellViewModel(new Prefs(), ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")),
            TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Workup.Title");
        shell.Palette.Items.First(i => i.Title == Loc.T("Workup.Title")).Run();
        Assert.True(shell.Workup.IsOpen);
        Assert.True(shell.AnyOverlay);
        Assert.True(shell.Escape());
        Assert.False(shell.Workup.IsOpen);
    }

    // ── the barrels ───────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_new_workup_takes_the_barrel_the_load_is_shot_in_and_another_can_be_chosen_as_one_undo_step()
    {
        using var load = OpenCopy();
        var barrels = new List<WorkupBarrelChoice> { new("b1", "Tikka · Bartlein 26 in", 412), new("b2", "Tikka · Factory", 2310) };
        using var sheet = new Sheet(load);
        sheet.Vm.Barrels = () => barrels;
        sheet.Vm.LoadBarrel = _ => "b1";
        sheet.Vm.NewWorkup();
        Assert.Equal("b1", sheet.Stored.Barrel);
        Assert.Contains("Tikka · Bartlein 26 in", sheet.Vm.BarrelText);
        Assert.Contains("412", sheet.Vm.BarrelText);
        Assert.True(sheet.Vm.HasBarrelChoices);
        Assert.Equal("b1", sheet.Vm.BarrelChoice?.Id);
        Assert.Equal("", sheet.Vm.BarrelChoices[0].Id);   // "no barrel" comes first

        sheet.Vm.BarrelChoice = sheet.Vm.BarrelChoices.First(b => b.Id == "b2");
        Assert.Equal("b2", sheet.Stored.Barrel);
        Assert.Contains("2,310", sheet.Vm.BarrelText);
        Assert.True(sheet.Vm.CanUndo);
        sheet.Vm.UndoCommand.Execute(null);
        Assert.Equal("b1", sheet.Stored.Barrel);
        Assert.Equal("b1", sheet.Vm.BarrelChoice?.Id);

        sheet.Vm.BarrelChoice = sheet.Vm.BarrelChoices[0];
        Assert.Equal("", sheet.Stored.Barrel);
        Assert.Equal(Loc.T("Workup.BarrelPick"), sheet.Vm.BarrelText);

        // a barrel deleted in Rifles: the workup says so and is kept
        sheet.Vm.BarrelChoice = sheet.Vm.BarrelChoices.First(b => b.Id == "b2");
        barrels.Clear();
        sheet.Vm.Close();
        sheet.Vm.Open(UnitSet.Metric);
        Assert.Equal(Loc.T("Workup.BarrelGone"), sheet.Vm.BarrelText);
        Assert.False(sheet.Vm.HasBarrelChoices);
        Assert.True(sheet.Vm.HasWorkup);

        // no barrels at all: the sheet points at Rifles; a load with no barrel starts a workup with none
        sheet.Vm.LoadBarrel = _ => null;
        sheet.Vm.NewWorkup();
        Assert.Equal("", sheet.Stored.Barrel);
        Assert.Equal(Loc.T("Workup.NoBarrel"), sheet.Vm.BarrelText);
    }

    [Fact]
    public void The_shell_ties_a_workup_to_the_barrel_Rifles_says_the_load_is_shot_in()
    {
        Loc.Use("en");
        string folder = TestHome.NewFolder("workup-barrel");
        string path = Path.Combine(folder, "barrel load.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        using var shell = new Ogive.Features.Shell.ShellViewModel(new Prefs(), ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db")),
            TestHome.NewFolder("loads"), new UserDb(TestHome.NewFolder("userdb")));
        var store = new SideStore(TestHome.NewFolder("workup-barrel-store"));
        shell.Rifles.Store = () => store;
        shell.Workup.Store = () => store;
        shell.Workup.RunWork = work => Task.FromResult(work());
        shell.OpenPath(path);
        Assert.NotNull(shell.Session);
        var link = LoadLinks.For(shell.Session!)!;
        var rifles = Ogive.Core.Store.Rifles.Open(store);
        Assert.True(rifles.Change(f =>
        {
            var b = new Barrel { Id = "bb", Name = "Krieger 28 in", RoundsBefore = 150 };
            f.Rifles.Add(new Rifle { Id = "rr", Name = "Shehane", Barrels = [b] });
            Ogive.Core.Store.Rifles.Use(f, "bb", link);
        }, out _));
        shell.OpenWorkup();
        shell.Workup.NewWorkup();
        Assert.Equal("bb", WorkupStore.Find(SideStore.ReadOne(WorkupStore.Kind, store.PathOf(WorkupStore.Name))!, shell.Workup.SelectedId)!.Barrel);
        Assert.Contains("Shehane", shell.Workup.BarrelText);
        Assert.Contains("Krieger 28 in", shell.Workup.BarrelText);
        Assert.Contains("150", shell.Workup.BarrelText);
        shell.Workup.Close();
    }

    static string SourceLang([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Ogive", "Lang"));

    static Dictionary<string, string> Lang(string path) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
}
