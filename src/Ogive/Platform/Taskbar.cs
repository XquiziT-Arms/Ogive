using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Threading;
using Ogive.Core;

namespace Ogive.Platform;

/// <summary>A long run on the taskbar button. Its progress shows on the button once it has taken a
/// second (<see cref="LongRuns.ShowAfter"/>); when it took ten seconds or more and Ogive is not in front, the button
/// flashes until Ogive is brought forward and a notification says which run finished (<see cref="LongRuns.Notifies"/>).
/// The notification respects the system's quiet hours and focus assist, and its icon leaves the notification area again
/// after a few seconds. Windows only; every call that fails just goes without.</summary>
[SupportedOSPlatform("windows")]
sealed class Taskbar : LongRuns.ISink, IDisposable
{
    const uint IconId = 0x0617;
    readonly Window _window;
    WinInterop.ITaskbarList3? _list;
    DispatcherTimer? _hide;
    bool _iconShown;

    public Taskbar(Window window) => _window = window;

    nint Hwnd => _window.TryGetPlatformHandle()?.Handle ?? 0;

    WinInterop.ITaskbarList3? List()
    {
        if (_list != null) return _list;
        try
        {
            if (Type.GetTypeFromCLSID(WinInterop.TaskbarListClsid) is not { } type) return null;
            var list = (WinInterop.ITaskbarList3)Activator.CreateInstance(type)!;
            list.HrInit();
            return _list = list;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or NotSupportedException or System.Reflection.TargetInvocationException) { return null; }
    }

    public void Progress(string kindKey, double fraction) => Dispatcher.UIThread.Post(() =>
    {
        var hwnd = Hwnd;
        if (hwnd == 0 || List() is not { } list) return;
        try
        {
            list.SetProgressState(hwnd, WinInterop.ProgressState.Normal);
            list.SetProgressValue(hwnd, (ulong)Math.Round(Math.Clamp(fraction, 0, 1) * 1000), 1000);
        }
        catch (COMException) { }
    });

    public void Finished(string kindKey, TimeSpan took, bool cancelled, bool shown) => Dispatcher.UIThread.Post(() =>
    {
        var hwnd = Hwnd;
        if (hwnd == 0) return;
        if (shown && List() is { } list)
            try { list.SetProgressState(hwnd, WinInterop.ProgressState.None); } catch (COMException) { }
        if (!LongRuns.Notifies(took, cancelled, _window.IsActive)) return;
        try
        {
            var flash = new WinInterop.FlashInfo
            {
                Size = (uint)Marshal.SizeOf<WinInterop.FlashInfo>(), Hwnd = hwnd,
                Flags = WinInterop.FlashTray | WinInterop.FlashUntilFront,
            };
            WinInterop.FlashWindowEx(ref flash);
            Notify(hwnd, Loc.T(kindKey));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    });

    /// <summary>A notification with Ogive's icon, taken away again after ten seconds (Windows keeps it in the
    /// notification centre).</summary>
    void Notify(nint hwnd, string text)
    {
        nint icon = 0;
        if (Environment.ProcessPath is { } exe && WinInterop.ExtractIconExW(exe, 0, out _, out var small, 1) > 0) icon = small;
        var data = new WinInterop.NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<WinInterop.NotifyIconData>(), Hwnd = hwnd, Id = IconId,
            Flags = WinInterop.NifIcon | WinInterop.NifTip | WinInterop.NifInfo,
            Icon = icon, Tip = "Ogive", Info = text.Length > 255 ? text[..255] : text, InfoTitle = "Ogive",
            InfoFlags = WinInterop.NiifInfo | WinInterop.NiifRespectQuietTime, State = 0, StateMask = 0,
        };
        bool shown = WinInterop.Shell_NotifyIconW(_iconShown ? WinInterop.NimModify : WinInterop.NimAdd, ref data);
        if (icon != 0) WinInterop.DestroyIcon(icon);
        if (!shown) return;
        _iconShown = true;
        _hide?.Stop();
        _hide = new DispatcherTimer(TimeSpan.FromSeconds(10), DispatcherPriority.Background, (_, _) => RemoveIcon());
        _hide.Start();
    }

    void RemoveIcon()
    {
        _hide?.Stop();
        if (!_iconShown) return;
        _iconShown = false;
        var data = new WinInterop.NotifyIconData { Size = (uint)Marshal.SizeOf<WinInterop.NotifyIconData>(), Hwnd = Hwnd, Id = IconId, Tip = "", Info = "", InfoTitle = "" };
        try { WinInterop.Shell_NotifyIconW(WinInterop.NimDelete, ref data); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }

    public void Dispose()
    {
        RemoveIcon();
        if (_list != null) { try { Marshal.ReleaseComObject(_list); } catch (ArgumentException) { } _list = null; }
    }
}
