using Grt.Core;
using Ogive.Core;
using Ogive.Features.Canvas;

namespace Ogive.Tests;

/// <summary>With CBTO and BBTO entered the overall length worked out from
/// CBTO, BBTO and the bullet length is green (verified); an overall length typed that differs is red, its tip gives the
/// worked-out length, and it moves nothing else (CBTO leads); a new bullet or case length keeps CBTO. Without both
/// comparator lengths the overall length and seating depth work as before.</summary>
[Collection("Language")]   // reads the English words
public class Round89OalTests
{
    static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);
    const double Bbto = 0.015;

    static LoadSession Fresh()
    {
        var s = LoadSession.Open(Example);
        foreach (var f in Verify.Inputs)
        {
            s.Doc.RemoveInput(f.Section, f.Name + Measured.Suffix);
            s.Doc.RemoveInput(f.Section, f.Name + Measured.EnteredSuffix);
        }
        s.SetBase(Fields.Cbto, 0);
        s.SetBase(Fields.Bbto, 0);
        return s;
    }

    /// <summary>CBTO and BBTO typed so the seating depth stays where it was.</summary>
    static LoadSession WithComparator(out double cbto)
    {
        var s = Fresh();
        cbto = s.GetBase(Fields.CaseLength) - s.GetBase(Fields.SeatingDepth) + Bbto;
        s.SetTyped(Fields.Bbto, Bbto);
        s.SetTyped(Fields.Cbto, cbto);
        return s;
    }

    static FieldViewModel Row(LoadSession s, FieldDef f)
    {
        var row = new FieldViewModel(f, s, Format.Units(false));
        row.Refresh();
        return row;
    }

    static MeasureState Oal(LoadSession s) => Verify.State(s.Doc, Fields.Oal);

    [Fact]
    public void The_OAL_worked_out_from_CBTO_and_BBTO_is_green()
    {
        Loc.Use("en");
        using var s = WithComparator(out double cbto);
        Assert.Equal(cbto - Bbto + s.GetBase(Fields.BulletLength), s.GetBase(Fields.Oal), 9);
        Assert.Equal(MeasureState.Verified, Oal(s));
        Assert.Equal(MeasureState.Entered, Verify.State(s.Doc, Fields.Cbto));
        Assert.True(LoadEdit.MatchesComparator(s.Doc));
        Assert.StartsWith("Worked out from CBTO, BBTO and bullet length.\n\nUser verified", Row(s, Fields.Oal).VerifyTip);
    }

    [Fact]
    public void A_typed_OAL_that_differs_is_red_moves_nothing_and_its_tip_gives_the_worked_out_length()
    {
        Loc.Use("en");
        using var s = WithComparator(out double cbto);
        double depth = s.GetBase(Fields.SeatingDepth), worked = s.GetBase(Fields.Oal);

        s.SetTyped(Fields.Oal, worked + 0.0005);
        Assert.Equal(worked + 0.0005, s.GetBase(Fields.Oal), 9);
        Assert.Equal(depth, s.GetBase(Fields.SeatingDepth), 12);   // CBTO leads
        Assert.Equal(cbto, s.GetBase(Fields.Cbto), 12);
        Assert.Equal(MeasureState.Unverified, Oal(s));
        var row = Row(s, Fields.Oal);
        Assert.True(row.IsUnverified);
        var u = Format.UnitOf(Fields.Oal, UnitSet.Metric);
        string shown = Format.Number(u.FromBase(worked), u.Decimals) + " " + Format.Label(u);
        Assert.StartsWith("Differs from the length worked out from CBTO, BBTO and bullet length: " + shown + ". The calculation uses the seating depth from CBTO, not this value.\n\nUnverified", row.VerifyTip);

        // one undo step puts the green length back
        s.Undo();
        Assert.Equal(worked, s.GetBase(Fields.Oal), 12);
        Assert.Equal(MeasureState.Verified, Oal(s));

        // typing the worked-out length (as shown) turns it green again
        s.SetTyped(Fields.Oal, worked + 0.0005);
        s.SetTyped(Fields.Oal, worked);
        Assert.Equal(MeasureState.Verified, Oal(s));
        Assert.Equal(depth, s.GetBase(Fields.SeatingDepth), 12);
    }

    [Fact]
    public void A_red_OAL_can_still_be_marked_verified_by_hand()
    {
        using var s = WithComparator(out _);
        s.SetTyped(Fields.Oal, s.GetBase(Fields.Oal) - 0.0003);
        Assert.Equal(MeasureState.Unverified, Oal(s));
        s.Confirm(Fields.Oal);   // GMP's ✓: measured with the user's own gun and components
        Assert.Equal(MeasureState.Verified, Oal(s));
    }

    [Fact]
    public void A_new_bullet_or_case_length_keeps_CBTO_and_works_the_rest_out_again()
    {
        using var s = WithComparator(out double cbto);
        double glen = s.GetBase(Fields.BulletLength) + 0.0008;
        s.SetTyped(Fields.BulletLength, glen);
        Assert.Equal(cbto, s.GetBase(Fields.Cbto), 12);
        Assert.Equal(s.GetBase(Fields.CaseLength) - cbto + Bbto, s.GetBase(Fields.SeatingDepth), 9);
        Assert.Equal(cbto - Bbto + glen, s.GetBase(Fields.Oal), 9);
        Assert.Equal(MeasureState.Verified, Oal(s));
        Assert.Equal(MeasureState.Entered, Verify.State(s.Doc, Fields.BulletLength));

        double caselen = s.GetBase(Fields.CaseLength) - 0.0004;
        s.SetTyped(Fields.CaseLength, caselen);
        Assert.Equal(cbto, s.GetBase(Fields.Cbto), 12);
        Assert.Equal(caselen - cbto + Bbto, s.GetBase(Fields.SeatingDepth), 9);
        Assert.Equal(cbto - Bbto + glen, s.GetBase(Fields.Oal), 9);
        Assert.Equal(MeasureState.Verified, Oal(s));
    }

    [Fact]
    public void A_database_pick_keeps_CBTO_as_GMPs_KeepLengths_does()
    {
        using var s = WithComparator(out double cbto);
        double glen = s.GetBase(Fields.BulletLength) + 0.001;
        s.Doc.SetNumber("projectile", "glen", glen * 1000, "mm");   // what a pick writes
        LoadEdit.KeepLengths(s.Doc);
        Assert.Equal(cbto, s.GetBase(Fields.Cbto), 12);
        Assert.Equal(cbto - Bbto + glen, s.GetBase(Fields.Oal), 9);
        Assert.Equal(MeasureState.Verified, Oal(s));

        // without both comparator lengths a pick keeps the overall length, as before
        using var plain = Fresh();
        double oal = plain.GetBase(Fields.Oal), length = plain.GetBase(Fields.BulletLength) + 0.001;
        plain.Doc.SetNumber("projectile", "glen", length * 1000, "mm");
        LoadEdit.KeepLengths(plain.Doc);
        Assert.Equal(oal, plain.GetBase(Fields.Oal), 12);
        Assert.Equal(length + plain.GetBase(Fields.CaseLength) - oal, plain.GetBase(Fields.SeatingDepth), 9);
    }

    [Fact]
    public void A_typed_seating_depth_still_moves_CBTO_and_the_OAL_stays_green()
    {
        using var s = WithComparator(out double cbto);
        double depth = s.GetBase(Fields.SeatingDepth);
        s.SetTyped(Fields.SeatingDepth, depth + 0.0005);
        Assert.Equal(cbto - 0.0005, s.GetBase(Fields.Cbto), 9);
        Assert.Equal(MeasureState.Verified, Oal(s));
        Assert.True(LoadEdit.MatchesComparator(s.Doc));
    }

    [Fact]
    public void Without_both_comparator_lengths_OAL_and_seating_depth_work_as_before()
    {
        Loc.Use("en");
        using var s = Fresh();
        double oal = s.GetBase(Fields.Oal), depth = s.GetBase(Fields.SeatingDepth);
        s.SetTyped(Fields.Oal, oal + 0.001);
        Assert.Equal(depth - 0.001, s.GetBase(Fields.SeatingDepth), 9);
        Assert.Equal(MeasureState.Entered, Oal(s));
        Assert.False(LoadEdit.ComparatorSet(s.Doc));
        Assert.StartsWith("User entered", Row(s, Fields.Oal).VerifyTip);

        // CBTO alone is a note: no worked-out length, no green
        s.SetTyped(Fields.Cbto, 0.05);
        Assert.Null(LoadEdit.ComparatorOal(s.Doc));
        Assert.Equal(MeasureState.Entered, Oal(s));
    }

    [Fact]
    public void The_tools_that_write_the_OAL_themselves_still_move_the_seating_depth()
    {
        // ladders, the manual check and batches write the overall length to try it, as GMP's own tools do
        using var s = WithComparator(out double cbto);
        double depth = s.GetBase(Fields.SeatingDepth);
        s.SetBase(Fields.Oal, s.GetBase(Fields.Oal) + 0.001);
        Assert.Equal(depth - 0.001, s.GetBase(Fields.SeatingDepth), 9);
        Assert.Equal(cbto + 0.001, s.GetBase(Fields.Cbto), 9);
    }

    [Fact]
    public void Every_language_has_both_OAL_notes()
    {
        foreach (var (code, _) in Loc.Languages)
        {
            var t = Loc.Texts(code);
            Assert.True(t.TryGetValue("Verify.OalWorkedOut", out var w) && w.Length > 0, code);
            Assert.True(t.TryGetValue("Verify.OalMismatch", out var m) && m.Contains("{0}"), code);
            Assert.DoesNotContain("GRT", w + m);
            Assert.DoesNotContain("GMP", w + m);
        }
    }
}
