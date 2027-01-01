namespace Ogive.Setup;

/// <summary>What Setup writes to the user's registry, as a list worked out from the install folder, so the
/// install, the uninstall and the tests all read the one list. Ogive's own keys are written whole and removed whole,
/// but only while they still point at this install; values in keys Ogive shares with other programs (a file type,
/// the list of preview handlers) are written by rule and removed only while they still hold Ogive's value. Nothing
/// under HKEY_LOCAL_MACHINE.</summary>
public static class Registration
{
    /// <summary>The load file types: GMP's <c>GrtLoadFile.Extensions</c>, in its order (a parity test holds them equal;
    /// Setup carries no GMP code).</summary>
    public static readonly IReadOnlyList<string> Extensions = [".grtload", ".gmpload"];

    public const string ProgId = "Ogive.grtload";
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Ogive";
    public const string AppPathKey = @"Software\Microsoft\Windows\CurrentVersion\App Paths\Ogive.exe";
    public const string PreviewHandlersKey = @"Software\Microsoft\Windows\CurrentVersion\PreviewHandlers";
    public const string RegisteredApps = @"Software\RegisteredApplications";
    public const string CapabilitiesKey = @"Software\Ogive\Capabilities";
    public const string UninstallerName = "Uninstall Ogive.exe";
    const string Classes = @"Software\Classes\";

    public enum Rule
    {
        /// <summary>A value in one of Ogive's own keys.</summary>
        Own,
        /// <summary>A value of Ogive's own name in a shared key: written always, removed while it is Ogive's.</summary>
        Shared,
        /// <summary>A shared key's value written only when it is empty (a file type's default program, which is the
        /// user's choice once made), removed while it is Ogive's.</summary>
        IfEmpty,
        /// <summary>A shared key's value written only when absent or already Ogive's (another program's thumbnail
        /// handler for the type is left alone).</summary>
        IfAbsentOrOurs,
    }

    public sealed record Entry(string Key, string Name, object Value, Rule Rule);

    /// <summary>Ogive's own keys, each with the value that says it is this install's: (key, value name, expected).</summary>
    public sealed record OwnKey(string Key, string CheckKey, string CheckName, string Expected);

    public sealed record Plan(IReadOnlyList<Entry> Entries, IReadOnlyList<OwnKey> OwnKeys);

    public static string Quote(string path) => "\"" + path + "\"";

