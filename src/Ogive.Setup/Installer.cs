using System.IO.Compression;
using System.Text.Json;

namespace Ogive.Setup;

/// <summary>The questions and messages Setup shows (message boxes on Windows, answers from the command line in
/// <c>--simulate</c> and the tests).</summary>
public interface ISetupUi
{
    /// <summary>A yes/no question; <paramref name="yes"/> is the answer given when nobody is asked (<c>--quiet</c>).</summary>
    bool Ask(string text, bool yes);
    void Tell(string text);
    void Fail(string text);
}

/// <summary>The Start menu shortcut and the shell's "file types changed" call, which only Windows has.</summary>
public interface IDesktop
{
    void Shortcut(string lnk, string target, string description);
    void AssociationsChanged();
}

/// <summary>Where things go for this user: the install folder (no admin: %LOCALAPPDATA%\Programs\Ogive), Ogive's own
/// settings folder (%APPDATA%\Ogive), the Start menu's Programs folder and the .NET root the handlers would run on.</summary>
public sealed record SetupPaths(string Folder, string DataFolder, string StartMenu, string? DotnetRoot)
{
    public string Shortcut => Path.Join(StartMenu, "Ogive.lnk");

    public static SetupPaths ForUser()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        string? dotnet = Environment.GetEnvironmentVariable("DOTNET_ROOT_X64") is { Length: > 0 } x ? x
            : Environment.GetEnvironmentVariable("DOTNET_ROOT") is { Length: > 0 } d ? d
            : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) is { Length: > 0 } pf ? Path.Join(pf, "dotnet") : null;
        return new(Path.Join(local, "Programs", "Ogive"), SetupLang.DataFolder(roaming), programs, dotnet);
    }

    /// <summary>The same places inside a test folder (<c>--simulate</c>, the tests).</summary>
    public static SetupPaths Under(string root, string? dotnetRoot = null) => new(
        Path.Join(root, "LocalAppData", "Programs", "Ogive"), Path.Join(root, "AppData", "Ogive"),
        Path.Join(root, "StartMenu", "Programs"), dotnetRoot);
}

/// <summary>What an install put in its folder, kept there as install-list.json: the uninstall removes these files and
/// nothing else, and the next install removes the ones it no longer has. Read bounded and checked: it sits in a folder
/// the user can write to.</summary>
public sealed record InstallList(string Version, IReadOnlyList<string> Files, bool ShellEx, string Shortcut)
{
    public const string FileName = "install-list.json";
    public const int MaxBytes = 4 << 20, MaxFiles = 20000;

    public string ToJson() => JsonSerializer.Serialize(new { Version, Files, ShellEx, Shortcut }, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>The list, or null when it is missing, too large or not one Setup wrote. Each file is a relative path
    /// inside the folder (no "..", not rooted).</summary>
    public static InstallList? Parse(byte[] bytes)
    {
        if (bytes.Length > MaxBytes) return null;
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("Files", out var files) || files.ValueKind != JsonValueKind.Array) return null;
            var list = new List<string>();
            foreach (var f in files.EnumerateArray())
            {
                if (f.ValueKind != JsonValueKind.String || Installer.Relative(f.GetString()) is not { } rel) return null;
                list.Add(rel);
                if (list.Count > MaxFiles) return null;
            }
            string S(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            bool shellEx = r.TryGetProperty("ShellEx", out var s) && s.ValueKind == JsonValueKind.True;
            return new(S("Version"), list, shellEx, S("Shortcut"));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }   // InvalidOperation: text that is not UTF-8
    }

