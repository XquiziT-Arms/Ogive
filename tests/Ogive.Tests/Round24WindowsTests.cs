extern alias shellex;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Media;
using Grt.Core;
using Grt.Engine;
using Ogive.Core;
using Ogive.Design;
using Ogive.Features.Shell;
using Ogive.Platform;
using Ogive.Setup;
using shellex::Ogive.ShellEx;
using ShellLang = shellex::Ogive.Setup.SetupLang;

namespace Ogive.Tests;

/// <summary>The look that follows the system, the taskbar's runs and jump list, the window moved
/// between screens, the Explorer handlers' numbers and drawing, and the per-user installer, all tested without Windows.</summary>
public class Round24WindowsTests
{
    static readonly SetupLang En = SetupLang.Load(typeof(Installer).Assembly, "en", CultureInfo.InvariantCulture);
    static readonly ShellLang ShellEn = ShellLang.Load(typeof(LoadPreview).Assembly, "en", CultureInfo.InvariantCulture);

    // ---- the look ----

    [Fact]
    public void The_theme_setting_keeps_Ogives_own_colours_unless_it_follows_the_system()
    {
        var system = new SystemLookInput(true, Color.Parse("#0078D4"), false, null);
        var light = SystemLook.Resolve("light", system);
        Assert.False(light.Dark);
        Assert.Same(Palette.Light, light.LightSet);
        Assert.Null(light.LightSet.SystemAccent);
        var dark = SystemLook.Resolve("dark", new SystemLookInput(false, null, false, null));
        Assert.True(dark.Dark);
        var follow = SystemLook.Resolve(SystemLook.Follow, system);
        Assert.True(follow.Dark);
        Assert.NotNull(follow.DarkSet.SystemAccent);
        Assert.Equal(follow.DarkSet.SystemAccent, follow.DarkSet.Mark);
        Assert.False(SystemLook.Resolve(SystemLook.Follow, new SystemLookInput(false, null, false, null)).Dark);
        // a system that says nothing: following keeps dark, Ogive's first look
        Assert.True(SystemLook.Resolve(SystemLook.Follow, null).Dark);
    }

    [Theory]
    [InlineData("#0078D4")]
    [InlineData("#FFFF00")]
    [InlineData("#101010")]
    [InlineData("#FFFFFF")]
    [InlineData("#00FF00")]
    public void The_system_accent_always_holds_3_to_1_on_the_window_and_on_a_card(string accent)
    {
        foreach (var p in new[] { Palette.Dark, Palette.Light })
        {
            var mark = SystemLook.WithAccent(p, Color.Parse(accent)).Mark;
            Assert.True(Palette.Contrast(mark, p.Bg) >= 3, $"{accent} on {p.Bg}");
            Assert.True(Palette.Contrast(mark, p.Surface) >= 3, $"{accent} on {p.Surface}");
        }
        Assert.Null(SystemLook.WithAccent(Palette.Dark, Colors.Transparent).SystemAccent);
    }

    [Fact]
    public void High_contrast_wins_whatever_the_setting_and_every_colour_holds_on_the_window()
    {
        foreach (var theme in new[] { "dark", "light", SystemLook.Follow })
            foreach (var colors in new[] { SystemColors.Black, SystemColors.White, null })
            {
                var look = SystemLook.Resolve(theme, new SystemLookInput(false, null, true, colors));
                Assert.True(look.HighContrast);
                Assert.Same(look.DarkSet, look.LightSet);
                var p = look.DarkSet;
                Assert.True(Palette.Contrast(p.Text, p.Bg) >= 4.5);
                Assert.True(Palette.Contrast(p.TextMuted, p.Bg) >= 4.5);
                Assert.True(Palette.Contrast(p.Accent, p.Bg) >= 3);
                Assert.True(Palette.Contrast(p.Velocity, p.Bg) >= 3);
                Assert.True(Palette.Contrast(p.Danger, p.Bg) >= 3);
            }
        // a scheme whose own text would not hold gets black or white text
        var bad = SystemColors.Black with { WindowText = Color.Parse("#111111") };
        Assert.Equal(Colors.White, SystemLook.HighContrast(bad).Text);
    }

    [Fact]
    public void Windows_system_colours_are_read_from_their_COLORREF_order()
    {
        var c = OsLook.WindowsColors(i => i switch { 5 => 0x00000000u, 8 => 0x00FFFFFFu, 13 => 0x00FFEB1Au, 26 => 0x0000FFFFu, _ => 0x00808080u });
        Assert.Equal(Color.Parse("#000000"), c.Window);
        Assert.Equal(Color.Parse("#FFFFFF"), c.WindowText);
        Assert.Equal(Color.Parse("#1AEBFF"), c.Highlight);   // 0x00BBGGRR
        Assert.Equal(Color.Parse("#FFFF00"), c.HotLight);
    }

    [Fact]
    public void A_new_user_on_Windows_follows_the_system_and_everyone_else_keeps_the_setting()
    {
        Assert.Equal(SystemLook.Follow, WindowsShell.FirstTheme(false, true, "dark"));
        Assert.Equal("dark", WindowsShell.FirstTheme(true, true, "dark"));
        Assert.Equal("light", WindowsShell.FirstTheme(false, false, "light"));
    }

    [Fact]
    public void Following_the_system_is_a_search_box_action_and_a_switch_of_theme_by_hand_keeps_its_own_word()
    {
        using var shell = TestHome.Shell();
        shell.Prefs.Theme = "dark";
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Win.Theme.Follow");
        var item = shell.Palette.Items.First(i => i.Title == Loc.T("Win.Theme.Follow"));
        int told = 0;
        shell.ThemeSettingChanged += () => told++;
        item.Run();
        Assert.True(shell.FollowSystemTheme);
        Assert.Equal(SystemLook.Follow, shell.Prefs.Theme);
        Assert.Equal(1, told);
        shell.FollowedDark(false);
        Assert.False(shell.Dark);
        Assert.Equal(SystemLook.Follow, shell.Prefs.Theme);   // the setting stays "system"
        shell.ShowPalette();
        shell.Palette.Query = Loc.T("Win.Theme.StopFollowing");
        shell.Palette.Items.First(i => i.Title == Loc.T("Win.Theme.StopFollowing")).Run();
        Assert.Equal("light", shell.Prefs.Theme);   // keeps what the system had shown
        shell.FollowedDark(true);
        Assert.False(shell.Dark);   // no longer following
    }

