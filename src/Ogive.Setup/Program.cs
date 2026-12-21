using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Ogive.Setup;

/// <summary>Ogive's setup and uninstaller (the same program; the setup carries the build, the uninstaller
/// does not).
/// <list type="bullet">
/// <item>no arguments, with a build appended: install for this user (asks first)</item>
/// <item>no arguments without one, or <c>--uninstall</c>: uninstall (from a copy in %TEMP%, so the folder can go)</item>
/// <item><c>--quiet</c>: no questions (install; uninstall keeps the settings folder)</item>
/// <item><c>--simulate &lt;setup.exe&gt; &lt;folder&gt; install|uninstall [--remove-data]</c>: the same on any system,
/// in a test folder with a registry kept as JSON there; prints what it did. The Mac checks of packaging/setup.sh.</item>
/// </list>
/// Nothing is downloaded and nothing is asked of the internet.</summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try { return Run(args); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }
    }

    static string Version => typeof(Program).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    static int Run(string[] args)
    {
        if (args.Length >= 4 && args[0] == "--simulate") return Simulate(args[1], args[2], args[3], args.Contains("--remove-data"));
        if (!OperatingSystem.IsWindows()) { Console.Error.WriteLine("Ogive Setup runs on Windows (or with --simulate)."); return 2; }
        return RunWindows(args);
    }

    [SupportedOSPlatform("windows")]
    static int RunWindows(string[] args)
    {
        bool quiet = args.Contains("--quiet");
        var paths = SetupPaths.ForUser();
        var lang = SetupLang.Load(typeof(Program).Assembly, SetupLang.ReadPrefs(Path.Join(paths.DataFolder, "prefs.json")).Language, CultureInfo.CurrentUICulture);
        ISetupUi ui = quiet ? new QuietUi(Console.Error) : new MessageBoxUi(lang.T("Win.Setup.Title"));
        string self = Environment.ProcessPath ?? throw new InvalidOperationException("no process path");
        int from = Array.IndexOf(args, "--uninstall-from");
        if (from >= 0 && from + 1 < args.Length)
        {
            var installer = new Installer(new WinRegistry(), ui, new WinDesktop(), lang, paths with { Folder = Path.GetFullPath(args[from + 1]) });
            int code = installer.Uninstall();
            DeleteLater(self);
            return code;
        }
        bool hasBuild;
        using (var exe = File.OpenRead(self)) hasBuild = Payload.Find(exe) != null;
        if (args.Contains("--uninstall") || !hasBuild)
        {
            // a copy in %TEMP% does the work, so this file and its folder can be removed
            string folder = Path.GetDirectoryName(self)!;
            string temp = Path.Join(Path.GetTempPath(), "ogive-uninstall-" + Guid.NewGuid().ToString("N")[..8] + ".exe");
            File.Copy(self, temp);
            var start = new ProcessStartInfo(temp) { UseShellExecute = false };
            start.ArgumentList.Add("--uninstall-from");
            start.ArgumentList.Add(folder);
            if (quiet) start.ArgumentList.Add("--quiet");
            using var p = Process.Start(start);
            if (quiet && p != null) { p.WaitForExit(); return p.ExitCode; }
            return 0;
        }
        return new Installer(new WinRegistry(), ui, new WinDesktop(), lang, paths).Install(self, Version, ask: !quiet);
    }

    /// <summary>The temporary uninstaller removes itself once it has ended.</summary>
    [SupportedOSPlatform("windows")]
    static void DeleteLater(string self)
    {
        if (!Path.GetFileName(self).StartsWith("ogive-uninstall-", StringComparison.Ordinal)) return;
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("/c");
        start.ArgumentList.Add($"ping 127.0.0.1 -n 3 > nul & del /f /q \"{self}\"");
        try { Process.Start(start)?.Dispose(); } catch (System.ComponentModel.Win32Exception) { }
    }

    /// <summary>Install or uninstall in a test folder: the registry is <c>registry.json</c> there, the shortcut a text
    /// file, every question answered as <c>--quiet</c> would (the settings folder removed only with --remove-data).</summary>
    static int Simulate(string setupExe, string root, string what, bool removeData)
    {
        root = Path.GetFullPath(root);
        Directory.CreateDirectory(root);
        var regFile = Path.Join(root, "registry.json");
        var reg = File.Exists(regFile) ? MemoryRegistry.FromJson(File.ReadAllText(regFile)) : new MemoryRegistry();
        var dotnet = Path.Join(root, "dotnet");
        var paths = SetupPaths.Under(root, dotnet);
        var lang = SetupLang.Load(typeof(Program).Assembly, "en", CultureInfo.InvariantCulture);
        var ui = new QuietUi(Console.Out) { DataAnswer = removeData };
        var installer = new Installer(reg, ui, new FileDesktop(), lang, paths) { InUse = _ => false };
        int code = what switch
        {
            "install" => installer.Install(Path.GetFullPath(setupExe), Version, ask: false),
            "uninstall" => installer.Uninstall(),
            _ => throw new ArgumentException("install or uninstall", nameof(what)),
        };
        File.WriteAllText(regFile, reg.ToJson());
        Console.WriteLine($"simulate {what}: exit {code}, {reg.Keys.Count()} registry keys");
        return code;
    }
}

