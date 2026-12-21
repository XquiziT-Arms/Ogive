using System.Diagnostics;

namespace Ogive.Core.Profiles;

/// <summary>The profile this run of Ogive uses, chosen once at start (before any setting is read)
/// and sealed again when Ogive closes. A switch closes Ogive and starts it again in the other profile, so nothing of one
/// profile is ever held in memory while another is in use.</summary>
public static class ProfileSession
{
    /// <summary>The environment variable that hands a start its one-time ticket (never a command line: other programs can
    /// read a command line).</summary>
    public const string TicketVariable = "OGIVE_PROFILE_TICKET";

    public static ProfileService? Service { get; private set; }
    /// <summary>The profile in use: an id, "" for the default one.</summary>
    public static string Id { get; private set; } = "";
    /// <summary>A locked profile that was to be in use but was not opened ("" when none): the start asks for its password.</summary>
    public static string AskUnlock { get; internal set; } = "";
    /// <summary>The locked profiles this start found too big to seal (their files are open on disk); empty
    /// when none. The Profiles sheet says so for each.</summary>
    public static IReadOnlyList<string> NotSealed { get; internal set; } = [];
    /// <summary>Set by a switch: start Ogive again when this run ends, with this ticket (null: none).</summary>
    public static bool RestartWanted { get; set; }
    public static string? RestartTicket { get; set; }

    /// <summary>Chooses the profile (<paramref name="owner"/>: this is the only Ogive running, so it may seal and write).
    /// Any trouble leaves the default profile in use, as Ogive was before profiles.</summary>
    public static void Begin(bool owner)
    {
        string? ticket = Environment.GetEnvironmentVariable(TicketVariable);
        Environment.SetEnvironmentVariable(TicketVariable, null);   // never handed on to anything this run starts
        try
        {
            var service = new ProfileService(AppPaths.Root);
            var start = service.Start(ticket, owner);
            Use(service, start);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Trouble.Log("profiles", e);
        }
    }

    internal static void Use(ProfileService service, ProfileStart start)
    {
        Service = service;
        Id = start.Id;
        AskUnlock = start.AskUnlock;
        NotSealed = start.NotSealed ?? [];
        AppPaths.UseProfile(start.Folder);
        RefreshStamp();
    }

    /// <summary>The print stamp follows the profile's name (after a rename too).</summary>
    public static void RefreshStamp()
    {
        ProfileStamp.Name = StampFor(Service, Id);
    }

    /// <summary>The name a print shows for profile <paramref name="id"/>: "" until a second profile exists (an upgrade
    /// prints as before).</summary>
    internal static string StampFor(ProfileService? service, string id)
    {
        if (service is not { Any: true }) return "";
        var f = service.Read();
        return f.Profiles.Count == 0 ? "" : id.Length == 0
            ? (f.DefaultName.Length > 0 ? f.DefaultName : Loc.T("Profiles.DefaultName"))
            : ProfileService.Find(f, id)?.Name ?? "";
    }

    /// <summary>The run ends: a locked profile in use is sealed again. One too big to seal is written to the
    /// log (nothing shows at a quit); the next start names it again and the Profiles sheet says it is not sealed.</summary>
    public static void End()
    {
        if (Service == null || Id.Length == 0) return;
        try
        {
            if (!Service.Seal(Id, clearThisRun: true) && Service.OverCap(Id))
                System.Diagnostics.Trace.WriteLine("Ogive: profile seal: the profile in use is over the size a seal can take; it is left open");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { Trouble.Log("profile seal", e); }
    }

    /// <summary>Starts Ogive again (after a switch): the same program, the database it was given, the ticket in its
    /// environment only.</summary>
    public static void Relaunch(string? database) => Relaunch(database, Environment.ProcessPath, Service);

    /// <summary><paramref name="exe"/> is the program to start (tests give one that is not there). When
    /// it does not start, the locked profile the switch opened for it (the one chosen to be in use next) is sealed again
    /// before anything else, so it is never left plain. False when nothing was started.</summary>
    internal static bool Relaunch(string? database, string? exe, ProfileService? service)
    {
        try
        {
            if (!string.IsNullOrEmpty(exe))
            {
                var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
                // run as "dotnet Ogive.dll": the program is dotnet, the app its first argument
                if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
                    && System.Reflection.Assembly.GetEntryAssembly()?.Location is { Length: > 0 } dll)
                    psi.ArgumentList.Add(dll);
                if (!string.IsNullOrEmpty(database)) { psi.ArgumentList.Add("--db"); psi.ArgumentList.Add(database); }
                psi.Environment.Remove(TicketVariable);
                if (!string.IsNullOrEmpty(RestartTicket)) psi.Environment[TicketVariable] = RestartTicket;
                using var started = Process.Start(psi);
                if (started != null) return true;
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Trouble.Log("profile restart", e);
        }
        SealNext(service);
        return false;
    }

    /// <summary>The profile chosen to be in use next, sealed again if it has a password (the restart that was to open it
    /// did not happen).</summary>
    static void SealNext(ProfileService? service)
    {
        try
        {
            service ??= new ProfileService(AppPaths.Root);
            if (!service.Any) return;
            string next = service.Read().Active;
            if (next.Length > 0 && ProfileService.Find(service.Read(), next) is { Locked: true }) service.Seal(next);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Trouble.Log("profile seal", e);
        }
    }
}

/// <summary>The profile's name on every print (card, binder, workup report, labels and the other
/// PDFs), once more than one profile is on this computer; "" before that, so a print is as it always was.</summary>
public static class ProfileStamp
{
    static string _name = "";
    static readonly AsyncLocal<string?> Scoped = new();

    /// <summary>The name printed ("" none): the profile in use, or a test's own (<see cref="Scope"/>), which no other test sees.</summary>
    public static string Name { get => Scoped.Value ?? _name; internal set => _name = value; }

    /// <summary>For tests: a name seen only by this flow of work (and what it starts) until disposed.</summary>
    internal static IDisposable Scope(string name)
    {
        string? was = Scoped.Value;
        Scoped.Value = name;
        return new Undo(() => Scoped.Value = was);
    }

    sealed class Undo(Action undo) : IDisposable { public void Dispose() => undo(); }

    /// <summary>"Profile: name", or "" when there is none to show.</summary>
    public static string Line => Name.Length == 0 ? "" : Loc.F("Profiles.Print", Name);

    /// <summary>A footer's "page x of y" with the profile in front.</summary>
    public static string Page(string page) => Name.Length == 0 ? page : Line + "  ·  " + page;

    /// <summary>A text with the profile after it, on a line of its own.</summary>
    public static string After(string text) => Name.Length == 0 ? text : text + "\n" + Line;
}