    /// <param name="folder">The install folder.</param>
    /// <param name="shellEx">True when the thumbnail and preview handlers are registered (a .NET runtime for them was found).</param>
    public static Plan For(string folder, string version, int sizeKb, bool shellEx, SetupLang lang)
    {
        string exe = Path.Join(folder, "Ogive.exe"), uninstaller = Path.Join(folder, UninstallerName);
        string comHost = Path.Join(folder, ShellExIds.Folder, ShellExIds.ComHost);
        string thumb = "{" + ShellExIds.Thumbnail + "}", preview = "{" + ShellExIds.Preview + "}";
        string open = Quote(exe) + " \"%1\"", icon = Quote(exe) + ",0";
        var e = new List<Entry>();
        void Add(string key, string name, object value, Rule rule = Rule.Own) => e.Add(new(key, name, value, rule));

        Add(UninstallKey, "DisplayName", "Ogive");
        Add(UninstallKey, "DisplayVersion", version);
        Add(UninstallKey, "DisplayIcon", icon);
        Add(UninstallKey, "InstallLocation", folder);
        Add(UninstallKey, "UninstallString", Quote(uninstaller) + " --uninstall");
        Add(UninstallKey, "QuietUninstallString", Quote(uninstaller) + " --uninstall --quiet");
        Add(UninstallKey, "NoModify", 1);
        Add(UninstallKey, "NoRepair", 1);
        Add(UninstallKey, "EstimatedSize", Math.Max(0, sizeKb));

        Add(Classes + ProgId, "", lang.T("Win.Setup.LoadType"));
        Add(Classes + ProgId + @"\DefaultIcon", "", icon);
        Add(Classes + ProgId + @"\shell\open\command", "", open);
        foreach (var ext in Extensions)
        {
            Add(Classes + ext + @"\OpenWithProgids", ProgId, "", Rule.Shared);
            Add(Classes + ext, "", ProgId, Rule.IfEmpty);
            if (shellEx)
            {
                Add(Classes + ext + @"\ShellEx\" + ShellExIds.ThumbnailHandlerKey, "", thumb, Rule.IfAbsentOrOurs);
                Add(Classes + ext + @"\ShellEx\" + ShellExIds.PreviewHandlerKey, "", preview, Rule.IfAbsentOrOurs);
            }
        }
        if (shellEx)
        {
            Add(Classes + @"CLSID\" + thumb, "", "Ogive thumbnail");
            Add(Classes + @"CLSID\" + thumb + @"\InprocServer32", "", comHost);
            Add(Classes + @"CLSID\" + thumb + @"\InprocServer32", "ThreadingModel", "Apartment");
            Add(Classes + @"CLSID\" + preview, "", "Ogive preview");
            Add(Classes + @"CLSID\" + preview, "AppID", ShellExIds.PreviewHostAppId);
            Add(Classes + @"CLSID\" + preview + @"\InprocServer32", "", comHost);
            Add(Classes + @"CLSID\" + preview + @"\InprocServer32", "ThreadingModel", "Apartment");
            Add(PreviewHandlersKey, preview, "Ogive preview", Rule.Shared);
        }
        Add(RegisteredApps, "Ogive", CapabilitiesKey, Rule.Shared);
        Add(CapabilitiesKey, "ApplicationName", "Ogive");
        Add(CapabilitiesKey, "ApplicationDescription", lang.T("Win.Setup.LoadType"));
        foreach (var ext in Extensions) Add(CapabilitiesKey + @"\FileAssociations", ext, ProgId);
        Add(AppPathKey, "", exe);
        Add(AppPathKey, "Path", folder);

        var own = new List<OwnKey>
        {
            new(UninstallKey, UninstallKey, "InstallLocation", folder),
            new(Classes + ProgId, Classes + ProgId + @"\shell\open\command", "", open),
            new(Classes + @"CLSID\" + thumb, Classes + @"CLSID\" + thumb + @"\InprocServer32", "", comHost),
            new(Classes + @"CLSID\" + preview, Classes + @"CLSID\" + preview + @"\InprocServer32", "", comHost),
            new(@"Software\Ogive", AppPathKey, "", exe),   // checked before App Paths goes
            new(AppPathKey, AppPathKey, "", exe),
        };
        return new(e, own);
    }

    /// <summary>Writes the plan. An own key that is there but not this install's (another Ogive folder) is taken over:
    /// the newest install is the one Windows opens.</summary>
    public static void Apply(IRegistry reg, Plan plan)
    {
        foreach (var x in plan.Entries)
        {
            var now = reg.Get(x.Key, x.Name);
            bool write = x.Rule switch
            {
                Rule.IfEmpty => now is null || now is string { Length: 0 } || Equals(now, x.Value),
                Rule.IfAbsentOrOurs => now is null || now is string { Length: 0 } || Equals(now, x.Value),
                _ => true,
            };
            if (write) reg.Set(x.Key, x.Name, x.Value);
        }
    }

    /// <summary>Takes away what the plan wrote, where it is still this install's, and file-type keys left empty.</summary>
    public static void Remove(IRegistry reg, Plan plan)
    {
        var ownKeys = plan.OwnKeys.Where(k => reg.Get(k.CheckKey, k.CheckName) is string s && string.Equals(s, k.Expected, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var x in plan.Entries.Where(x => x.Rule != Rule.Own))
            if (Equals(reg.Get(x.Key, x.Name), x.Value)) reg.DeleteValue(x.Key, x.Name);
        foreach (var k in ownKeys) reg.DeleteTree(k.Key);
        // a file type's keys Ogive made and nothing else uses, deepest first
        foreach (var key in plan.Entries.Where(x => x.Rule != Rule.Own && x.Key.StartsWith(Classes + ".", StringComparison.OrdinalIgnoreCase))
                     .SelectMany(x => Parents(x.Key)).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(k => k.Length))
            if (reg.IsEmpty(key)) reg.DeleteTree(key);
    }

    /// <summary>A key and its parents down to the file type's own key (<c>Software\Classes\.grtload</c>).</summary>
    static IEnumerable<string> Parents(string key)
    {
        for (string k = key; k.Length > Classes.Length && k.StartsWith(Classes + ".", StringComparison.OrdinalIgnoreCase); k = k[..Math.Max(0, k.LastIndexOf('\\'))])
            yield return k;
    }

    /// <summary>True when a .NET runtime the handlers can run on (10 or later; they roll forward to the newest) is in the
    /// shared framework folder: the folder names are its versions.</summary>
    public static bool RuntimeFound(IEnumerable<string> versions) =>
        versions.Any(v => Version.TryParse(v.Split('-')[0], out var x) && x.Major >= 10);

    /// <summary>The runtime versions installed for 64-bit programs: DOTNET_ROOT(_X64) if set, else Program Files\dotnet.</summary>
    public static IEnumerable<string> RuntimeVersions(string? dotnetRoot)
    {
        if (dotnetRoot == null) return [];
        try
        {
            var dir = Path.Combine(dotnetRoot, "shared", "Microsoft.NETCore.App");
            return Directory.Exists(dir) ? Directory.GetDirectories(dir).Select(d => Path.GetFileName(d)!).ToList() : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
