using Grt.Core;

namespace Ogive.Core;

/// <summary>One load in the taskbar's jump list: the file, the name shown, and its tooltip.</summary>
public sealed record JumpItem(string Path, string Title, string Detail);

/// <summary>The taskbar's jump list of recent loads, planned from the Library's recent list
/// (<see cref="Prefs.Recent"/>) without Windows, so it is tested anywhere. The newest first; a file that is gone, is not
/// a load, or the user took off the list is left out; a file is there once; at most <see cref="Max"/>. None in
/// portable mode (the copy on a stick writes nothing to the system).</summary>
public static class JumpList
{
    /// <summary>Windows shows about ten items in a custom category by default.</summary>
    public const int Max = 10;

    public static IReadOnlyList<JumpItem> Plan(IEnumerable<RecentLoad> recent, Func<string, bool> exists,
        IEnumerable<string>? removed = null)
    {
        if (Portable.PortableMode.Active) return [];   // A copy on a stick leaves nothing in the system's lists
        var gone = new HashSet<string>(removed ?? [], StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<JumpItem>();
        foreach (var r in recent)
        {
            if (items.Count >= Max) break;
            string path = r.Path ?? "";
            if (path.Length == 0 || path.IndexOfAny(['"', '\0', '\r', '\n']) >= 0 || !GrtLoadFile.IsLoadPath(path)) continue;
            if (gone.Contains(path) || !seen.Add(path)) continue;
            bool there;
            try { there = exists(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { there = false; }
            if (!there) continue;
            string title = (r.Title ?? "").Trim();
            if (title.Length == 0) title = System.IO.Path.GetFileNameWithoutExtension(path);
            string detail = string.Join(" · ", new[] { r.Caliber, r.Powder }.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()));
            items.Add(new(path, Clip(title, 120), Clip(detail.Length > 0 ? detail + "\n" + path : path, 400)));
        }
        return items;
    }

    /// <summary>The command line a jump list item starts Ogive with: everything after "--" is a file (<c>Program.Files</c>),
    /// so a name that starts with a dash still opens. A Windows path has no quote in it (such a path is left out).</summary>
    public static string Arguments(string path) => "-- \"" + path + "\"";

    /// <summary>The load an item's arguments name, or null when they are not <see cref="Arguments"/>'s.</summary>
    public static string? PathOf(string arguments)
    {
        const string head = "-- \"";
        if (arguments == null || arguments.Length <= head.Length + 1 || !arguments.StartsWith(head, StringComparison.Ordinal) || arguments[^1] != '"') return null;
        string path = arguments[head.Length..^1];
        return path.Length == 0 || path.Contains('"') ? null : path;
    }

    static string Clip(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
