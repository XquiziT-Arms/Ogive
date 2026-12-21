using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Grt.Core;
using Ogive.Core;
using Ogive.Features.Card;
using Ogive.Features.Group;
using Ogive.Features.Shell;
using SkiaSharp;
using Xunit;

namespace Ogive.Tests;

/// <summary>Card: a photo of a real target behind the shot group (stored in the load as GMP stores it), its
/// scale, notes, rings and dragged shots; and the load card as a vector PDF on A4 or US Letter, with a print action.</summary>
public sealed class CardGroupTests
{
    static string Example => GmpLoads.Path_(GmpLoads.Examples[0]);

    // ── photos ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A photo-like file: 300 x 200 px of noise-free colour, as PNG or JPEG.</summary>
    static string Photo(string ext)
    {
        using var bmp = new SKBitmap(300, 200);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(new SKColor(200, 190, 170));
            using var paint = new SKPaint { Color = new SKColor(30, 30, 30), IsAntialias = true };
            canvas.DrawCircle(150, 100, 60, paint);
        }
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(ext == "png" ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, 90);
        string path = Path.Combine(TestHome.NewFolder("photo"), "target." + ext);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [Theory]
    [InlineData("png", "png")]
    [InlineData("jpg", "jpeg")]
    public void A_photo_is_read_with_its_type_and_size_from_the_image_itself(string ext, string type)
    {
        string path = Photo(ext);
        var (pic, error) = ShotGroups.ReadPhoto(path);
        Assert.Null(error);
        Assert.Equal(type, pic!.Type);
        Assert.Equal((300, 200), (pic.Width, pic.Height));
        Assert.Equal(File.ReadAllBytes(path), pic.Data);   // the file's own bytes: nothing is re-encoded
    }

    [Fact]
    public void A_file_that_is_not_a_PNG_or_JPEG_or_is_too_big_or_missing_is_refused_with_a_reason()
    {
        string dir = TestHome.NewFolder("refuse");
        string text = Path.Combine(dir, "notes.png");
        File.WriteAllText(text, "this is not a picture");
        Assert.Equal("Group.PhotoUnreadable", ShotGroups.ReadPhoto(text).Error);
        Assert.Equal("Group.PhotoUnreadable", ShotGroups.ReadPhoto(Path.Combine(dir, "missing.png")).Error);

        // a WebP is a picture, but not one GMP stores
        using var bmp = new SKBitmap(8, 8);
        using var image = SKImage.FromBitmap(bmp);
        using var webp = image.Encode(SKEncodedImageFormat.Webp, 80);
        string other = Path.Combine(dir, "target.webp");
        File.WriteAllBytes(other, webp.ToArray());
        Assert.Equal("Group.PhotoType", ShotGroups.ReadPhoto(other).Error);

        // the size limit is checked before the file is read
        string big = Path.Combine(dir, "big.png");
        using (var f = File.Create(big)) f.SetLength(ShotGroups.MaxPhotoBytes + 1);
        Assert.Equal("Group.PhotoTooBig", ShotGroups.ReadPhoto(big).Error);
        Assert.All(new[] { "Group.PhotoUnreadable", "Group.PhotoType", "Group.PhotoTooBig" }, k => Assert.NotEqual(k, Loc.T(k)));
    }

    static GroupViewModel OpenWithSheet(LoadSession session, bool imperial = false)
    {
        var vm = new GroupViewModel { Prefs = new Prefs() };
        vm.Open(session, imperial);
        vm.NewSheetCommand.Execute(null);
        return vm;
    }

