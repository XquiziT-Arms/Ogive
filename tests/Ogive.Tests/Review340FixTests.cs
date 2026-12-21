using Grt.Core;
using Ogive.Core;
using Ogive.Core.Store;
using Ogive.Features.Assist;
using Ogive.Features.Manual;
using Xunit;

namespace Ogive.Tests;

/// <summary>Fixes: a published load typed in Manual check is asked about before the sheet closes
/// (S1); the bulk density assistant's Fill can be put back, and keeping again over a filled set never cuts it down (S2); the
/// command line's options read without case (N5). Every published figure here is a MADE-UP TEST NUMBER.</summary>
[Collection("Language")]
public sealed class Review340FixTests
{
    const double Grain = 6.479891e-5;
    static int _copies;

    static string CopyOfLoad(string dir)
    {
        string path = Path.Combine(dir, $"load {Interlocked.Increment(ref _copies)}.grtload");
        File.Copy(GmpLoads.Path_(GmpLoads.Examples[0]), path);
        return path;
    }

    // ── S1: Manual check asks before a typed row is let go ─────────────────────────────────────────────────────────

    sealed class Sheet
    {
        public readonly ManualViewModel Vm = new();
        public readonly SideStore Store = new(TestHome.NewFolder("manual-s1"));
        public readonly List<string> Asked = [];
        public string Answer = "cancel";

        public Sheet(LoadSession session)
        {
            Vm.Store = () => Store;
            Vm.CurrentLoad = () => session;
            Vm.RunWork = work => Task.FromResult(work());
            Vm.Ask = (title, _, _, _) => { Asked.Add(title); return Task.FromResult(Answer); };
        }

        public void TypeRow(LoadSession session, string velocity = "800")
        {
            double kg = LoadEdit.GetBase(session.Doc, Fields.Charge);
            Vm.SourceText = "Made-up test source";
            Vm.ChargeText = Format.ChargeUnit(UnitSet.Metric).FromBase(kg * 0.98).ToString("0.00", Loc.Culture);
            Vm.VelocityText = velocity;
        }
    }

    [Fact]
    public async Task Closing_Manual_check_with_a_typed_row_asks_and_each_answer_does_what_it_says()
    {
        using var session = LoadSession.Open(CopyOfLoad(TestHome.NewFolder("manual-s1-load")));
        var t = new Sheet(session);
        t.Vm.Open(UnitSet.Metric);

        Assert.True(await t.Vm.TryClose());                 // nothing typed: closes without a question
        Assert.Empty(t.Asked);
        Assert.False(t.Vm.IsOpen);

        t.Vm.Open(UnitSet.Metric);
        t.TypeRow(session);
        Assert.True(t.Vm.HasDraft);
        t.Answer = "cancel";                                 // stay: the sheet and the row are still there
        Assert.False(await t.Vm.TryClose());
        Assert.Equal([Loc.T("Manual.DraftTitle")], t.Asked);
        Assert.True(t.Vm.IsOpen);
        Assert.True(t.Vm.HasDraft);

        t.Vm.VelocityText = "x";                             // add it, but a box does not read: stays open and says why
        t.Answer = "primary";
        Assert.False(await t.Vm.TryClose());
        Assert.True(t.Vm.IsOpen);
        Assert.NotEqual("", t.Vm.FormNote);
        Assert.Empty(t.Vm.Lines);

        t.Vm.VelocityText = "800";                           // add it: kept, then closed
        Assert.True(await t.Vm.TryClose());
        Assert.False(t.Vm.IsOpen);
        var set = Assert.Single(t.Store.Read(ManualLoads.Kind).Data.Loads);
        Assert.Single(set.Rows);

        t.Vm.Open(UnitSet.Metric);
        t.TypeRow(session, "810");
        t.Answer = "secondary";                              // close without it: nothing more kept
        Assert.True(await t.Vm.TryClose());
        Assert.False(t.Vm.IsOpen);
        Assert.Single(Assert.Single(t.Store.Read(ManualLoads.Kind).Data.Loads).Rows);
    }