/// <summary>No questions: each is answered with its quiet answer (a "no" one with <see cref="DataAnswer"/>), so the
/// settings folder is kept unless told otherwise.</summary>
sealed class QuietUi(TextWriter log) : ISetupUi
{
    public bool DataAnswer { get; init; }
    public bool Ask(string text, bool yes)
    {
        bool answer = yes || DataAnswer;   // the questions whose quiet answer is no: close Ogive first (never asked in --simulate), remove the settings
        log.WriteLine("ask: " + text.ReplaceLineEndings(" ") + " -> " + (answer ? "yes" : "no"));
        return answer;
    }
    public void Tell(string text) => log.WriteLine("tell: " + text.ReplaceLineEndings(" "));
    public void Fail(string text) => log.WriteLine("fail: " + text.ReplaceLineEndings(" "));
}

/// <summary>Shortcuts as text files, for --simulate.</summary>
sealed class FileDesktop : IDesktop
{
    public void Shortcut(string lnk, string target, string description) => File.WriteAllText(lnk, target + "\n" + description + "\n");
    public void AssociationsChanged() { }
}

[SupportedOSPlatform("windows")]
sealed class MessageBoxUi(string title) : ISetupUi
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int MessageBoxW(nint hwnd, string text, string caption, uint type);

    const uint YesNo = 0x4, Question = 0x20, Info = 0x40, Error = 0x10, SecondDefault = 0x100;

    public bool Ask(string text, bool yes) => MessageBoxW(0, text, title, YesNo | Question | (yes ? 0 : SecondDefault)) == 6;
    public void Tell(string text) => MessageBoxW(0, text, title, Info);
    public void Fail(string text) => MessageBoxW(0, text, title, Error);
}

[SupportedOSPlatform("windows")]
sealed class WinDesktop : IDesktop
{
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file, int max, nint data, uint flags);
        void GetIDList(out nint pidl);
        void SetIDList(nint pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder path, int max, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(nint hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    static readonly Guid ShellLink = new("00021401-0000-0000-C000-000000000046");

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);

    public void Shortcut(string lnk, string target, string description)
    {
        var link = (IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(ShellLink)!)!;
        try
        {
            link.SetPath(target);
            link.SetWorkingDirectory(Path.GetDirectoryName(target)!);
            link.SetDescription(description);
            link.SetIconLocation(target, 0);
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(lnk, true);
        }
        catch (COMException) { }
        finally { Marshal.ReleaseComObject(link); }
    }

    public void AssociationsChanged() => SHChangeNotify(0x08000000, 0, 0, 0);   // SHCNE_ASSOCCHANGED, SHCNF_IDLIST
}