    // ---- the window moved between screens ----

    [Fact]
    public void A_window_moved_to_a_smaller_screen_is_fitted_to_it_and_moved_onto_it()
    {
        var work = new PixelRect(1920, 0, 1280, 800);   // a second screen at 100 %
        var (pos, size, least) = MainWindow.DpiMove(new PixelPoint(2600, 300), new Size(1440, 900), work, 1.0, new Size(1100, 700));
        Assert.True(size.Width <= 1280 && size.Height <= 800);
        Assert.True(least.Width <= 1280 && least.Height <= 800);
        Assert.True(pos.X >= work.X && pos.X + (int)Math.Ceiling(size.Width) <= work.Right);
        Assert.True(pos.Y >= work.Y && pos.Y + (int)Math.Ceiling(size.Height) <= work.Bottom);
        // at 150 % the same pixels hold two thirds of the units
        var (_, scaled, _) = MainWindow.DpiMove(new PixelPoint(0, 0), new Size(1440, 900), new PixelRect(0, 0, 1920, 1080), 1.5, new Size(1100, 700));
        Assert.True(scaled.Width <= 1280.001 && scaled.Height <= 720.001);
        // a window that fits stays where it is
        var stay = MainWindow.DpiMove(new PixelPoint(100, 100), new Size(800, 600), new PixelRect(0, 0, 2560, 1440), 1.0, new Size(600, 400));
        Assert.Equal(new PixelPoint(100, 100), stay.Position);
        Assert.Equal(new Size(800, 600), stay.Size);
        // nonsense from the system changes nothing
        Assert.Equal(new Size(800, 600), MainWindow.DpiMove(new PixelPoint(0, 0), new Size(800, 600), new PixelRect(0, 0, 0, 0), double.NaN, new Size(600, 400)).Size);
    }

    // ---- the jump list ----

    static RecentLoad Recent(string path, string title = "T", string caliber = "6.5 CM", string powder = "H4350") =>
        new(path, title, caliber, "Berger", powder, 0.0026, 820, 3800, 4300, [1, 2, 1], new DateTime(2026, 12, 1));

    [Fact]
    public void The_jump_list_holds_the_newest_loads_that_are_still_there_once_each()
    {
        var recent = new List<RecentLoad>
        {
            Recent(@"C:\Loads\a.grtload", "A"), Recent(@"C:\Loads\gone.grtload"), Recent(@"C:\Loads\A.GRTLOAD", "again"),
            Recent(@"C:\Loads\notes.txt"), Recent("C:\\Loads\\quote\".grtload"), Recent(@"C:\Loads\removed.grtload"),
            Recent("/Loads/b.gmpload", "  ", "", ""),
        };
        for (int i = 0; i < 20; i++) recent.Add(Recent($@"C:\Loads\more {i}.grtload"));
        var items = JumpList.Plan(recent, p => !p.Contains("gone"), [@"C:\Loads\removed.grtload"]);
        Assert.Equal(JumpList.Max, items.Count);
        Assert.Equal(@"C:\Loads\a.grtload", items[0].Path);
        Assert.Equal("A", items[0].Title);
        Assert.StartsWith("6.5 CM · H4350\n", items[0].Detail);
        Assert.Equal("b", items[1].Title);   // no title: the file's name
        Assert.Equal("/Loads/b.gmpload", items[1].Detail);
        Assert.DoesNotContain(items, i => i.Path.Contains("gone") || i.Path.Contains("removed") || i.Path.Contains('"') || i.Path.EndsWith(".txt"));
        Assert.Empty(JumpList.Plan(recent, _ => throw new IOException()));
    }