    [Fact]
    public async Task A_photo_the_scale_and_a_dragged_shot_are_each_one_undo_step_and_the_figures_follow_GMPs()
    {
        using var session = LoadSession.Open(Example);
        var vm = OpenWithSheet(session);
        string path = Photo("png");
        vm.PickPhoto = () => Task.FromResult<string?>(path);

        vm.Pick(0.5, 0.5, remove: false);
        vm.Pick(0.56, 0.47, remove: false);
        vm.Pick(0.46, 0.55, remove: false);
        int shots = vm.Group!.Points.Count;

        // the photo replaces the plain target; shots stay, and the scale starts over
        await vm.LoadPhotoCommand.ExecuteAsync(null);
        Assert.Equal("png", vm.Sheet!.Picture!.Type);
        Assert.Equal((300, 200), (vm.Sheet.Picture.Width, vm.Sheet.Picture.Height));
        Assert.Equal(shots, vm.Group!.Points.Count);
        Assert.False(vm.HasScale);
        Assert.True(vm.NoScale);
        Assert.True(vm.ReferenceMode);   // the next thing to do is to say how far apart two points are

        // two clicks a known distance apart, then the distance
        vm.Pick(0.2, 0.5, remove: false);
        Assert.Equal(Loc.T("Group.RefSecond"), vm.RefStep);
        vm.Pick(0.8, 0.5, remove: false);
        Assert.True(vm.RefReady);
        vm.RefDistanceText = "120";   // mm
        vm.SetScaleCommand.Execute(null);
        Assert.True(vm.HasScale);
        Assert.False(vm.ReferenceMode);
        // 0.6 of 300 px = 180 px = 120 mm
        Assert.Equal(120.0 / 180, vm.Sheet!.MmPerPixelOf(vm.Group), 9);

        // the figures are GMP's own, from the sheet as stored
        var st = ShotGroupStats.Of(vm.Sheet, vm.Group!)!;
        var f = ShotGroups.Figures(vm.Sheet, vm.Group!)!;
        Assert.Equal(st.EsMm, f.EsMm, 9);
        Assert.Equal(st.MeanRadiusPx * st.MmPerPixel, f.MeanRadiusMm, 9);

        // a drag is one write: undo puts the shot back in one step
        var before = vm.Group!.Points[1];
        vm.MoveShot(1, 0.7, 0.3);
        Assert.Equal((0.7, 0.3), (vm.Group!.Points[1].X, vm.Group.Points[1].Y));
        session.Undo();
        vm.Open(session, false);
        Assert.Equal((before.X, before.Y), (vm.Group!.Points[1].X, vm.Group.Points[1].Y));
        Assert.True(vm.HasScale);   // the scale was a step before, and is still there

        // moving a shot onto itself writes nothing; the view clamps onto the picture
        vm.MoveShot(1, before.X, before.Y);
        vm.MoveShot(1, 2, -1);
        Assert.Equal((1.0, 0.0), (vm.Group!.Points[1].X, vm.Group.Points[1].Y));
    }

    [Fact]
    public async Task A_photo_that_arrives_after_the_sheet_was_closed_or_another_opened_is_dropped()
    {
        using var session = LoadSession.Open(Example);
        var vm = OpenWithSheet(session);
        var gate = new TaskCompletionSource<string?>();
        vm.PickPhoto = () => gate.Task;
        var plain = vm.Sheet!.Picture!.Data;

        var run = vm.LoadPhotoCommand.ExecuteAsync(null);
        vm.Close();
        gate.SetResult(Photo("jpg"));
        await run;
        Assert.Equal(plain, ShotGroups.Sheets(session.Doc)[0].Sheet.Picture!.Data);

        // reopened meanwhile: the answer belongs to the earlier opening
        var gate2 = new TaskCompletionSource<string?>();
        vm.PickPhoto = () => gate2.Task;
        vm.Open(session, false);
        var run2 = vm.LoadPhotoCommand.ExecuteAsync(null);
        vm.Close();
        vm.Open(session, false);
        gate2.SetResult(Photo("png"));
        await run2;
        Assert.Equal(plain, ShotGroups.Sheets(session.Doc)[0].Sheet.Picture!.Data);
    }

