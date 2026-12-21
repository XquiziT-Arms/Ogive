using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Ogive.Core;
using Ogive.Features.Shell;

namespace Ogive.Platform;

/// <summary>What the system hands Ogive while it runs, on every system, and the Mac's
/// own app menu.
/// <list type="bullet">
/// <item>Finder starts a Mac app once and sends it the files to open as an Apple event, never on the command line (a
/// second double-click goes to the Ogive that runs, not to a new start). Avalonia turns that event into
/// <see cref="IActivatableLifetime.Activated"/> with <see cref="FileActivatedEventArgs"/> (or a file: URL in
/// <see cref="ProtocolActivatedEventArgs"/>); those files go the way a later start's do (<see cref="Handoff"/>). Windows
/// and Linux never raise it with files: there the command line and <see cref="SingleInstance"/> carry them.</item>
/// <item>The Mac's menu bar: About Ogive and Make it yours… (⌘) in the app menu, which Avalonia completes with the
/// system's Services, Hide, Show All and Quit Ogive (⌘Q; the quit asks about unsaved work, see
/// <see cref="App.QuitAsked"/>). Nothing on Windows or Linux, where the window's own bar has it all.</item>
/// </list></summary>
public static class MacApp
{
    /// <summary>Listens for the files the system opens with Ogive and hands them to <paramref name="open"/> on the UI
    /// thread. Does nothing where the platform has no activation (Windows, Linux, the headless tests).</summary>
    public static void Listen(Application app, Action<IReadOnlyList<string>> open)
    {
        if (app.TryGetFeature<IActivatableLifetime>() is not { } lifetime) return;
        lifetime.Activated += (_, e) =>
        {
            var paths = Paths(e);
            if (paths.Count > 0) Dispatcher.UIThread.Post(() => open(paths));
        };
    }

    /// <summary>The local files in an activation: Finder's files, or a file: URL; nothing for any other kind (a web
    /// link, the Dock's reopen, coming back from the background). At most <see cref="SingleInstance.MaxPaths"/>, as one
    /// later start hands over.</summary>
    public static IReadOnlyList<string> Paths(ActivatedEventArgs e) => e switch
    {
        FileActivatedEventArgs files => Paths(files.Files.Select(LocalPath)),
        ProtocolActivatedEventArgs { Uri: { IsFile: true } uri } => Paths([uri.LocalPath]),
        _ => [],
    };

    /// <summary>The usable paths among <paramref name="paths"/>: absolute, not empty, each once.</summary>
    internal static IReadOnlyList<string> Paths(IEnumerable<string?> paths) =>
        paths.OfType<string>().Where(p => p.Length > 0 && Path.IsPathRooted(p)).Distinct(StringComparer.Ordinal).Take(SingleInstance.MaxPaths).ToList();

    static string? LocalPath(IStorageItem item)
    {
        try { return item.TryGetLocalPath(); }
        catch (Exception e) when (e is InvalidOperationException or UriFormatException) { return null; }
    }

    /// <summary>The Mac's app menu (About Ogive, Make it yours… with its key), on the Mac only; a new language renames it,
    /// and a key changed in Make it yours is the one the menu shows.</summary>
    public static void Menu(Application app, ShellViewModel shell)
    {
        if (!OperatingSystem.IsMacOS()) return;
        var menu = AppMenu(shell);
        NativeMenu.SetMenu(app, menu.Menu);
        Loc.Changed += () => Dispatcher.UIThread.Post(() => Retitle(menu));
    }

    /// <summary>Ogive's own items in the Mac's app menu, held by name (not found again by their
    /// place in a collection Avalonia may add to).</summary>
    internal sealed record AppItems(NativeMenu Menu, NativeMenuItem About, NativeMenuItem Yours);

    /// <summary>The app menu's words in the language in use.</summary>
    internal static void Retitle(AppItems menu)
    {
        menu.About.Header = Loc.T("Shell.AboutOgive");
        menu.Yours.Header = Loc.T("Yours.Title") + "…";
    }

    /// <summary>The items Ogive puts in the Mac's app menu; Avalonia adds the system's own after them. Make it yours…
    /// runs the same command as the window's key (<see cref="ShellViewModel.RunPressed"/>), so one press that reaches
    /// both runs it once, and shows the key the user gave it in Make it yours (none when they took it away), never a
    /// fixed ⌘, that another command may now have.</summary>
    internal static AppItems AppMenu(ShellViewModel shell)
    {
        var about = new NativeMenuItem();
        about.Click += (_, _) => { if (!shell.PlacesShut) shell.AboutOpen = true; };
        var yours = new NativeMenuItem { Gesture = Gesture(shell.Keys, "yours") };
        yours.Click += (_, _) => shell.RunPressed("yours", fromMenu: true);
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.Keys)) yours.Gesture = Gesture(shell.Keys, "yours");
        };
        NativeMenu menu = [about, new NativeMenuItemSeparator(), yours];
        var items = new AppItems(menu, about, yours);
        Retitle(items);
        return items;
    }

    /// <summary>The menu's key for a command: its first key in <paramref name="keys"/> (⌘ with the Shift and Option it
    /// has), or none.</summary>
    internal static KeyGesture? Gesture(KeyMap keys, string id) => keys.Keys(id) is [var g, ..]
        ? new KeyGesture(g.Key, KeyModifiers.Meta | (g.Shift ? KeyModifiers.Shift : 0) | (g.Alt ? KeyModifiers.Alt : 0))
        : null;
}