    [Theory]
    [InlineData(@"C:\Loads\a.grtload")]
    [InlineData(@"C:\Loads\-starts with a dash.grtload")]
    [InlineData(@"\\server\share\ü ö.gmpload")]
    public void A_jump_list_items_arguments_name_its_file_and_read_back(string path)
    {
        string args = JumpList.Arguments(path);
        Assert.StartsWith("-- ", args);
        Assert.Equal(path, JumpList.PathOf(args));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"C:\\a.grtload\"")]
    [InlineData("-- \"\"")]
    [InlineData("-- \"a\"b\"")]
    [InlineData("--open C:\\a.grtload")]
    public void Other_arguments_name_no_file(string args) => Assert.Null(JumpList.PathOf(args));

    // ---- strings ----

    static readonly string[] WinKeys =
    [
        "Win.Theme.Follow", "Win.Theme.FollowDetail", "Win.Theme.StopFollowing", "Win.Theme.StopFollowingDetail",
        "Win.Theme.FollowingNow", "Win.Theme.OwnNow", "Win.Run.Ladder", "Win.Run.Grid", "Win.Run.MonteCarlo", "Win.Run.Any",
        "Win.JumpList.Recent", "Win.Preview.ModelEstimate", "Win.Preview.NoCurve", "Win.Preview.Peak", "Win.Preview.Velocity",
        "Win.Preview.Limit", "Win.Setup.Title", "Win.Setup.Confirm", "Win.Setup.CloseFirst", "Win.Setup.Done", "Win.Setup.Failed",
        "Win.Setup.NoBuild", "Win.Setup.UninstallConfirm", "Win.Setup.RemoveData", "Win.Setup.Removed", "Win.Setup.Kept",
        "Win.Setup.UninstallFailed", "Win.Setup.Damaged", "Win.Setup.LoadType",
    ];

    [Fact]
    public void Every_windows_text_is_in_every_language_with_its_holes_and_no_banned_word()
    {
        var english = Loc.Texts("en");
        var hole = new Regex(@"\{\d+\}");
        foreach (var (code, _) in Loc.Languages)
        {
            var texts = Loc.Texts(code);
            foreach (var key in WinKeys)
            {
                Assert.True(texts.TryGetValue(key, out var s) && !string.IsNullOrWhiteSpace(s), $"{code}: {key}");
                Assert.Equal(string.Join(",", hole.Matches(english[key]).Select(m => m.Value).Order()),
                    string.Join(",", hole.Matches(s!).Select(m => m.Value).Order()));
                Assert.DoesNotMatch(@"\bGRT\b|\bCUP\b", s!);
                if (code != "en" && !key.StartsWith("Win.Setup.Title", StringComparison.Ordinal)) Assert.NotEqual(english[key], s);
            }
        }
        foreach (var key in WinKeys)
            Assert.DoesNotMatch(@"(?i)\b(safe|best|recommended|optimal)\b", english[key]);
        Assert.Contains("Gordon's Reloading Tool", english["Win.Setup.LoadType"]);
    }

    [Fact]
    public void Setup_and_the_handlers_carry_every_language_and_pick_it_by_Ogives_rule()
    {
        var codes = SetupLang.Codes(typeof(Installer).Assembly);
        Assert.Equal(Loc.Languages.Select(l => l.Code).Order(StringComparer.Ordinal), codes);
        Assert.Equal(codes, ShellLang.Codes(typeof(LoadPreview).Assembly));
        foreach (var name in new[] { "de-DE", "es-MX", "es-ES", "pt-BR", "pt-PT", "nn-NO", "nb-NO", "zh-CN", "fr-CA", "sw-KE", "en-US", "ja-JP", "" })
        {
            var c = CultureInfo.GetCultureInfo(name);
            Assert.Equal(Loc.Match(c), SetupLang.Match(c, codes));
        }
        var de = SetupLang.Load(typeof(Installer).Assembly, "de", CultureInfo.InvariantCulture);
        Assert.Equal(Loc.Texts("de")["Win.Setup.LoadType"], de.T("Win.Setup.LoadType"));
        Assert.Equal("Win.Nothing", de.T("Win.Nothing"));
    }

    [Fact]
    public void Setup_reads_Ogives_language_and_units_from_its_settings_and_survives_a_bad_file()
    {
        string dir = TestHome.NewFolder("setup-prefs");
        string file = Path.Combine(dir, "prefs.json");
        File.WriteAllText(file, """{"Language":"fi","Imperial":false}""");
        Assert.Equal(("fi", false), SetupLang.ReadPrefs(file));
        File.WriteAllText(file, "{ not json");
        var (_, imperial) = SetupLang.ReadPrefs(file);
        Assert.True(imperial);
        Assert.Equal(("", true), SetupLang.ReadPrefs(Path.Combine(dir, "none.json")));
    }

    // ---- no internet ----

    static string Src([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src"));

    /// <summary>The update check is the one thing that goes online,
    /// and its network code lives in this file only. Nothing else may.</summary>
    internal static readonly string[] OnlineFiles = [Path.Combine("Ogive", "Core", "UpdateInfo.cs")];

    [Fact]
    public void Nothing_Ogive_ships_talks_to_the_internet_but_the_update_check()
    {
        var banned = new Regex(@"\b(HttpClient|WebClient|WebRequest|HttpWebRequest|TcpClient|UdpClient|Socket|Dns\.|ClientWebSocket)\b");
        var hits = new List<string>();
        int allowed = 0;
        foreach (var f in Directory.EnumerateFiles(Src(), "*.cs", SearchOption.AllDirectories))
        {
            if (f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;
            if (OnlineFiles.Contains(Path.GetRelativePath(Src(), f))) { allowed++; continue; }
            foreach (var line in File.ReadLines(f))
            {
                var code = line.TrimStart();
                if (code.StartsWith("//") || code.StartsWith("///") || code.StartsWith('*')) continue;
                if (banned.IsMatch(code)) hits.Add(Path.GetFileName(f) + ": " + code);
            }
        }
        Assert.Empty(hits);
        Assert.Equal(OnlineFiles.Length, allowed);   // the named file is there (a rename would let the scan pass it by)
    }

    // ---- the Explorer handlers ----

    [Theory]
    [MemberData(nameof(GmpLoads.ExampleRows), MemberType = typeof(GmpLoads))]
    public void The_preview_shows_GMPs_Interior_Run_to_the_last_digit(string name)
    {
        using var file = File.OpenRead(GmpLoads.Path_(name));
        string temp = TestHome.NewFolder("preview");
        var data = LoadPreview.Read(file, temp);
        Assert.NotNull(data);
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp));   // its private copy is gone
        var load = GrtLoadFile.Open(GmpLoads.Path_(name)).Snapshot();
        var gmp = Interior.Run(load, new Settings());
        var (w, _) = GrtLoad.Parse(load);
        Assert.Equal(BitConverter.DoubleToInt64Bits(gmp.MaxPressure), BitConverter.DoubleToInt64Bits(data!.MaxPressureBar));
        Assert.Equal(BitConverter.DoubleToInt64Bits(gmp.MuzzleVelocity), BitConverter.DoubleToInt64Bits(data.VelocityMs));
        Assert.Equal(BitConverter.DoubleToInt64Bits(w.pMaxZul), BitConverter.DoubleToInt64Bits(data.MaxAllowedBar));
        Assert.Equal(gmp.Points.Count, data.TimeMs.Length);
        for (int i = 0; i < gmp.Points.Count; i++)
        {
            Assert.Equal(BitConverter.DoubleToInt64Bits(gmp.Points[i].time), BitConverter.DoubleToInt64Bits(data.TimeMs[i]));
            Assert.Equal(BitConverter.DoubleToInt64Bits(gmp.Points[i].pressure), BitConverter.DoubleToInt64Bits(data.PressureBar[i]));
        }
    }

    [Fact]
    public void The_handlers_open_the_file_types_GMP_opens()
    {
        Assert.Equal(GrtLoadFile.Extensions.Order(), Registration.Extensions.Order());
    }

    [Fact]
    public void The_preview_words_label_every_number_a_model_estimate_in_bar_or_psi()
    {
        using var file = File.OpenRead(GmpLoads.Path_(GmpLoads.Examples[0]));
        var data = LoadPreview.Read(file, TestHome.NewFolder("preview-words"))!;
        var imperial = PreviewText.Of(data, "x", ShellEn, imperial: true);
        Assert.Contains("psi", imperial.Numbers[0]);
        Assert.Contains("ft/s", imperial.Numbers[1]);
        Assert.Equal(3, imperial.Numbers.Count);
        Assert.Equal(ShellEn.T("Win.Preview.ModelEstimate"), imperial.Label);
        Assert.Contains("Model estimate", imperial.Label, StringComparison.OrdinalIgnoreCase);
        var metric = PreviewText.Of(data, "x", ShellEn, imperial: false);
        Assert.Contains(" bar", metric.Numbers[0]);
        Assert.Contains("m/s", metric.Numbers[1]);
        Assert.DoesNotContain(imperial.Numbers.Concat(metric.Numbers), n => n.Contains("CUP"));
        Assert.Equal(UnitSet.Imperial.Result(Quantity.Pressure).FromBase(data.MaxPressureBar).ToString("N0", ShellEn.Culture) + " psi",
            imperial.Numbers[0][(imperial.Numbers[0].IndexOf(' ', "Peak pressure".Length) + 1)..]);
        var none = PreviewText.Of(null, "broken", ShellEn, true);
        Assert.Equal("broken", none.Title);
        Assert.Equal([ShellEn.T("Win.Preview.NoCurve")], none.Numbers);
    }

    [Theory]
    [InlineData(380, 600, 1.0, 3)]
    [InlineData(250, 300, 1.0, 3)]
    [InlineData(760, 1200, 2.0, 3)]
    [InlineData(40, 40, 1.5, 1)]
    [InlineData(380, 600, double.NaN, 2)]
    public void The_preview_layout_stays_inside_the_pane(int w, int h, double scale, int numbers)
    {
        var l = PreviewLayout.For(w, h, scale, numbers);
        Assert.Equal(numbers, l.Numbers.Count);
        foreach (var b in new[] { l.Title, l.Subtitle, l.Graph, l.Label }.Concat(l.Numbers))
        {
            Assert.True(b.X >= 0 && b.Width >= 0 && b.X + b.Width <= w, $"{b}");
            Assert.True(b.Height >= 0);
        }
        Assert.True(l.Graph.Height <= l.Graph.Width * 0.75 + 1);
        if (h >= 300) Assert.True(l.Label.Y + l.Label.Height <= h && l.Graph.Height > 0);
    }

    [Fact]
    public void The_handlers_colours_are_Ogives_own()
    {
        static Argb A(Color c) => Argb.Of(c.R, c.G, c.B, c.A);
        foreach (var (look, p) in new[] { (ThumbLook.Dark, Palette.Dark), (ThumbLook.Light, Palette.Light) })
        {
            Assert.Equal(A(p.Surface), look.Card);
            Assert.Equal(A(p.BorderStrong), look.Frame);
            Assert.Equal(A(p.Grid), look.Grid);
            Assert.Equal(A(p.Pressure), look.Curve);
            Assert.Equal(A(p.Danger), look.Limit);
            Assert.Equal(A(p.Text), look.Text);
            Assert.Equal(A(p.TextMuted), look.TextMuted);
            Assert.Equal(look.Curve.Value & 0x00FFFFFF, look.Fill.Value & 0x00FFFFFF);
        }
        Assert.Same(ThumbLook.Dark, ThumbLook.For(Argb.FromColorRef(0x00202020)));
        Assert.Same(ThumbLook.Light, ThumbLook.For(Argb.FromColorRef(0x00FFFFFF)));
        Assert.Equal(Argb.Parse("#FF0000"), Argb.FromColorRef(0x000000FF));
    }

    [Fact]
    public void The_curve_is_drawn_on_the_card_and_a_load_without_one_draws_only_the_card()
    {
        using var file = File.OpenRead(GmpLoads.Path_(GmpLoads.Examples[0]));
        var data = LoadPreview.Read(file, TestHome.NewFolder("raster"))!;
        var px = CurveRaster.Draw(data, 256, 192, ThumbLook.Light);
        Assert.Equal(256 * 192 * 4, px.Length);
        int curve = 0;
        var c = ThumbLook.Light.Curve;
        for (int i = 0; i < px.Length; i += 4)
            if (px[i] == c.B && px[i + 1] == c.G && px[i + 2] == c.R && px[i + 3] == 255) curve++;
        Assert.True(curve > 200, $"{curve} curve pixels");
        Assert.True(Enumerable.Range(0, px.Length / 4).All(i => px[i * 4 + 3] == 255));   // opaque: Explorer's card
        var empty = CurveRaster.Draw(null, 256, 192, ThumbLook.Light);
        for (int i = 0; i < empty.Length; i += 4)
            Assert.False(empty[i] == c.B && empty[i + 1] == c.G && empty[i + 2] == c.R);
        Assert.Equal(4, CurveRaster.Draw(data, 0, -5, ThumbLook.Dark).Length);
        Assert.Equal(4096 * 4096 * 4, CurveRaster.Draw(data, 100_000, 100_000, ThumbLook.Dark).Length);
    }

    // ---- the installer: payload, registry, install and uninstall ----

    [Fact]
    public void The_build_appended_to_the_setup_program_is_found_and_read_back_as_it_was()
    {
        byte[] program = Encoding.ASCII.GetBytes("MZ a program" + new string('x', 5000));
        byte[] zip = Zip(("Ogive/Ogive.exe", "exe"));
        using var output = new MemoryStream();
        Payload.Append(new MemoryStream(program), new MemoryStream(zip), output);
        output.Position = 0;
        var at = Payload.Find(output);
        Assert.Equal(((long)program.Length, (long)zip.Length), at);
        using var slice = new Payload.Slice(new MemoryStream(output.ToArray()), at!.Value.Offset, at.Value.Length);
        var back = new MemoryStream();
        slice.CopyTo(back);
        Assert.Equal(zip, back.ToArray());
        slice.Position = 3;
        Assert.Equal(zip[3], (byte)slice.ReadByte());
        Assert.Null(Payload.Find(new MemoryStream(program)));
        // a trailer that points outside the file
        var bad = output.ToArray();
        BitConverter.GetBytes((long)bad.Length * 2).CopyTo(bad, bad.Length - Payload.TrailerLength);
        Assert.Null(Payload.Find(new MemoryStream(bad)));
    }

    static byte[] Zip(params (string Name, string Text)[] entries)
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (name, text) in entries)
            {
                var e = z.CreateEntry(name);
                if (!name.EndsWith('/')) using (var w = new StreamWriter(e.Open())) w.Write(text);
            }
        return ms.ToArray();
    }

    static string SetupExe(string dir, params (string Name, string Text)[] entries)
    {
        string exe = Path.Combine(dir, "Ogive-setup-" + Guid.NewGuid().ToString("N")[..6] + ".exe");
        using var output = File.Create(exe);
        Payload.Append(new MemoryStream(Encoding.ASCII.GetBytes("MZ setup program")), new MemoryStream(Zip(entries)), output);
        return exe;
    }

    static readonly (string, string)[] Build =
    [
        ("Ogive/", ""), ("Ogive/Ogive.exe", "exe"), ("Ogive/Ogive.dll", "dll"), ("Ogive/Lang/", ""),
        ("Ogive/Explorer/" + ShellExIds.ComHost, "comhost"), ("Ogive/Explorer/Ogive.ShellEx.dll", "shellex"),
        ("Ogive/Loads/Example.grtload", "from the build"), ("Ogive/install-list.json", "{}"),
    ];

    sealed class FakeUi : ISetupUi
    {
        public Func<string, bool, bool> Answer { get; set; } = (_, yes) => yes;
        public List<string> Asked { get; } = [];
        public List<string> Told { get; } = [];
        public List<string> Failed { get; } = [];
        public bool Ask(string text, bool yes) { Asked.Add(text); return Answer(text, yes); }
        public void Tell(string text) => Told.Add(text);
        public void Fail(string text) => Failed.Add(text);
    }

    sealed class FakeDesktop : IDesktop
    {
        public int Changed;
        public void Shortcut(string lnk, string target, string description) => File.WriteAllText(lnk, target);
        public void AssociationsChanged() => Changed++;
    }

    sealed record Rig(string Root, SetupPaths Paths, MemoryRegistry Reg, FakeUi Ui, FakeDesktop Desktop)
    {
        public Installer Installer(Func<string, bool>? inUse = null) => new(Reg, Ui, Desktop, En, Paths) { InUse = inUse ?? (_ => false) };
    }

    /// <summary>A key of the Explorer handlers.</summary>
    static bool Handler(string key) => key.Contains(ShellExIds.Thumbnail, StringComparison.OrdinalIgnoreCase)
        || key.Contains(ShellExIds.Preview, StringComparison.OrdinalIgnoreCase) || key.Contains(@"\ShellEx", StringComparison.OrdinalIgnoreCase);

    /// <summary>A key Ogive made (not a shared parent such as Software\Classes\CLSID, which Windows always has).</summary>
    static bool Ours(string key) => Handler(key) || key.Contains("Ogive", StringComparison.OrdinalIgnoreCase)
        || key.Contains(".grtload", StringComparison.OrdinalIgnoreCase) || key.Contains(".gmpload", StringComparison.OrdinalIgnoreCase);

    static Rig NewRig(bool runtime = true)
    {
        string root = TestHome.NewFolder("setup");
        string dotnet = Path.Combine(root, "dotnet");
        if (runtime) Directory.CreateDirectory(Path.Combine(dotnet, "shared", "Microsoft.NETCore.App", "10.0.2"));
        return new(root, SetupPaths.Under(root, dotnet), new MemoryRegistry(), new FakeUi(), new FakeDesktop());
    }

    [Fact]
    public void Install_puts_the_build_in_the_users_programs_folder_and_registers_the_load_files_under_the_user()
    {
        var rig = NewRig();
        string exe = SetupExe(rig.Root, Build);
        Assert.Equal(0, rig.Installer().Install(exe, "1.4.0"));
        string folder = rig.Paths.Folder;
        Assert.Equal("exe", File.ReadAllText(Path.Combine(folder, "Ogive.exe")));
        Assert.True(File.Exists(Path.Combine(folder, "Explorer", ShellExIds.ComHost)));
        Assert.Equal("MZ setup program", File.ReadAllText(Path.Combine(folder, Registration.UninstallerName)));   // no build in it
        Assert.False(File.Exists(Path.Combine(folder, "Loads", "Example.grtload")));
        Assert.True(Directory.Exists(Path.Combine(folder, "Loads")));
        var list = InstallList.Read(folder)!;
        Assert.Equal("1.4.0", list.Version);
        Assert.True(list.ShellEx);
        Assert.Contains(Registration.UninstallerName, list.Files);
        Assert.DoesNotContain(list.Files, f => f.StartsWith("Loads/") || f == InstallList.FileName);
        Assert.True(File.Exists(rig.Paths.Shortcut));
        Assert.Equal(1, rig.Desktop.Changed);
        Assert.Equal(folder, rig.Reg.Get(Registration.UninstallKey, "InstallLocation"));
        Assert.Equal(Registration.ProgId, rig.Reg.Get(@"Software\Classes\.grtload", ""));
        Assert.Equal("{" + ShellExIds.Thumbnail + "}", rig.Reg.Get(@"Software\Classes\.gmpload\ShellEx\" + ShellExIds.ThumbnailHandlerKey, ""));
        Assert.Equal(Path.Join(folder, "Explorer", ShellExIds.ComHost), rig.Reg.Get(@"Software\Classes\CLSID\{" + ShellExIds.Preview + @"}\InprocServer32", ""));
        Assert.All(rig.Reg.Keys, k => Assert.StartsWith("Software", k));   // HKCU only: nothing that needs admin
        Assert.Contains(rig.Ui.Told, t => t.Contains("1.4.0"));
    }

    [Fact]
    public void Without_a_NET_runtime_the_handlers_are_left_unregistered_and_Ogive_still_installs()
    {
        var rig = NewRig(runtime: false);
        Assert.Equal(0, rig.Installer().Install(SetupExe(rig.Root, Build), "1.4.0"));
        Assert.False(InstallList.Read(rig.Paths.Folder)!.ShellEx);
        Assert.DoesNotContain(rig.Reg.Keys, Handler);
        Assert.Equal(Registration.ProgId, rig.Reg.Get(@"Software\Classes\.grtload", ""));
        Assert.True(Registration.RuntimeFound(["8.0.11", "10.0.2"]));
        Assert.True(Registration.RuntimeFound(["10.0.0-rc.1"]));
        Assert.True(Registration.RuntimeFound(["11.0.1"]));
        Assert.False(Registration.RuntimeFound(["6.0.36", "8.0.11", "9.0.5"]));   // the handlers are built for .NET 10
        Assert.False(Registration.RuntimeFound(["6.0.36", "junk", ""]));
        Assert.Empty(Registration.RuntimeVersions(null));
    }

    [Fact]
    public void Uninstall_removes_the_program_keeps_the_users_loads_and_asks_before_the_settings()
    {
        var rig = NewRig();
        Assert.Equal(0, rig.Installer().Install(SetupExe(rig.Root, Build), "1.4.0"));
        string folder = rig.Paths.Folder;
        File.WriteAllText(Path.Combine(folder, "Loads", "mine.grtload"), "user's load");
        Directory.CreateDirectory(rig.Paths.DataFolder);
        File.WriteAllText(Path.Combine(rig.Paths.DataFolder, "prefs.json"), "{}");
        rig.Ui.Answer = (text, yes) => text == En.F(Installer.RemoveDataQuestion, rig.Paths.DataFolder) ? false : yes;
        Assert.Equal(0, rig.Installer().Uninstall());
        Assert.Contains(rig.Ui.Asked, a => a == En.F(Installer.RemoveDataQuestion, rig.Paths.DataFolder));
        Assert.True(File.Exists(Path.Combine(rig.Paths.DataFolder, "prefs.json")));   // answered no
        Assert.Equal("user's load", File.ReadAllText(Path.Combine(folder, "Loads", "mine.grtload")));
        Assert.Equal(["Loads"], Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName));
        Assert.Contains(rig.Ui.Told, t => t.StartsWith(En.F("Win.Setup.Kept", "")[..10]) && t.Contains("Loads"));
        Assert.False(File.Exists(rig.Paths.Shortcut));
        Assert.DoesNotContain(rig.Reg.Keys, Ours);
        // the question's default is no: a quiet uninstall keeps the settings
        Assert.Contains(rig.Ui.Asked, a => a.Contains(rig.Paths.DataFolder));
    }

    [Fact]
    public void Uninstall_removes_the_settings_when_the_user_says_yes_and_everything_when_nothing_is_left()
    {
        var rig = NewRig();
        Assert.Equal(0, rig.Installer().Install(SetupExe(rig.Root, Build), "1.4.0"));
        Directory.CreateDirectory(rig.Paths.DataFolder);
        File.WriteAllText(Path.Combine(rig.Paths.DataFolder, "prefs.json"), "{}");
        rig.Ui.Answer = (_, _) => true;
        Assert.Equal(0, rig.Installer().Uninstall());
        Assert.False(Directory.Exists(rig.Paths.DataFolder));
        Assert.False(Directory.Exists(rig.Paths.Folder));
        Assert.Contains(En.T("Win.Setup.Removed"), rig.Ui.Told);
        Assert.All(rig.Reg.Keys, k => Assert.Empty(rig.Reg.Values(k)));   // only the shared parents (Software\Classes\CLSID …) remain
    }

    [Fact]
    public void An_upgrade_replaces_the_program_removes_what_it_no_longer_has_and_keeps_the_users_files()
    {
        var rig = NewRig();
        Assert.Equal(0, rig.Installer().Install(SetupExe(rig.Root, [.. Build, ("Ogive/Old.dll", "old")]), "1.3.0"));
        string folder = rig.Paths.Folder;
        File.WriteAllText(Path.Combine(folder, "mine.db"), "user's database");
        Assert.Equal(0, rig.Installer().Install(SetupExe(rig.Root, [.. Build.Select(b => b.Item1 == "Ogive/Ogive.dll" ? (b.Item1, "dll 2") : b)]), "1.4.0", ask: false));
        Assert.False(File.Exists(Path.Combine(folder, "Old.dll")));
        Assert.Equal("dll 2", File.ReadAllText(Path.Combine(folder, "Ogive.dll")));
        Assert.Equal("user's database", File.ReadAllText(Path.Combine(folder, "mine.db")));
        Assert.Equal("1.4.0", rig.Reg.Get(Registration.UninstallKey, "DisplayVersion"));
        Assert.Empty(Directory.EnumerateFiles(folder, "*.ogive-*", SearchOption.AllDirectories));
        // the handlers go when the new install cannot run them
        Directory.Delete(Path.Combine(rig.Root, "dotnet"), true);
        Assert.Equal(0, rig.Installer().Install(SetupExe(rig.Root, Build), "1.4.1", ask: false));
        Assert.DoesNotContain(rig.Reg.Keys, Handler);
    }

    [Theory]
    [InlineData("Ogive/../evil.txt")]
    [InlineData("Ogive/sub/../../evil.txt")]
    [InlineData("Other/evil.txt")]
    [InlineData("Ogive/C:/evil.txt")]
    [InlineData("/etc/evil.txt")]
    public void A_build_with_a_path_outside_the_folder_is_refused(string entry)
    {
        var rig = NewRig();
        Assert.Equal(2, rig.Installer().Install(SetupExe(rig.Root, [.. Build, (entry, "evil")]), "1.4.0"));
        Assert.Single(rig.Ui.Failed);
        Assert.Empty(Directory.EnumerateFiles(rig.Root, "evil.txt", SearchOption.AllDirectories));
        Assert.Empty(rig.Reg.Keys);
    }

    [Fact]
    public void A_setup_without_a_build_or_with_Ogive_running_changes_nothing()
    {
        var rig = NewRig();
        string bare = Path.Combine(rig.Root, "bare.exe");
        File.WriteAllText(bare, "MZ just a program, nothing appended");
        Assert.Equal(2, rig.Installer().Install(bare, "1.4.0"));
        Assert.Equal(En.F("Win.Setup.Failed", En.T("Win.Setup.NoBuild")), rig.Ui.Failed.Single());
        Assert.False(Directory.Exists(rig.Paths.Folder));

        rig.Ui.Answer = (text, yes) => text == En.T("Win.Setup.CloseFirst") ? false : yes;
        Assert.Equal(1, rig.Installer(_ => true).Install(SetupExe(rig.Root, Build), "1.4.0"));
        Assert.False(Directory.Exists(rig.Paths.Folder));
        Assert.Empty(rig.Reg.Keys);
        // and the uninstall too
        rig.Ui.Answer = (_, yes) => yes;
        Assert.Equal(0, rig.Installer().Install(SetupExe(rig.Root, Build), "1.4.0"));
        rig.Ui.Answer = (text, yes) => text == En.T("Win.Setup.CloseFirst") ? false : yes;
        Assert.Equal(1, rig.Installer(_ => true).Uninstall());
        Assert.True(File.Exists(Path.Combine(rig.Paths.Folder, "Ogive.exe")));
    }

    [Fact]
    public void An_install_list_that_was_damaged_removes_nothing_but_the_registry_entries()
    {
        var rig = NewRig();
        Assert.Equal(0, rig.Installer().Install(SetupExe(rig.Root, Build), "1.4.0"));
        File.WriteAllText(Path.Combine(rig.Paths.Folder, InstallList.FileName), """{"Files":["../../outside.txt"]}""");
        File.WriteAllText(Path.Combine(rig.Root, "outside.txt"), "keep");
        Assert.Equal(2, rig.Installer().Uninstall());
        Assert.Equal(En.F("Win.Setup.Damaged", rig.Paths.Folder), rig.Ui.Failed.Single());
        Assert.True(File.Exists(Path.Combine(rig.Root, "outside.txt")));
        Assert.True(File.Exists(Path.Combine(rig.Paths.Folder, "Ogive.exe")));
        Assert.Null(rig.Reg.Get(Registration.UninstallKey, "InstallLocation"));
    }

    // A stray copy of the uninstaller (no list, no program) never offers to remove the settings,
    // which belong to the install that is still somewhere else; a damaged install of its own still offers it
    [Fact]
    public void Review240_N5_a_stray_uninstaller_never_offers_to_remove_the_settings()
    {
        var rig = NewRig();
        Directory.CreateDirectory(rig.Paths.DataFolder);
        File.WriteAllText(Path.Combine(rig.Paths.DataFolder, "settings.json"), "{}");
        string stray = Path.Combine(rig.Root, "Downloads");
        Directory.CreateDirectory(stray);
        File.WriteAllText(Path.Combine(stray, Registration.UninstallerName), "uninstaller");
        var installer = new Installer(rig.Reg, rig.Ui, rig.Desktop, En, rig.Paths with { Folder = stray }) { InUse = _ => false };
        Assert.Equal(2, installer.Uninstall());
        Assert.DoesNotContain(rig.Ui.Asked, a => a == En.F(Installer.RemoveDataQuestion, rig.Paths.DataFolder));
        Assert.True(File.Exists(Path.Combine(rig.Paths.DataFolder, "settings.json")));

        // the damaged install itself (its program is there) still asks
        var own = NewRig();
        Directory.CreateDirectory(own.Paths.DataFolder);
        Assert.Equal(0, own.Installer().Install(SetupExe(own.Root, Build), "1.4.0"));
        File.Delete(Path.Combine(own.Paths.Folder, InstallList.FileName));
        own.Ui.Answer = (text, yes) => text == En.F(Installer.RemoveDataQuestion, own.Paths.DataFolder) ? false : yes;
        Assert.Equal(2, own.Installer().Uninstall());
        Assert.Contains(own.Ui.Asked, a => a == En.F(Installer.RemoveDataQuestion, own.Paths.DataFolder));
        Assert.True(Directory.Exists(own.Paths.DataFolder));
    }

    [Fact]
    public void Another_programs_choices_and_another_install_are_left_alone()
    {
        var reg = new MemoryRegistry();
        string thumbKey = @"Software\Classes\.grtload\ShellEx\" + ShellExIds.ThumbnailHandlerKey;
        reg.Set(@"Software\Classes\.grtload", "", "GRT.Load");   // the user's default program for the type
        reg.Set(thumbKey, "", "{00000000-1111-2222-3333-444444444444}");
        reg.Set(@"Software\Classes\.grtload\OpenWithProgids", "GRT.Load", "");
        var plan = Registration.For(@"C:\Users\me\AppData\Local\Programs\Ogive", "1.4.0", 100, true, En);
        Registration.Apply(reg, plan);
        Assert.Equal("GRT.Load", reg.Get(@"Software\Classes\.grtload", ""));
        Assert.Equal("{00000000-1111-2222-3333-444444444444}", reg.Get(thumbKey, ""));
        Assert.Equal(Registration.ProgId, reg.Get(@"Software\Classes\.gmpload", ""));
        Registration.Remove(reg, plan);
        Assert.Equal("GRT.Load", reg.Get(@"Software\Classes\.grtload", ""));
        Assert.Equal("{00000000-1111-2222-3333-444444444444}", reg.Get(thumbKey, ""));
        Assert.Equal("", reg.Get(@"Software\Classes\.grtload\OpenWithProgids", "GRT.Load"));
        Assert.Null(reg.Get(@"Software\Classes\.grtload\OpenWithProgids", Registration.ProgId));
        Assert.False(reg.Exists(@"Software\Classes\.gmpload"));

        // a second install elsewhere took the keys over: removing the first leaves the second's
        var other = Registration.For(@"D:\Ogive", "1.4.0", 100, true, En);
        Registration.Apply(reg, plan);
        Registration.Apply(reg, other);
        Registration.Remove(reg, plan);
        Assert.Equal(@"D:\Ogive", reg.Get(Registration.UninstallKey, "InstallLocation"));
        Assert.Equal(Path.Join(@"D:\Ogive", "Ogive.exe"), reg.Get(Registration.AppPathKey, ""));
    }

    [Fact]
    public void The_registry_kept_as_JSON_reads_back_the_same()
    {
        var reg = new MemoryRegistry();
        Registration.Apply(reg, Registration.For("/x/Ogive", "1.4.0", 12, true, En));
        var back = MemoryRegistry.FromJson(reg.ToJson());
        Assert.Equal(reg.Keys.Order(), back.Keys.Order());
        foreach (var k in reg.Keys)
            foreach (var (name, value) in reg.Values(k)) Assert.Equal(value, back.Get(k, name));
        Assert.Equal(12, back.Get(Registration.UninstallKey, "EstimatedSize"));
    }

    [Theory]
    [InlineData("a/b.dll", "a/b.dll")]
    [InlineData(@"a\b.dll", "a/b.dll")]
    [InlineData("../a", null)]
    [InlineData("a/../b", null)]
    [InlineData("/a", null)]
    [InlineData(@"\a", null)]
    [InlineData("C:/a", null)]
    [InlineData("a//b", null)]
    [InlineData("a/./b", null)]
    [InlineData("a /b", null)]
    [InlineData("a./b", null)]
    [InlineData("", null)]
    [InlineData("a\0b", null)]
    public void Only_a_plain_path_inside_the_folder_is_accepted(string path, string? expected) =>
        Assert.Equal(expected, Installer.Relative(path));
}

