using Grt.Core;
using Ogive.Core;
using Ogive.Core.Editing;
using Ogive.Features.Canvas;

namespace Ogive.Tests;

/// <summary>GMP's "User verified" marks on its eleven inputs to measure. Each row shows its
/// state (red unverified, orange user entered, green user verified) with an icon and GMP's words; ✓ and ✕ are GMP's
/// Measured.Confirm and Unconfirm through Ogive's undo; typing marks a value user entered; a database pick, a link or
/// an assistant that changes a value leaves it unverified, as GMP does.</summary>
[Collection("Language")]   // reads the English words
public class Round77VerifyTests
{
    static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);
    static readonly ReloadingDb NoLibrary = ReloadingDb.Open(Path.Combine(TestHome.Folder, "no-database.db"));

    /// <summary>A load with every mark taken off, so each test starts from "Unverified".</summary>
    static LoadSession Fresh()
    {
        var s = LoadSession.Open(Example);
        foreach (var f in Verify.Inputs)
        {
            s.Doc.RemoveInput(f.Section, f.Name + Measured.Suffix);
            s.Doc.RemoveInput(f.Section, f.Name + Measured.EnteredSuffix);
        }
        return s;
    }

    static FieldViewModel Row(LoadSession s, FieldDef f, bool imperial = false)
    {
        var row = new FieldViewModel(f, s, Format.Units(imperial));
        row.Refresh();
        return row;
    }

    [Fact]
    public void The_eleven_inputs_are_GMPs_in_its_order()
    {
        Assert.Equal(Measured.Fields.Select(m => m.Section + "/" + m.Name),
            Verify.Inputs.Select(f => f.Section + "/" + f.Name));
        var all = Fields.All.ToHashSet();
        Assert.All(Verify.Inputs, f => Assert.Contains(f, all));   // every one has a row (CBTO and BBTO under "All inputs")
        Assert.Equal(11, Fields.All.Count(Verify.Applies));
    }

    [Fact]
    public void Each_state_shows_its_own_icon_tone_and_GMPs_words()
    {
        Loc.Use("en");
        using var s = Fresh();
        var row = Row(s, Fields.CaseVolume);
        Assert.True(row.CanVerify);
        Assert.True(row.IsUnverified);
        Assert.Equal(("alert", "danger", "Unverified"), (row.VerifyIcon, row.VerifyTone, row.VerifyWord));
        Assert.StartsWith("Unverified: measure this with your own gun and components", row.VerifyTip);
        Assert.EndsWith("Red: unverified\nOrange: user entered\nGreen: user verified", row.VerifyTip);
        Assert.Equal("check", row.VerifyActionIcon);   // GMP's ✓
        Assert.Equal("Mark as verified", row.VerifyActionTip);
        Assert.Contains(row.Label, row.VerifyActionSpoken);   // a screen reader hears which input the button is for
        Assert.Equal(row.Label + ": Unverified", row.VerifySpoken);

        Assert.True(row.Commit("55"));
        Assert.True(row.IsEntered);
        Assert.Equal(("pen", "entered", "User entered"), (row.VerifyIcon, row.VerifyTone, row.VerifyWord));
        Assert.StartsWith("User entered: click ✓", row.VerifyTip);
        Assert.Equal("check", row.VerifyActionIcon);

        row.ToggleVerifyCommand.Execute(null);
        Assert.True(row.IsVerified);
        Assert.Equal(("check", "ok", "User verified"), (row.VerifyIcon, row.VerifyTone, row.VerifyWord));
        Assert.StartsWith("User verified: measured with your own gun and components (✕ takes it back)", row.VerifyTip);
        Assert.Equal("close", row.VerifyActionIcon);   // GMP's ✕
        Assert.Equal("Take the verification back", row.VerifyActionTip);

        // the other rows carry no mark
        var other = Row(s, Fields.Friction);
        Assert.False(other.CanVerify);
        Assert.False(other.NeedsVerify);
        Assert.Equal("", other.VerifyTip);
    }

    [Fact]
    public void Tick_and_cross_are_GMPs_Confirm_and_Unconfirm()
    {
        using var s = Fresh();
        var row = Row(s, Fields.CaseLength);
        string raw = s.Doc.Get("caliber", "caselen")!;
        row.ToggleVerifyCommand.Execute(null);
        Assert.Equal(raw, s.Doc.Get("caliber", "caselen" + Measured.Suffix));   // GMP's mark: the value as it stands
        Assert.True(Measured.IsConfirmed(s.Doc, "caliber", "caselen"));
        row.ToggleVerifyCommand.Execute(null);
        Assert.Null(s.Doc.Get("caliber", "caselen" + Measured.Suffix));
        Assert.True(row.IsUnverified);

        // ✕ on a value the user typed in shows it typed in again (GMP's Unconfirm leaves the entered mark)
        Assert.True(row.Commit("51.5"));
        row.ToggleVerifyCommand.Execute(null);
        Assert.True(row.IsVerified);
        row.ToggleVerifyCommand.Execute(null);
        Assert.True(row.IsEntered);
    }

    [Fact]
    public void Typing_marks_a_value_user_entered_and_never_keeps_it_verified()
    {
        using var s = Fresh();
        var row = Row(s, Fields.Oal);
        // typed back as shown: an unverified value becomes the user's own, the number is not touched
        double before = s.Doc.GetNumber("caliber", "oal");
        Assert.True(row.Commit(row.Text));
        Assert.Equal(before, s.Doc.GetNumber("caliber", "oal"));
        Assert.True(row.IsEntered);

        row.ToggleVerifyCommand.Execute(null);
        Assert.True(row.IsVerified);
        // typed back as shown on a verified value: it stays verified (GMP marks only an unverified one)
        Assert.True(row.Commit(row.Text));
        Assert.True(row.IsVerified);
        // a new number typed in is the user's, not verified yet
        Assert.True(row.Commit("71.5"));
        Assert.True(row.IsEntered);
        // a step by arrow key or a drag is typed by hand too
        row.ToggleVerifyCommand.Execute(null);
        row.Nudge(1);
        Assert.True(row.IsEntered);
    }

    [Fact]
    public void A_typed_value_and_its_mark_are_one_undo_step_and_tick_and_cross_undo()
    {
        using var s = Fresh();
        var row = Row(s, Fields.BarrelLength);
        double before = s.Doc.GetNumber("gun", "xe");
        Assert.True(row.Commit("600"));
        Assert.True(row.IsEntered);
        s.Undo();
        row.Refresh();
        Assert.Equal(before, s.Doc.GetNumber("gun", "xe"));
        Assert.True(row.IsUnverified);
        s.Redo();
        row.Refresh();
        Assert.True(row.IsEntered);

        row.ToggleVerifyCommand.Execute(null);
        Assert.True(row.IsVerified);
        s.Undo();
        row.Refresh();
        Assert.True(row.IsEntered);
        s.Redo();
        row.Refresh();
        Assert.True(row.IsVerified);
        row.ToggleVerifyCommand.Execute(null);   // ✕
        s.Undo();
        row.Refresh();
        Assert.True(row.IsVerified);
    }

    [Fact]
    public void A_mark_step_names_its_input_in_the_edit_history()
    {
        Loc.Use("en");
        Assert.Equal(Fields.CaseVolume.FullLabel, StepWords.OfLoad([("caliber", "casevol" + Measured.Suffix)]));
        Assert.Equal(Fields.Cbto.FullLabel, StepWords.OfLoad([("projectile", "cbto" + Measured.EnteredSuffix)]));
    }

    [Fact]
    public void A_database_pick_that_changes_a_value_leaves_it_unverified()
    {
        var user = new UserDb(TestHome.NewFolder("verify-userdb"));
        using (var source = LoadSession.Open(Example))
        {
            source.Doc.SetNumber("propellant", "pcd", source.Doc.GetNumber("propellant", "pcd") + 0.05);
            var (maker, name, _) = UserEntries.Names("propellant", source.Doc);
            UserEntries.Save(user, NoLibrary, "propellant", source.Doc, maker, name + " denser", "");
        }
        var item = Assert.Single(user.Search("propellant", "denser"));

        using var s = Fresh();
        var pcd = Row(s, Fields.BulkDensity);
        var charge = Row(s, Fields.Charge);
        pcd.ToggleVerifyCommand.Execute(null);
        charge.ToggleVerifyCommand.Execute(null);
        Assert.True(pcd.IsVerified);
        s.ApplyFromDatabase(NoLibrary, "propellant", item);
        pcd.Refresh();
        charge.Refresh();
        Assert.True(pcd.IsUnverified);   // the powder's own bulk density, not the user's measured one
        Assert.True(charge.IsVerified);   // the pick did not move the charge: its mark still holds
        s.Undo();
        pcd.Refresh();
        Assert.True(pcd.IsVerified);
    }

    [Fact]
    public void Links_and_assistants_keep_a_mark_only_while_the_value_shown_stays()
    {
        using var s = Fresh();
        var charge = Row(s, Fields.Charge);
        charge.ToggleVerifyCommand.Execute(null);
        double mc = s.GetBase(Fields.Charge);
        s.SetBase(Fields.Charge, mc + 1e-12);   // an assistant writing the same charge: still verified
        Assert.True(Measured.IsConfirmed(s.Doc, "propellant", "mc"));
        s.SetBase(Fields.Charge, mc * 1.02);   // the mc assistant's own charge: not the user's
        Assert.Equal(MeasureState.Unverified, Verify.State(s.Doc, Fields.Charge));

        // the seating depth link moves the overall length: a verified OAL that moves is no longer verified
        var oal = Row(s, Fields.Oal);
        oal.ToggleVerifyCommand.Execute(null);
        Row(s, Fields.SeatingDepth).Nudge(5);
        Assert.Equal(MeasureState.Unverified, Verify.State(s.Doc, Fields.Oal));
    }

    [Fact]
    public void The_bulk_density_assistant_keeps_its_confirm()
    {
        using var s = Fresh();
        // GMP's Pcd assistant: weighed with the user's own powder and case, its result is verified
        var set = typeof(Ogive.Features.Assist.PcdViewModel).GetMethod("Set", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        set.Invoke(null, [s, Fields.BulkDensity, 0.93]);
        Assert.Equal(MeasureState.Verified, Verify.State(s.Doc, Fields.BulkDensity));
    }

    [Fact]
    public void CBTO_and_BBTO_set_the_seating_depth_as_GMP_does_and_a_zero_puts_it_back()
    {
        using var s = Fresh();
        s.SetBase(Fields.Bbto, 0);
        s.SetBase(Fields.Cbto, 0);
        double depth = s.GetBase(Fields.SeatingDepth), caselen = s.GetBase(Fields.CaseLength);
        Row(s, Fields.Cbto).Commit("55");
        Row(s, Fields.Bbto).Commit("15");
        Assert.Equal(caselen - 0.055 + 0.015, s.GetBase(Fields.SeatingDepth), 9);
        Assert.Equal(MeasureState.Entered, Verify.State(s.Doc, Fields.Cbto));
        Assert.Equal(MeasureState.Entered, Verify.State(s.Doc, Fields.Bbto));
        Row(s, Fields.Bbto).Commit("0");
        Assert.Equal(depth, s.GetBase(Fields.SeatingDepth), 9);
    }

    [Fact]
    public void The_note_names_what_is_not_verified_yet_and_goes_once_all_are()
    {
        Loc.Use("en");
        using var s = Fresh();
        Assert.Equal("Not verified yet: " + string.Join(", ", Verify.Inputs.Select(f => f.FullLabel)), Verify.Note(s.Doc));
        var canvas = new CanvasViewModel();
        canvas.Attach(s, Format.Units(false));
        Assert.True(canvas.HasVerifyNote);
        Assert.Equal(Verify.Note(s.Doc), canvas.VerifyNote);
        Assert.Contains("Green: user verified", canvas.VerifyRowTip);
        foreach (var f in Verify.Inputs.Skip(1)) s.Confirm(f);
        canvas.RefreshInputs();
        Assert.Equal("Not verified yet: " + Fields.CaseLength.FullLabel, canvas.VerifyNote);
        s.Confirm(Fields.CaseLength);
        canvas.RefreshInputs();
        Assert.Equal("", canvas.VerifyNote);
        Assert.False(canvas.HasVerifyNote);
        Assert.Empty(Verify.NotVerified(s.Doc));
    }

    [Fact]
    public void The_marks_are_saved_as_GMP_stores_them()
    {
        using var s = Fresh();
        s.Confirm(Fields.CaseVolume);
        Row(s, Fields.BulletLength).Commit("30");
        string path = Path.Combine(TestHome.NewFolder("verify-save"), "marks.grtload");
        s.Save(path);
        var gmp = GrtLoadFile.Open(path);
        Assert.Equal(MeasureState.Verified, Measured.State(gmp, "caliber", "casevol"));
        Assert.Equal(MeasureState.Entered, Measured.State(gmp, "projectile", "glen"));
        Assert.Equal(MeasureState.Unverified, Measured.State(gmp, "caliber", "oal"));
    }

    [Fact]
    public void Every_language_has_GMPs_words_and_never_writes_GRT()
    {
        string[] keys = ["Verify.Tip", "Verify.TipEntered", "Verify.TipVerified", "Verify.Legend", "Verify.Confirm", "Verify.Unconfirm",
            "Verify.Note", "Verify.Unverified", "Verify.Entered", "Verify.Verified",
            "Tips.Name.projectile.cbto", "Tips.Help.projectile.cbto", "Tips.Name.projectile.bbto", "Tips.Help.projectile.bbto"];
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "src", "Ogive", "Lang"))) d = d.Parent;
        foreach (var (code, _) in Loc.Languages)
        {
            var t = Loc.Texts(code);
            // the verify block, whole and in order, found by its first key (later blocks follow it)
            var order = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(d!.FullName, "src", "Ogive", "Lang", code + ".json")))!
                .AsObject().Select(p => p.Key).ToList();
            int first = order.IndexOf("Verify.Tip");
            Assert.True(first >= 0, code);
            Assert.Equal(keys, order.Skip(first).Take(keys.Length));
            foreach (var k in keys)
            {
                Assert.True(t.TryGetValue(k, out var v) && v.Length > 0, $"{code} {k}");
                Assert.DoesNotContain("GRT", v);
            }
            Assert.Contains("{0}", t["Verify.Note"]);
            Assert.Equal(2, t["Verify.Legend"].Count(c => c == '\n'));
            Assert.Contains("✓", t["Guide.inputs.Body"]);
            Assert.Contains("✕", t["Guide.inputs.Body"]);
        }
    }
}