    [Fact]
    public async Task A_photo_goes_into_the_load_as_GMP_stores_it_and_survives_a_save_and_a_reopen_unchanged()
    {
        using var session = LoadSession.Open(Example);
        var vm = OpenWithSheet(session);
        string path = Photo("jpg");
        vm.PickPhoto = () => Task.FromResult<string?>(path);
        vm.Pick(0.5, 0.5, remove: false);
        await vm.LoadPhotoCommand.ExecuteAsync(null);
        vm.Pick(0.3, 0.5, remove: false);
        vm.Pick(0.7, 0.5, remove: false);
        vm.RefDistanceText = "100";
        vm.SetScaleCommand.Execute(null);
        vm.AddNoteCommand.Execute(null);
        Assert.Single(vm.Group!.Notes);

        string file = Path.Combine(TestHome.NewFolder("photoload"), "load.grtload");
        GrtLoadFile.Save(session.Doc, file);
        var back = GrtLoadFile.Open(file);
        var read = Assert.Single(ShotGroups.Sheets(back));
        Assert.Equal("jpeg", read.Sheet.Picture!.Type);
        Assert.Equal(File.ReadAllBytes(path), read.Sheet.Picture.Data);   // the photo is embedded: no sidecar file
        Assert.Equal(100, read.Sheet.Groups[0].Reference!.DistanceMm, 9);
        Assert.Single(read.Sheet.Groups[0].Notes);

        // GMP's own writer gives back the tab as it was stored (byte for byte)
        var tab = LoadAppendix.Read(back).OfType<ShotGroupTab>().Single();
        string stored = LoadAppendix.Element(back, tab.Position)!.ToString();
        string again = Path.Combine(TestHome.NewFolder("photoload2"), "load.grtload");
        GrtLoadFile.Save(back, again);
        Assert.Equal(stored, LoadAppendix.Element(GrtLoadFile.Open(again), tab.Position)!.ToString());
        // and GMP's own sheet reader and writer, the shot group tab's path, give the same tab (layout aside)
        var element = LoadAppendix.Element(back, tab.Position)!;
        Assert.Equal(System.Xml.Linq.XElement.Parse(stored).ToString(System.Xml.Linq.SaveOptions.DisableFormatting),
            ShotGroupFile.Element(ShotGroupFile.Sheet(element), (int)element.Attribute("index")!).ToString(System.Xml.Linq.SaveOptions.DisableFormatting));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(file)!));   // nothing but the load
    }

    [Fact]
    public void Notes_rings_and_scoring_use_GMPs_figures_and_one_undo_step_each()
    {
        using var session = LoadSession.Open(Example);
        var vm = OpenWithSheet(session);
        vm.Pick(0.5, 0.5, remove: false);          // on the centre: ring 10 scores 10
        vm.Pick(0.5 + 15.0 / 200, 0.5, remove: false);   // 15 mm out on a 200 mm target: second ring at 10 mm spacing, score 9
        vm.Pick(0.5 + 95.0 / 200, 0.5, remove: false);   // 95 mm out: tenth ring

        vm.AddNoteCommand.Execute(null);
        var n = vm.Group!.Notes[0];
        Assert.Equal(Loc.T("Group.NoteNew"), n.Text);
        Assert.InRange(n.X, 0, 1);
        session.Undo();   // the note, in one step
        vm.Open(session, false);
        Assert.Empty(vm.Group!.Notes);

        // rings only with a scale; ten of them, 10 mm apart by default
        vm.RingsOn = true;
        Assert.NotNull(vm.Picture!.Rings);
        Assert.Equal(ShotGroups.RingCount, vm.Picture.Rings!.Count);
        Assert.Equal(10 / (ShotGroups.TargetMm / ShotGroups.TargetPx) / ShotGroups.TargetPx, vm.Picture.Rings.Spacing, 9);

        vm.ScoreByRingsCommand.Execute(null);
        var scores = vm.Group!.Points.Select(p => p.Score).ToArray();
        Assert.Equal(["10", "9", "1"], scores);
        session.Undo();
        vm.Open(session, false);
        Assert.All(vm.Group!.Points, p => Assert.True(string.IsNullOrEmpty(p.Score)));
    }

    // ── the card as a PDF ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The example's notes deleted: then the load has nothing extra to ask about and Print goes straight out.</summary>
    static void NoNotes(ShellViewModel shell)
    {
        foreach (var n in Ogive.Core.Notes.List(shell.Session!.Doc)) Ogive.Core.Notes.Delete(shell.Session.Doc, n.Id);
        Assert.Empty(Ogive.Core.Notes.List(shell.Session.Doc));
    }

    static LoadCardModel Card(out ShellViewModel shell)
    {
        shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        shell.Canvas.Show(shell.Session!.RunNow());
        return shell.LoadCard()!;
    }

    /// <summary>The PDF's streams, inflated, as Latin-1 text (the content streams and the font maps).</summary>
    static string Streams(byte[] pdf)
    {
        var all = new StringBuilder();
        string raw = Encoding.Latin1.GetString(pdf);
        int at = 0;
        while ((at = raw.IndexOf("stream", at, StringComparison.Ordinal)) >= 0)
        {
            int start = at + 6;
            if (raw[start] == '\r') start++;
            if (raw[start] == '\n') start++;
            int end = raw.IndexOf("endstream", start, StringComparison.Ordinal);
            if (end < 0) break;
            try
            {
                using var z = new ZLibStream(new MemoryStream(pdf, start, end - start), CompressionMode.Decompress);
                using var o = new MemoryStream();
                z.CopyTo(o);
                all.Append(Encoding.Latin1.GetString(o.ToArray())).Append('\n');
            }
            catch (InvalidDataException) { }
            at = end + 9;
        }
        return all.ToString();
    }

    [Theory]
    [InlineData(CardPaper.A4, 595.28, 841.89)]
    [InlineData(CardPaper.Letter, 612, 792)]
    public void The_card_is_one_page_of_real_text_and_paths_on_the_chosen_paper(CardPaper paper, double w, double h)
    {
        var card = Card(out var shell);
        using var _ = shell;
        byte[] pdf = CardPdf.ToBytes(card, paper);
        string raw = Encoding.Latin1.GetString(pdf);
        Assert.StartsWith("%PDF-", raw);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(raw, @"/Type\s*/Page\b"));
        var box = System.Text.RegularExpressions.Regex.Match(raw, @"/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)\s*\]");
        Assert.True(box.Success);
        Assert.Equal(w, double.Parse(box.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 0);
        Assert.Equal(h, double.Parse(box.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), 0);

        // a picture of the card would be one big image; this has none, and has text operators and font maps instead
        Assert.DoesNotContain("/Subtype /Image", raw);
        Assert.DoesNotContain("/Subtype/Image", raw);
        string streams = Streams(pdf);
        Assert.Matches(@"BT\b", streams);
        Assert.Matches(@"(Tj|TJ)\b", streams);
        Assert.Matches("beginbf(range|char)", streams);
        Assert.Contains("/ToUnicode", raw);
        Assert.Contains("/Title", raw);
    }

    [Fact]
    public void The_text_in_the_PDF_can_be_selected_and_read_back_when_a_PDF_text_tool_is_there()
    {
        var card = Card(out var shell);
        using var _ = shell;
        string dir = TestHome.NewFolder("pdftext");
        string pdf = Path.Combine(dir, "card.pdf");
        CardPdf.Write(card, pdf, CardPaper.A4);
        string? tool = new[] { "/opt/homebrew/bin/pdftotext", "/usr/bin/pdftotext", "/usr/local/bin/pdftotext" }.FirstOrDefault(File.Exists);
        if (tool == null) return;   // the structural checks above stand in
        var run = Process.Start(new ProcessStartInfo(tool, [pdf, "-"]) { RedirectStandardOutput = true, UseShellExecute = false })!;
        string text = run.StandardOutput.ReadToEnd();
        run.WaitForExit();
        Assert.Contains(card.Title, text);
        Assert.Contains(card.Footer, text);
        Assert.Contains(card.PressureText, text);
        Assert.Contains(card.VelocityText, text);
        foreach (var row in card.Left.Concat(card.Right).SelectMany(g => g.Rows).Take(6)) Assert.Contains(row.Value, text);
    }

    [Fact]
    public void Letter_and_A4_both_keep_the_card_on_one_page_with_the_stripe_at_the_foot()
    {
        var card = Card(out var shell);
        using var _ = shell;
        // with the extras too: the card is at its tallest
        var tall = shell.LoadCard(true, true)!;
        foreach (var c in new[] { card, tall })
            foreach (var paper in new[] { CardPaper.A4, CardPaper.Letter })
            {
                string raw = Encoding.Latin1.GetString(CardPdf.ToBytes(c, paper));
                Assert.Single(System.Text.RegularExpressions.Regex.Matches(raw, @"/Type\s*/Page\b"));
            }
        Assert.Equal(CardPaper.Letter, CardPapers.Parse("letter"));
        Assert.Equal(CardPaper.A4, CardPapers.Parse(null));
        Assert.Equal(CardPaper.A4, CardPapers.Parse("whatever"));
        Assert.Equal("letter", CardPapers.Key(CardPaper.Letter));
    }

    [Fact]
    public void A_shot_group_photo_is_the_card_PDFs_only_picture()
    {
        using var shell = TestHome.Shell();
        Assert.True(shell.OpenPath(Example));
        var session = shell.Session!;
        var vm = OpenWithSheet(session);
        vm.Pick(0.5, 0.5, remove: false);
        vm.Pick(0.55, 0.52, remove: false);
        Assert.True(ShotGroups.SetShowInReport(session.Doc, ShotGroups.Sheets(session.Doc)[0].Id, true));
        shell.Canvas.Show(session.RunNow());
        var card = shell.LoadCard(false, true)!;
        Assert.NotNull(card.ShotGroup);
        string raw = Encoding.Latin1.GetString(CardPdf.ToBytes(card, CardPaper.A4));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(raw, @"/Subtype\s*/Image"));
    }

    // ── paper is remembered; print ───────────────────────────────────────────────────────────────────────────────

    sealed class Host : IShellHost
    {
        public (string Path, CardPaper Paper)? Saved;
        public Task<IReadOnlyList<string>> PickOpenAsync() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveTableAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveCardAsync(string suggestedName) => Task.FromResult<string?>(Path.Combine(TestHome.NewFolder("savecard"), "card.pdf"));
        public void SaveCard(LoadCardModel card, string path, CardPaper paper) { CardPdf.Write(card, path, paper); Saved = (path, paper); }
        public Task CopyTextAsync(string text) => Task.CompletedTask;
        public void ApplyTheme(bool dark) { }
        public void ApplyMotion(bool on) { }
    }

    [Fact]
    public async Task The_paper_choice_is_used_for_the_file_and_remembered()
    {
        var card = Card(out var shell);
        using var _ = shell;
        var host = new Host();
        shell.Host = host;
        Assert.Equal("a4", shell.Prefs.CardPaper);

        await shell.SaveCardAsync();
        Assert.True(shell.CardExtra.IsOpen);
        Assert.True(shell.CardExtra.IsA4);
        shell.CardExtra.UseLetterCommand.Execute(null);
        shell.CardExtra.SaveCommand.Execute(null);
        await shell.CardWork;
        Assert.Equal(CardPaper.Letter, host.Saved!.Value.Paper);
        Assert.Equal("letter", shell.Prefs.CardPaper);
        Assert.Contains("612", Encoding.Latin1.GetString(File.ReadAllBytes(host.Saved.Value.Path)));

        // next time the sheet comes up on Letter
        await shell.SaveCardAsync();
        Assert.True(shell.CardExtra.IsLetter);
        shell.CardExtra.UseA4Command.Execute(null);
        shell.CardExtra.Close();
        Assert.Equal("letter", shell.Prefs.CardPaper);   // cancelling keeps what was chosen before
    }

    sealed class FailingHost(Exception fail) : IShellHost
    {
        public Task<IReadOnlyList<string>> PickOpenAsync() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveTableAsync(string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> PickSaveCardAsync(string suggestedName) => Task.FromResult<string?>(Path.Combine(TestHome.NewFolder("savecard"), "card.png"));
        public void SaveCard(LoadCardModel card, string path, CardPaper paper) => throw fail;
        public Task CopyTextAsync(string text) => Task.CompletedTask;
        public void ApplyTheme(bool dark) { }
        public void ApplyMotion(bool on) { }
    }

    /// <summary>The card is written off the screen's thread, where nothing else watches it. Any
    /// failure, the unexpected ones too (the picture's surface, a font), is a notice in the user's words with the
    /// system's text in its details, never silence and never only a toast; a print asked for while one runs is ignored.</summary>
    [Fact]
    public async Task A_card_that_cannot_be_saved_or_printed_says_so_in_a_notice()
    {
        var card = Card(out var shell);
        using var _ = shell;
        foreach (var fail in new Exception[] { new InvalidOperationException("No surface for the card picture."), new IOException("disk full") })
        {
            shell.Host = new FailingHost(fail);
            await shell.SaveCardAsync();
            Assert.True(shell.CardExtra.IsOpen);
            shell.CardExtra.SaveCommand.Execute(null);
            await shell.CardWork;   // never faulted: the failure is said, not thrown
            Assert.True(shell.ConfirmOpen, $"no notice for {fail.GetType().Name}");
            string reason = fail is IOException ? Trouble.Reason(fail) : Loc.T("Common.Trouble.Other");
            Assert.Equal(Loc.F("Shell.CouldntSave0", reason), shell.ConfirmTitle);
            Assert.Contains(fail.Message, shell.ConfirmText);
            shell.Answer("cancel");
        }

        var (start, verb) = (CardPrinter.Start, CardPrinter.HasPrintVerb);
        try
        {
            CardPrinter.HasPrintVerb = () => false;
            CardPrinter.Start = _ => throw new ArgumentException("bad path");
            await shell.PrintCardAsync();
            if (shell.CardExtra.IsOpen) shell.CardExtra.PrintCommand.Execute(null);
            await shell.CardWork;
            Assert.True(shell.ConfirmOpen);
            Assert.Equal(Loc.F("Card.CouldNotPrint0", Loc.T("Common.Trouble.Other")), shell.ConfirmTitle);
            shell.Answer("cancel");

            CardPrinter.Start = _ => false;   // no app opens it: a notice too, not a toast
            await shell.PrintCardAsync();
            if (shell.CardExtra.IsOpen) shell.CardExtra.PrintCommand.Execute(null);
            await shell.CardWork;
            Assert.True(shell.ConfirmOpen);
            Assert.Equal(Loc.T("Card.CouldNotPrint"), shell.ConfirmTitle);
            shell.Answer("cancel");

            // a second print while the first is still being made is not a second job (on the load without its notes,
            // which would be asked about first)
            NoNotes(shell);
            var gate = new ManualResetEventSlim();
            int started = 0;
            CardPrinter.Start = _ => { Interlocked.Increment(ref started); gate.Wait(10_000); return true; };
            var asked = shell.PrintCardAsync();   // straight to the printer: this load has nothing extra to ask about
            Assert.False(shell.CardExtra.IsOpen);
            var first = shell.CardWork;
            Assert.False(first.IsCompleted);
            var again = shell.PrintCardAsync();
            Assert.True(again.IsCompleted);
            Assert.Same(first, shell.CardWork);
            gate.Set();
            await asked;
            Assert.Equal(1, started);
        }
        finally { (CardPrinter.Start, CardPrinter.HasPrintVerb) = (start, verb); }
    }

    [Fact]
    public void Print_uses_the_Windows_print_verb_and_elsewhere_opens_the_PDF_and_says_so()
    {
        var (start, verb) = (CardPrinter.Start, CardPrinter.HasPrintVerb);
        try
        {
            var seen = new List<ProcessStartInfo>();
            CardPrinter.Start = i => { seen.Add(i); return true; };

            CardPrinter.HasPrintVerb = () => true;
            Assert.Equal(PrintResult.Printed, CardPrinter.Print("/tmp/card.pdf"));
            Assert.Equal("print", seen[^1].Verb);
            Assert.True(seen[^1].UseShellExecute);

            CardPrinter.HasPrintVerb = () => false;
            Assert.Equal(PrintResult.Opened, CardPrinter.Print("/tmp/card.pdf"));
            Assert.Contains("/tmp/card.pdf", seen[^1].FileName + string.Join(' ', seen[^1].ArgumentList));
            Assert.NotEqual("print", seen[^1].Verb);

            // a PDF program that cannot print: Windows falls back to opening it
            CardPrinter.HasPrintVerb = () => true;
            int calls = 0;
            CardPrinter.Start = i => ++calls > 1;
            Assert.Equal(PrintResult.Opened, CardPrinter.Print("/tmp/card.pdf"));

            CardPrinter.Start = _ => false;
            Assert.Equal(PrintResult.Failed, CardPrinter.Print("/tmp/card.pdf"));
        }
        finally { (CardPrinter.Start, CardPrinter.HasPrintVerb) = (start, verb); }
    }

    [Fact]
    public async Task The_Print_action_makes_the_PDF_on_the_remembered_paper_and_the_status_line_says_what_was_done()
    {
        var (start, verb) = (CardPrinter.Start, CardPrinter.HasPrintVerb);
        try
        {
            var card = Card(out var shell);
            using var _ = shell;
            shell.Host = new Host();
            shell.Prefs.CardPaper = "letter";
            NoNotes(shell);   // notes are asked about first
            string? printed = null;
            CardPrinter.Start = i => { printed = i.Verb == "print" ? i.FileName : i.ArgumentList.LastOrDefault() ?? i.FileName; return true; };

            CardPrinter.HasPrintVerb = () => true;
            await shell.PrintCardAsync();
            Assert.False(shell.CardExtra.IsOpen);   // nothing to ask: straight to the printer
            Assert.Equal(Loc.T("Card.SentToPrinter"), shell.Toast);
            Assert.EndsWith(".pdf", printed);
            Assert.Contains("612", Encoding.Latin1.GetString(File.ReadAllBytes(printed!)));
            // In the tests' own print folder, never the real temp folder
            Assert.Equal(Path.GetFullPath(TestHome.PrintRoot), Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(printed!))));

            CardPrinter.HasPrintVerb = () => false;
            await shell.PrintCardAsync();
            Assert.Equal(Loc.T("Card.OpenedToPrint"), shell.Toast);

            CardPrinter.Start = _ => false;
            await shell.PrintCardAsync();
            Assert.True(shell.ConfirmOpen);   // A notice, not a toast
            Assert.Equal(Loc.T("Card.CouldNotPrint"), shell.ConfirmTitle);
            shell.Answer("cancel");

            // and it is in the search box under Card, not Shell
            shell.ShowPalette();
            shell.Palette.Query = Loc.T("Card.Print");
            Assert.Contains(shell.Palette.Items, i => i.Title == Loc.T("Card.Print"));
        }
        finally { (CardPrinter.Start, CardPrinter.HasPrintVerb) = (start, verb); }
    }
}