/// <summary>The taskbar's runs, alone (the sink and the clock are one for the whole program).</summary>
[Collection("Timed")]
public class Round24LongRunTests
{
    sealed class Sink : LongRuns.ISink
    {
        public List<(string Kind, double Share)> Progress { get; } = [];
        public List<(string Kind, TimeSpan Took, bool Cancelled, bool Shown)> Finished { get; } = [];
        void LongRuns.ISink.Progress(string kindKey, double fraction) { lock (Progress) Progress.Add((kindKey, fraction)); }
        void LongRuns.ISink.Finished(string kindKey, TimeSpan took, bool cancelled, bool shown) => Finished.Add((kindKey, took, cancelled, shown));
    }

    static T With<T>(Func<Sink, Func<TimeSpan, DateTime>, T> body)
    {
        var sink = new Sink();
        var start = new DateTime(2026, 12, 6, 8, 0, 0, DateTimeKind.Utc);
        var now = start;
        var oldClock = LongRuns.Clock;
        // The sink is this test's flow's alone (a ladder or batch another test left running in the background
        // sees none, so it cannot take the slot or tell this sink), and a run still holding the slot is waited for
        using var flow = LongRuns.FlowSink(sink, TimeSpan.FromSeconds(30));
        LongRuns.Clock = () => now;
        try { return body(sink, t => now = start + t); }
        finally { LongRuns.Clock = oldClock; }
    }