    public static InstallList? Read(string folder)
    {
        try
        {
            var path = Path.Join(folder, FileName);
            if (!File.Exists(path) || new FileInfo(path).Length > MaxBytes) return null;
            return Parse(File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}

/// <summary>Ogive's per-user install and uninstall. The install copies the portable build out of the setup
/// exe (<see cref="Payload"/>) into the user's Programs folder, puts the uninstaller beside it, registers the load file
/// types, "Open with", the Explorer handlers (when a .NET runtime for them is there) and the Add/Remove Programs entry
/// under HKCU, and makes a Start menu shortcut. The uninstall removes exactly what the install list names, keeps the
/// user's loads and any file it did not put there, and asks before it removes the settings (never another profile).</summary>
public sealed class Installer(IRegistry registry, ISetupUi ui, IDesktop desktop, SetupLang lang, SetupPaths paths)
{
    const string Root = "Ogive/";
    const string OldSuffix = ".ogive-old";

    /// <summary>Is the file open in a running program (Ogive.exe while Ogive runs)? Replaced in the tests.</summary>
    public Func<string, bool> InUse { get; init; } = DefaultInUse;

    public static bool DefaultInUse(string path)
    {
        if (!File.Exists(path)) return false;
        try { using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return false; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    /// <summary>A path from a zip or the install list as a safe relative path ('/' between parts), or null.</summary>
    public static string? Relative(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 400 || path.Contains('\0') || path.Contains(':')) return null;
        var parts = path.Replace('\\', '/').Split('/');
        if (path.StartsWith('/') || path.StartsWith('\\') || parts.Any(p => p is "" or "." or ".." || p.EndsWith(' ') || p.EndsWith('.'))) return null;
        return string.Join('/', parts);
    }

    string Full(string relative)
    {
        var full = Path.GetFullPath(Path.Join(paths.Folder, relative.Replace('/', Path.DirectorySeparatorChar)));
        var root = Path.GetFullPath(paths.Folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(relative);
        return full;
    }

    bool WaitForOgive()
    {
        var exe = Path.Join(paths.Folder, "Ogive.exe");
        while (InUse(exe))
            if (!ui.Ask(lang.T("Win.Setup.CloseFirst"), false)) return false;
        return true;
    }

    /// <summary>The install question, with the licence line under it (Ogive is GPL-3.0-only; the
    /// licence, the third-party notices and GMP's notice are installed beside Ogive.exe).</summary>
    internal string ConfirmText(string version) => lang.F("Win.Setup.Confirm", version, paths.Folder) + "\n\n" + lang.T("Win.Setup.Licence") + " " + lang.F("Win.Setup.Source0", version);

    /// <summary>Installs (or upgrades) from the setup exe <paramref name="setupExe"/>. 0 done, 1 cancelled, 2 failed.</summary>
    public int Install(string setupExe, string version, bool ask = true)
    {
        try
        {
            using var exe = File.OpenRead(setupExe);
            if (Payload.Find(exe) is not { } at) { ui.Fail(lang.F("Win.Setup.Failed", lang.T("Win.Setup.NoBuild"))); return 2; }
            if (ask && !ui.Ask(ConfirmText(version), true)) return 1;
            if (!WaitForOgive()) return 1;
            using var zip = new ZipArchive(new Payload.Slice(File.OpenRead(setupExe), at.Offset, at.Length), ZipArchiveMode.Read);
            var old = InstallList.Read(paths.Folder);
            Directory.CreateDirectory(paths.Folder);
            Sweep();
            var files = new List<string>();
            long size = 0;
            foreach (var entry in zip.Entries)
            {
                if (!entry.FullName.StartsWith(Root, StringComparison.Ordinal)) throw new InvalidDataException(entry.FullName);
                var name = entry.FullName[Root.Length..];
                if (name.Length == 0) continue;
                bool folder = name.EndsWith('/');
                if (Relative(folder ? name.TrimEnd('/') : name) is not { } rel) throw new InvalidDataException(entry.FullName);
                var target = Full(rel);
                if (folder) { Directory.CreateDirectory(target); continue; }
                if (rel.StartsWith("Loads/", StringComparison.OrdinalIgnoreCase) || rel.Equals(InstallList.FileName, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using (var from = entry.Open()) Put(target, from);
                files.Add(rel);
                size += entry.Length;
            }
            Directory.CreateDirectory(Full("Loads"));
            // the uninstaller: this program without the build appended to it
            using (var program = new Payload.Slice(File.OpenRead(setupExe), 0, at.Offset)) Put(Full(Registration.UninstallerName), program);
            files.Add(Registration.UninstallerName);
            size += at.Offset;
            // what the old install had and this one does not
            if (old != null)
                foreach (var gone in old.Files.Except(files, StringComparer.OrdinalIgnoreCase)) TryDelete(Full(gone), keepIfInUse: true);
            bool shellEx = Registration.RuntimeFound(Registration.RuntimeVersions(paths.DotnetRoot))
                && files.Contains(ShellExIds.Folder + "/" + ShellExIds.ComHost, StringComparer.OrdinalIgnoreCase);
            // the registry: what an earlier install (here) wrote first, so a handler no longer registered goes
            Registration.Remove(registry, Registration.For(paths.Folder, version, 0, true, lang));
            Registration.Apply(registry, Registration.For(paths.Folder, version, (int)Math.Min(int.MaxValue, size / 1024), shellEx, lang));
            Directory.CreateDirectory(paths.StartMenu);
            desktop.Shortcut(paths.Shortcut, Path.Join(paths.Folder, "Ogive.exe"), lang.T("Win.Setup.LoadType"));
            desktop.AssociationsChanged();
            File.WriteAllText(Path.Join(paths.Folder, InstallList.FileName), new InstallList(version, files, shellEx, paths.Shortcut).ToJson());
            if (ask) ui.Tell(lang.F("Win.Setup.Done", version));
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            ui.Fail(lang.F("Win.Setup.Failed", e.Message));
            return 2;
        }
    }

    /// <summary>Writes a file by way of a new copy and a rename. A file Windows will not replace because it is loaded
    /// (the Explorer handlers, while Explorer shows a thumbnail) is renamed aside first, and swept at the next run.</summary>
    void Put(string target, Stream from)
    {
        var temp = target + ".ogive-new";
        using (var to = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)) from.CopyTo(to);
        try { File.Move(temp, target, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            File.Move(target, target + "." + Guid.NewGuid().ToString("N")[..8] + OldSuffix);
            File.Move(temp, target);
        }
    }

    /// <summary>Removes files set aside by an earlier run that are no longer loaded.</summary>
    void Sweep()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(paths.Folder, "*" + OldSuffix, SearchOption.AllDirectories)) TryDelete(f, keepIfInUse: true);
            foreach (var f in Directory.EnumerateFiles(paths.Folder, "*.ogive-new", SearchOption.AllDirectories)) TryDelete(f, keepIfInUse: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static bool TryDelete(string path, bool keepIfInUse)
    {
        try { if (File.Exists(path)) File.Delete(path); return true; }
        catch (Exception e) when (keepIfInUse && e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Removes the install in <see cref="SetupPaths.Folder"/>. 0 done, 1 cancelled, 2 not all removed.</summary>
    public int Uninstall()
    {
        if (!ui.Ask(lang.T("Win.Setup.UninstallConfirm"), true)) return 1;
        if (!WaitForOgive()) return 1;
        var list = InstallList.Read(paths.Folder);
        string version = list?.Version ?? "";
        Registration.Remove(registry, Registration.For(paths.Folder, version, 0, true, lang));
        desktop.AssociationsChanged();
        if (list == null)
        {
            ui.Fail(lang.F("Win.Setup.Damaged", paths.Folder));
            // A stray copy of the uninstaller (in Downloads, say) finds no list and no program; the
            // settings belong to the install that is still somewhere else, so they are not offered for removal
            if (File.Exists(Path.Join(paths.Folder, "Ogive.exe"))) AskAboutData();
            return 2;
        }
        // the shortcut, if it is the one this install made
        if (list.Shortcut.Length > 0 && Path.GetFullPath(list.Shortcut).Equals(Path.GetFullPath(paths.Shortcut), StringComparison.OrdinalIgnoreCase))
            TryDelete(paths.Shortcut, keepIfInUse: true);
        foreach (var rel in list.Files)
        {
            string full;
            try { full = Full(rel); } catch (InvalidDataException) { continue; }
            if (rel.Equals(Registration.UninstallerName, StringComparison.OrdinalIgnoreCase) && Path.GetFullPath(Environment.ProcessPath ?? "").Equals(full, StringComparison.OrdinalIgnoreCase))
                continue;   // runs from %TEMP% on Windows; if not, it goes with the self-delete
            TryDelete(full, keepIfInUse: true);
        }
        Sweep();
        TryDelete(Path.Join(paths.Folder, InstallList.FileName), keepIfInUse: true);
        // folders left empty go; what is left in the rest is the user's (their loads, a database they put there)
        var self = Path.GetFileName(Environment.ProcessPath ?? "");
        var kept = PruneFolders().Where(n => !(n.Equals(Registration.UninstallerName, StringComparison.OrdinalIgnoreCase) && n == self)).ToList();
        AskAboutData();
        ui.Tell(kept.Count == 0 ? lang.T("Win.Setup.Removed")
            : lang.F("Win.Setup.Kept", string.Join("\n", kept.Take(12).Select(k => Path.Join(paths.Folder, k.Replace('/', Path.DirectorySeparatorChar))))
                + (kept.Count > 12 ? "\n…" : "")));
        return 0;
    }

    IEnumerable<string> PruneFolders()
    {
        if (!Directory.Exists(paths.Folder)) return [];
        foreach (var dir in Directory.EnumerateDirectories(paths.Folder, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length).Append(paths.Folder))
            try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (!Directory.Exists(paths.Folder)) return [];
        return Directory.EnumerateFileSystemEntries(paths.Folder).Select(p => Path.GetFileName(p)!).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The key of the "also remove the settings?" question: Win.Setup.RemoveSettings, which says
    /// a Yes removes only the settings and the recent list and that the profiles, loads and records stay (switched from
    /// Win.Setup.RemoveData before; that key is no longer used).</summary>
    internal const string RemoveDataQuestion = "Win.Setup.RemoveSettings";

    /// <summary>What a Yes removes from the data folder, and nothing else: the settings and recent
    /// list (prefs.json), its damaged copy (.bad), a backup (.bak) and a save's temp files. The data folder also holds
    /// every other profile (profiles/, profiles.json, sealed packs, 30-day keeps) and the default profile's books,
    /// drafts, journal, backups and user database; all of that stays. The folder itself goes only when nothing is left.</summary>
    internal static bool IsSettingsFile(string name) =>
        name is "prefs.json" or "prefs.json.bak" or "prefs.json.bad"
        || (name.StartsWith(".prefs.json.", StringComparison.Ordinal) && name.EndsWith(".tmp", StringComparison.Ordinal));

    void AskAboutData()
    {
        var data = paths.DataFolder;
        if (!Directory.Exists(data) || !Path.GetFileName(data.TrimEnd(Path.DirectorySeparatorChar)).Equals("Ogive", StringComparison.Ordinal)) return;
        if (!ui.Ask(lang.F(RemoveDataQuestion, data), false)) return;
        try
        {
            foreach (var file in Directory.EnumerateFiles(data, "*", SearchOption.TopDirectoryOnly).ToList())
                if (IsSettingsFile(Path.GetFileName(file))) File.Delete(file);
            if (!Directory.EnumerateFileSystemEntries(data).Any()) Directory.Delete(data);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ui.Fail(lang.F("Win.Setup.UninstallFailed", e.Message)); }
    }
}