    [Fact]
    public async Task Esc_and_quit_ask_about_a_published_load_typed_in_Manual_check()
    {
        string dir = TestHome.NewFolder("manual-s1-shell");
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(CopyOfLoad(dir)));
        var store = new SideStore(TestHome.NewFolder("manual-s1-store"));
        shell.Manual.Store = () => store;
        shell.Manual.RunWork = work => Task.FromResult(work());
        shell.OpenManual();
        Assert.True(shell.Manual.IsOpen);
        double kg = LoadEdit.GetBase(shell.Session!.Doc, Fields.Charge);
        shell.Manual.ChargeText = Format.ChargeUnit(shell.Units).FromBase(kg * 0.98).ToString("0.00", Loc.Culture);
        shell.Manual.VelocityText = "800";
        Assert.True(shell.MustAskToQuit);

        // Esc asks; Cancel leaves the sheet and what was typed
        Assert.True(shell.Escape());
        Assert.True(shell.ConfirmOpen);
        Assert.Equal(Loc.T("Manual.DraftTitle"), shell.ConfirmTitle);
        shell.Answer("cancel");
        await Task.Yield();
        Assert.True(shell.Manual.IsOpen);
        Assert.True(shell.Manual.HasDraft);

        // quit asks the same; Cancel stops the quit
        var quitting = shell.CanQuitAsync();
        Assert.True(shell.ConfirmOpen);
        Assert.Equal(Loc.T("Manual.DraftTitle"), shell.ConfirmTitle);
        shell.Answer("cancel");
        Assert.False(await quitting);
        Assert.True(shell.Manual.IsOpen && shell.Manual.HasDraft);