    [Fact]
    public void Nothing_is_followed_until_the_app_sets_a_sink()
    {
        var old = LongRuns.Sink;
        LongRuns.Sink = null;
        try { Assert.Null(LongRuns.Begin(10)); }
        finally { LongRuns.Sink = old; }
    }

    [Fact]
    public void A_short_run_never_shows_and_a_long_one_shows_its_share_and_ends()
    {
        With((sink, at) =>
        {
            using (var quick = LongRuns.Begin(10, "Win.Run.Ladder")!)
            {
                quick.Report(5);
                quick.Done();
            }
            Assert.Empty(sink.Progress);
            Assert.Equal([("Win.Run.Ladder", TimeSpan.Zero, false, false)], sink.Finished);

            var run = LongRuns.Begin(200)!;
            Assert.Null(LongRuns.Begin(5));   // one run is followed at a time
            at(TimeSpan.FromSeconds(2));
            run.Report(1);
            run.Report(1);   // the same hundredth: told once
            run.Report(100);
            run.Report(50);  // never backwards
            run.Report(1000);
            at(TimeSpan.FromSeconds(12));
            run.Done();
            run.Dispose();
            run.Dispose();
            Assert.Equal([(LongRuns.AnyKind, 0.0), (LongRuns.AnyKind, 0.5), (LongRuns.AnyKind, 1.0)], sink.Progress);
            Assert.Equal((LongRuns.AnyKind, TimeSpan.FromSeconds(12), false, true), sink.Finished[^1]);
            Assert.Equal(2, sink.Finished.Count);
            using (var again = LongRuns.Begin(5)) Assert.NotNull(again);   // free again
            return 0;
        });
    }

