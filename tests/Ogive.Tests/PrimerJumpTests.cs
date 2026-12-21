using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Features.Shell;
using Xunit;

namespace Ogive.Tests;

/// <summary>The primer-jump lock: GMP's rules (DocumentViewModel.JumpAvailable / JumpAnyCase / JumpLocked and its
/// unlock), GMP's flags in the load, and GMP's numbers once the jump counts.</summary>
public sealed class PrimerJumpTests
{
    const string Bottleneck = "000 6.5 CM 144 H4350.grtload";

    static LoadDocument Open() => GrtLoadFile.Open(GmpLoads.Path_(Bottleneck));

    /// <summary>The example with its shoulder taken off the drawing: GMP's straight-wall rule then holds.</summary>
    static LoadDocument Straight()
    {
        var doc = Open();
        doc.SetVar("caliberfile", "P2", "0");
        return doc;
    }

    [Fact]
    public void A_bottleneck_case_is_locked_and_its_jump_does_not_count()
    {
        var doc = Open();
        Assert.False(PrimerJump.StraightWall(doc));
        Assert.False(PrimerJump.Counts(doc));
        Assert.True(PrimerJump.Locked(doc));
        doc.SetNumber("gun", "gjump", 2);            // a saved jump stays locked while it does not count
        Assert.True(PrimerJump.Locked(doc));
    }

    [Fact]
    public void A_straight_wall_case_is_locked_until_read_unless_it_carries_a_jump()
    {
        var doc = Straight();
        Assert.True(PrimerJump.StraightWall(doc));
        Assert.True(PrimerJump.Locked(doc));
        doc.SetNumber("gun", "gjump", 2);
        Assert.False(PrimerJump.Locked(doc));        // GMP: a saved jump that counts is open
        doc.SetNumber("gun", "gjump", 0);
        Assert.True(PrimerJump.Locked(doc));
        PrimerJump.Unlock(doc);
        Assert.False(PrimerJump.Locked(doc));
        Assert.Equal("true", doc.Get("gun", "gjumpUnlock"));
        Assert.Null(doc.Get("gun", "gjumpAnyCase"));  // not needed, so not written
    }

    [Fact]
    public void Unlocking_writes_the_flags_GMP_writes_in_one_undo_step()
    {
        var doc = Open();
        PrimerJump.Unlock(doc);
        Assert.False(PrimerJump.Locked(doc));
        Assert.True(PrimerJump.Counts(doc));

        var gmp = Open();   // what GMP's UnlockJumpAsync does
        gmp.Set("gun", "gjumpAnyCase", "true", type: "boolean");
        gmp.Set("gun", "gjumpUnlock", "true", type: "boolean");
        string Gun(LoadDocument d) => d.Snapshot().Descendants("gun").First().ToString();
        Assert.Equal(Gun(gmp), Gun(doc));

        doc.Undo();
        Assert.True(PrimerJump.Locked(doc));
        Assert.False(PrimerJump.Counts(doc));
    }

    [Fact]
    public void A_saved_jump_opens_as_soon_as_it_counts()
    {
        var doc = Open();
        doc.SetNumber("gun", "gjump", 2);
        PrimerJump.Unlock(doc);
        Assert.Equal("true", doc.Get("gun", "gjumpAnyCase"));
        Assert.NotEqual("true", doc.Get("gun", "gjumpUnlock"));   // GMP: "a saved jump opens as soon as it counts"
        Assert.False(PrimerJump.Locked(doc));
    }

    [Fact]
    public void The_jump_changes_the_numbers_only_when_it_counts_and_they_equal_GMPs()
    {
        using var session = LoadSession.Open(GmpLoads.Path_(Bottleneck));
        var before = session.RunNow().Result;
        session.SetBase(Fields.PrimerJump, 0.002);
        var ignored = session.RunNow().Result;
        Assert.Equal(before.MaxPressure, ignored.MaxPressure);       // kept in the file, not used
        Assert.Equal(before.MuzzleVelocity, ignored.MuzzleVelocity);

        PrimerJump.Unlock(session.Doc);
        var counted = session.RunNow().Result;
        var gmp = Interior.Run(session.Doc.Snapshot(), new Settings());
        Assert.Equal(gmp.MaxPressure, counted.MaxPressure);
        Assert.Equal(gmp.MuzzleVelocity, counted.MuzzleVelocity);
        Assert.Equal(gmp.MuzzleTime, counted.MuzzleTime);
        Assert.True(counted.MaxPressure < before.MaxPressure);       // it lowers the pressure shown
    }

    [Fact]
    public void The_shell_opens_the_input_only_after_the_warning_is_ticked()
    {
        var shell = TestHome.Shell();
        shell.OpenPaths([GmpLoads.Path_(Bottleneck)]);
        var row = shell.Canvas.MoreGroups.SelectMany(g => g.Fields).Single(f => f.Def == Fields.PrimerJump);
        Assert.True(row.IsLocked);

        row.UnlockCommand.Execute(null);
        Assert.True(shell.Jump.IsOpen);
        Assert.True(shell.Jump.OtherCase);
        Assert.False(shell.Jump.CanUnlock);
        shell.Jump.Unlock();                                         // not ticked: nothing happens
        Assert.True(shell.Jump.IsOpen);
        Assert.True(PrimerJump.Locked(shell.Session!.Doc));

        Assert.True(shell.Escape());                                 // Escape leaves it locked
        Assert.False(shell.Jump.IsOpen);
        Assert.True(row.IsLocked);

        shell.AskPrimerJump();
        shell.Jump.Understood = true;
        shell.Jump.Unlock();
        Assert.False(shell.Jump.IsOpen);
        Assert.False(PrimerJump.Locked(shell.Session.Doc));
        Assert.False(row.IsLocked);
        shell.Undo();
        Assert.True(row.IsLocked);
    }
}