        // close without it: the sheet closes, nothing is kept
        quitting = shell.CanQuitAsync();
        shell.Answer("secondary");
        Assert.True(await quitting);
        Assert.False(shell.Manual.IsOpen);
        Assert.Empty(store.Read(ManualLoads.Kind).Data.Loads);
    }

    // ── S2: Fill can be put back; Keep over a filled set keeps its other cases ──────────────────────────────────────

    static BrassFile Brass()
    {
        var f = new BrassFile { Schema = BrassLots.Schema };
        f.Lots.Add(new BrassLot { Id = "lot0", Name = "Made-up lot", Cartridge = "6.5 Creedmoor" });
        return f;
    }

    static PcdViewModel Pcd(BrassFile brass, SideBook<CasesFile> book) => new()
    {
        BrassData = () => brass,
        CasesBook = () => book,
        Today = () => new DateOnly(2026, 12, 7),
    };

    static void Type(PcdCaseViewModel row, string empty, string powder, string water) =>
        (row.EmptyText, row.PowderFilledText, row.WaterFilledText) = (empty, powder, water);

    [Fact]
    public void Fill_over_typed_weights_can_be_put_back_and_keeping_them_then_makes_a_set_of_their_own()
    {
        using var session = LoadSession.Open(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"));
        var book = BrassCases.Open(new SideStore(TestHome.NewFolder("pcd-putback")));
        var vm = Pcd(Brass(), book);
        vm.Open(session, UnitSet.Imperial);
        vm.Lot = vm.Lots[0];
        // a set kept in the lot (MADE-UP TEST WEIGHTS)
        Type(vm.Cases[0], "180", "225", "232");
        Type(vm.Cases[1], "181", "226", "233");
        Type(vm.Cases[2], "182", "227", "234");
        Assert.True(vm.KeepInLot());
        Assert.False(vm.CanPutBack);

        // a new opening: other cases typed, then Fill over them
        vm.Open(session, UnitSet.Imperial);
        vm.Lot = vm.Lots[0];
        Type(vm.Cases[0], "190", "235", "242");
        Type(vm.Cases[1], "191", "", "");
        string numberBefore = vm.Cases[0].NumberText;
        Assert.True(vm.CanFill);
        Assert.False(vm.CanPutBack);
        vm.FillFromLot();
        Assert.True(vm.CanPutBack);
        Assert.Contains(Loc.T("Cases.PutBack"), vm.LotNote);
        Assert.Equal(180, double.Parse(vm.Cases[0].EmptyText, Loc.Culture), 6);
        vm.FillFromLot();                                     // a second Fill keeps the first one's Put back
        Assert.True(vm.CanPutBack);

        vm.PutBack();
        Assert.False(vm.CanPutBack);
        Assert.Equal(Loc.T("Cases.PutBackDone"), vm.LotNote);
        Assert.Equal(("190", "235", "242"), (vm.Cases[0].EmptyText, vm.Cases[0].PowderFilledText, vm.Cases[0].WaterFilledText));
        Assert.Equal(("191", "", ""), (vm.Cases[1].EmptyText, vm.Cases[1].PowderFilledText, vm.Cases[1].WaterFilledText));
        Assert.Equal("", vm.Cases[2].EmptyText);
        Assert.Equal(numberBefore, vm.Cases[0].NumberText);

        // kept now, they are a set of their own: the filled set is untouched
        Assert.True(vm.KeepInLot());
        var sets = BrassCases.Of(book.Data, "lot0")!.Sets;
        Assert.Equal(2, sets.Count);
        var first = Assert.Single(sets, x => x.Cases.Count == 3);
        Assert.Equal([1, 2, 3], first.Cases.Select(c => c.Number));
        Assert.Equal(180 * Grain, first.Cases[0].EmptyKg!.Value, 12);
        Assert.Equal(2, Assert.Single(sets, x => x != first).Cases.Count);

        // Fill over empty boxes has nothing to put back
        vm.Open(session, UnitSet.Imperial);
        vm.Lot = vm.Lots[0];
        vm.FillFromLot();
        Assert.False(vm.CanPutBack);
        Assert.DoesNotContain(Loc.T("Cases.PutBack"), vm.LotNote);
    }

    [Fact]
    public void Keeping_a_filled_set_with_boxes_emptied_keeps_the_sets_other_cases()
    {
        using var session = LoadSession.Open(GmpLoads.Path_("000 6.5 CM 144 H4350.grtload"));
        var book = BrassCases.Open(new SideStore(TestHome.NewFolder("pcd-merge")));
        var vm = Pcd(Brass(), book);
        vm.Open(session, UnitSet.Imperial);
        vm.Lot = vm.Lots[0];
        Type(vm.Cases[0], "180", "225", "232");
        Type(vm.Cases[1], "181", "226", "233");
        Type(vm.Cases[2], "182", "227", "234");
        Assert.True(vm.KeepInLot());

        foreach (var row in vm.Cases) Type(row, "", "", "");
        vm.FillFromLot();
        Type(vm.Cases[1], "", "", "");                         // one box emptied
        vm.Cases[2].EmptyText = "182.5";                       // one corrected
        Assert.True(vm.KeepInLot());
        var set = Assert.Single(BrassCases.Of(book.Data, "lot0")!.Sets);
        Assert.Equal([1, 2, 3], set.Cases.Select(c => c.Number));          // case 2 is still there
        Assert.Equal(181 * Grain, set.Cases[1].EmptyKg!.Value, 12);
        Assert.Equal(182.5 * Grain, set.Cases[2].EmptyKg!.Value, 9);
    }

    // ── N5: the command line's options without case ───────────────────────────────────────────────────────────────

    [Fact]
    public void The_command_lines_options_read_without_case()
    {
        Assert.True(BatchCli.Wanted(["--Run", "x"]));
        Assert.True(BatchCli.Wanted(["--RUN", "x"]));
        Assert.False(BatchCli.Wanted(["--", "--run", "x"]));
        var o = BatchCli.Options.Parse(["--RUN", "a.grtload", "--Out", "b.csv"]);
        Assert.Null(o.Wrong);
        Assert.Equal(["a.grtload"], o.Runs);
        Assert.Equal("b.csv", o.Out);
        var keep = BatchCli.Options.Parse(["--run", "Load.GRTLOAD"]);   // values keep their case
        Assert.Equal(["Load.GRTLOAD"], keep.Runs);
    }
}