    [Fact]
    public void A_run_inside_a_named_flow_takes_its_name_and_a_stopped_run_says_so()
    {
        With((sink, at) =>
        {
            using (LongRuns.Kind("Win.Run.MonteCarlo"))
            using (var run = LongRuns.Begin(10)!) Assert.Equal("Win.Run.MonteCarlo", run.Kind);
            Assert.True(sink.Finished[^1].Cancelled);
            using (var run = LongRuns.Begin(10)!) Assert.Equal(LongRuns.AnyKind, run.Kind);
            Assert.Null(LongRuns.Begin(0));
            return 0;
        });
    }

    [Fact]
    public void A_run_begun_off_the_tests_flow_never_takes_the_slot_or_tells_its_sink()
    {
        With((sink, at) =>
        {
            // like a ladder another test left running: its own thread, none of this flow's values (a task could be
            // run inline on this thread by the wait, and so see them)
            LongRuns.Run? stray = null;
            Thread other;
            var off = ExecutionContext.SuppressFlow();
            try { other = new Thread(() => stray = LongRuns.Begin(10, "Win.Run.Ladder")); other.Start(); }
            finally { off.Undo(); }
            other.Join();
            try { Assert.Null(stray); }
            finally { stray?.Dispose(); }   // never leave the slot taken for the next test
            Assert.Empty(sink.Finished);
            using (var run = LongRuns.Begin(10)) Assert.NotNull(run);
            Assert.Single(sink.Finished);
            return 0;
        });
    }

    [Fact]
    public void Only_a_finished_run_of_ten_seconds_or_more_tells_and_only_when_Ogive_is_behind()
    {
        Assert.True(LongRuns.Notifies(TimeSpan.FromSeconds(10), false, false));
        Assert.False(LongRuns.Notifies(TimeSpan.FromSeconds(9.9), false, false));
        Assert.False(LongRuns.Notifies(TimeSpan.FromSeconds(60), true, false));
        Assert.False(LongRuns.Notifies(TimeSpan.FromSeconds(60), false, true));
    }
}
