using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Ogive.Design;
using Ogive.Features.Shell;

namespace Ogive.Platform;

/// <summary>Ogive's look follows the system as it changes, live. Avalonia tells of a change of
/// light or dark, accent colour and contrast (<see cref="IPlatformSettings.ColorValuesChanged"/>); on Windows the high
/// contrast colours are read as well (<c>GetSysColor</c>), and asked again every two seconds, since a change of high
/// contrast theme while high contrast stays on is not always told. The look itself is worked out in
/// <see cref="SystemLook.Resolve"/>, without a window.</summary>
public sealed class OsLook : IDisposable
{
    readonly Application _app;
    readonly MainWindow _window;
    readonly ShellViewModel _shell;
    readonly IPlatformSettings? _settings;
    readonly DispatcherTimer? _poll;
    SystemLookInput? _last;
    string _lastTheme = "";

    OsLook(Application app, MainWindow window, ShellViewModel shell)
    {
        (_app, _window, _shell) = (app, window, shell);
        _settings = app.PlatformSettings;
        if (_settings != null) _settings.ColorValuesChanged += OnChanged;
        shell.ThemeSettingChanged += Refresh;
        if (OperatingSystem.IsWindows())
        {
            _poll = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => Apply(false));
            _poll.Start();
        }
    }

    /// <summary>Starts following, and puts the look on at once (before the window shows).</summary>
    public static OsLook Start(Application app, MainWindow window, ShellViewModel shell)
    {
        var look = new OsLook(app, window, shell);
        look.Apply(true);
        return look;
    }

    void OnChanged(object? sender, PlatformColorValues e) => Dispatcher.UIThread.Post(() => Apply(false));

    void Refresh() => Apply(true);

    /// <summary>What the system says now. Never throws: a system that cannot be asked says nothing.</summary>
    public static SystemLookInput? Read(IPlatformSettings? settings)
    {
        PlatformColorValues? values = null;
        try { values = settings?.GetColorValues(); }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or PlatformNotSupportedException) { }
        bool dark = values?.ThemeVariant == PlatformThemeVariant.Dark;
        Color? accent = values is { } v && v.AccentColor1.A > 0 ? v.AccentColor1 : null;
        bool high = values?.ContrastPreference == ColorContrastPreference.High;
        SystemColors? colors = null;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var hc = new WinInterop.HighContrastInfo { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<WinInterop.HighContrastInfo>() };
                if (WinInterop.SystemParametersInfoW(WinInterop.SpiGetHighContrast, hc.Size, ref hc, 0))
                    high = (hc.Flags & WinInterop.HcfHighContrastOn) != 0;
                if (high) colors = WindowsColors(WinInterop.GetSysColor);
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        }
        if (values == null && !high) return null;
        return new(dark, accent, high, colors);
    }

    /// <summary>The high contrast roles from Windows' system colours (<c>GetSysColor</c> gives 0x00BBGGRR).</summary>
    public static SystemColors WindowsColors(Func<int, uint> sysColor)
    {
        Color C(int index) { uint v = sysColor(index); return new Color(255, (byte)(v & 0xFF), (byte)((v >> 8) & 0xFF), (byte)((v >> 16) & 0xFF)); }
        return new(C(5), C(8), C(13), C(14), C(26), C(17), C(15), C(18));
    }

    void Apply(bool always)
    {
        var now = Read(_settings);
        string theme = _shell.Prefs.Theme;
        if (!always && now == _last && theme == _lastTheme) return;
        bool colourChanged = always || now != _last || theme != _lastTheme;
        (_last, _lastTheme) = (now, theme);
        if (!colourChanged) return;
        var look = SystemLook.Resolve(theme, now);
        Palette.Use(look.DarkSet, look.LightSet);
        Palette.Install(_app);
        _shell.FollowedDark(look.Dark);
        foreach (var v in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(_window)) v.InvalidateVisual();
    }

    public void Dispose()
    {
        _poll?.Stop();
        if (_settings != null) _settings.ColorValuesChanged -= OnChanged;
        _shell.ThemeSettingChanged -= Refresh;
    }
}
