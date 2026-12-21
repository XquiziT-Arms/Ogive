using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using Grt.Core;
using Ogive.Setup;

namespace Ogive.ShellEx;

/// <summary>What Explorer hands a handler (the file's bytes as a stream, never its path) and the words of the
/// preview, in Ogive's language.</summary>
static class Handed
{
    /// <summary>The stream's bytes, no more than GMP reads, and the file's name. Null when it is larger.</summary>
    public static (MemoryStream? Bytes, string Name) Read(IStream stream)
    {
        string name = "";
        try
        {
            stream.Stat(out var stat, 0);
            name = Path.GetFileNameWithoutExtension(stat.pwcsName ?? "");
            if (stat.cbSize > BoundedFile.MaxBytes) return (null, name);
        }
        catch (COMException) { }
        var bytes = new MemoryStream();
        var buffer = new byte[81920];
        nint read = Marshal.AllocCoTaskMem(sizeof(int));
        try
        {
            while (true)
            {
                stream.Read(buffer, buffer.Length, read);
                int n = Marshal.ReadInt32(read);
                if (n <= 0) break;
                if (bytes.Length + n > BoundedFile.MaxBytes) return (null, name);
                bytes.Write(buffer, 0, n);
            }
        }
        finally { Marshal.FreeCoTaskMem(read); }
        bytes.Position = 0;
        return (bytes, name);
    }

    public static (SetupLang Lang, bool Imperial) Words()
    {
        var (language, imperial) = SetupLang.ReadPrefs(Path.Combine(
            SetupLang.DataFolder(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)), "prefs.json"));
        return (SetupLang.Load(typeof(Handed).Assembly, language, CultureInfo.CurrentUICulture), imperial);
    }
}

/// <summary>A load's thumbnail in Explorer, its pressure curve on a light card (thumbnails are kept by Explorer
/// whatever its theme, so one look is used).</summary>
[ComVisible(true), Guid(ShellExIds.Thumbnail), ClassInterface(ClassInterfaceType.None), SupportedOSPlatform("windows")]
public sealed class ThumbnailProvider : IInitializeWithStream, IThumbnailProvider
{
    PreviewData? _data;
    bool _read;

    public void Initialize(IStream stream, uint mode)
    {
        if (_read) throw new COMException("", unchecked((int)0x8007139F));   // HRESULT_FROM_WIN32(ERROR_ALREADY_INITIALIZED)
        _read = true;
        var (bytes, _) = Handed.Read(stream);
        _data = bytes == null ? null : LoadPreview.Read(bytes);
        try { Marshal.ReleaseComObject(stream); } catch (ArgumentException) { }
    }

    public void GetThumbnail(uint cx, out nint bitmap, out uint alphaType)
    {
        bitmap = 0;
        alphaType = 2;   // WTSAT_ARGB
        if (_data == null) throw new COMException("", Win32.EFail);   // Explorer shows the file type's icon
        int w = (int)Math.Clamp(cx, 16u, 2560u), h = Math.Max(12, w * 3 / 4);
        var px = CurveRaster.Draw(_data, w, h, ThumbLook.Light);
        var info = Win32.BitmapInfoHeader.TopDown(w, h);
        bitmap = Win32.CreateDIBSection(0, ref info, 0, out var bits, 0, 0);
        if (bitmap == 0 || bits == 0) throw new COMException("", Win32.EFail);
        Marshal.Copy(px, 0, bits, px.Length);
    }
}

/// <summary>A load in Explorer's preview pane: its names, peak pressure, muzzle velocity and limit as model
/// estimates, and its pressure curve, in the pane's own colours (light or dark Explorer).</summary>
[ComVisible(true), Guid(ShellExIds.Preview), ClassInterface(ClassInterfaceType.None), SupportedOSPlatform("windows")]
public sealed class PreviewHandler : IPreviewHandler, IInitializeWithStream, IObjectWithSite, IOleWindow, IPreviewHandlerVisuals
{
    const string ClassName = "OgiveLoadPreview";
    static readonly Win32.WndProc Proc = WindowProc;
    static readonly Dictionary<nint, PreviewHandler> Windows = [];
    static bool _registered;

    nint _parent, _window;
    Rect _rect;
    object? _site;
    PreviewData? _data;
    string _name = "";
    Argb? _background, _text;

    public void Initialize(IStream stream, uint mode)
    {
        var (bytes, name) = Handed.Read(stream);
        _name = name;
        _data = bytes == null ? null : LoadPreview.Read(bytes);
        try { Marshal.ReleaseComObject(stream); } catch (ArgumentException) { }
    }

    public void SetWindow(nint hwnd, ref Rect rect)
    {
        (_parent, _rect) = (hwnd, rect);
        if (_window != 0) { Win32.DestroyWindow(_window); Windows.Remove(_window); _window = 0; }
    }

    public void SetRect(ref Rect rect)
    {
        _rect = rect;
        if (_window != 0) Win32.MoveWindow(_window, rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, true);
    }

    public void DoPreview()
    {
        if (_parent == 0) throw new COMException("", Win32.EFail);
        if (!_registered)
        {
            var wc = new Win32.WndClassEx
            {
                Size = (uint)Marshal.SizeOf<Win32.WndClassEx>(), Proc = Proc, Instance = Win32.GetModuleHandleW(null), ClassName = ClassName,
            };
            Win32.RegisterClassExW(ref wc);
            _registered = true;
        }
        _window = Win32.CreateWindowExW(0, ClassName, "", Win32.WsChild | Win32.WsVisible | Win32.WsClipSiblings,
            _rect.Left, _rect.Top, _rect.Right - _rect.Left, _rect.Bottom - _rect.Top, _parent, 0, Win32.GetModuleHandleW(null), 0);
        if (_window == 0) throw new COMException("", Win32.EFail);
        Windows[_window] = this;
        Win32.InvalidateRect(_window, 0, true);
    }

    public void Unload()
    {
        if (_window != 0) { Windows.Remove(_window); Win32.DestroyWindow(_window); _window = 0; }
        _data = null;
    }

    public void SetFocus() { if (_window != 0) Win32.SetFocus(_window); }
    public void QueryFocus(out nint hwnd) => hwnd = Win32.GetFocus();
    public int TranslateAccelerator(ref Msg msg) => 1;   // S_FALSE: not handled here

    public void SetSite(object? site) => _site = site;
    public void GetSite(ref Guid riid, out object? site) => site = _site;
    public void GetWindow(out nint hwnd) => hwnd = _window;
    public void ContextSensitiveHelp(bool enterMode) => throw new NotImplementedException();

    public void SetBackgroundColor(uint color) => _background = Argb.FromColorRef(color);
    public void SetFont(nint logFont) { }
    public void SetTextColor(uint color) => _text = Argb.FromColorRef(color);

    static nint WindowProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == Win32.WmEraseBkgnd) return 1;
        if (msg == Win32.WmPaint && Windows.TryGetValue(hwnd, out var handler))
        {
            var hdc = Win32.BeginPaint(hwnd, out var ps);
            try { handler.Paint(hwnd, hdc); }
            catch (Exception e) when (e is not OutOfMemoryException) { }
            finally { Win32.EndPaint(hwnd, ref ps); }
            return 0;
        }
        return Win32.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    void Paint(nint hwnd, nint hdc)
    {
        Win32.GetClientRect(hwnd, out var client);
        int w = client.Right - client.Left, h = client.Bottom - client.Top;
        if (w <= 0 || h <= 0) return;
        var look = ThumbLook.For(_background ?? ThumbLook.Light.Card);
        var card = _background ?? look.Card;
        var text = _text ?? look.Text;
        var (lang, imperial) = Handed.Words();
        var words = PreviewText.Of(_data, _name, lang, imperial);
        var layout = PreviewLayout.For(w, h, Win32.GetDpiForWindow(hwnd) is var dpi and > 0 ? dpi / 96.0 : 1, words.Numbers.Count, words.Message);
        var brush = Win32.CreateSolidBrush(Win32.ColorRef(card));
        Win32.FillRect(hdc, ref client, brush);
        Win32.DeleteObject(brush);
        if (layout.Graph.Width > 8 && layout.Graph.Height > 8)
        {
            var px = CurveRaster.Draw(_data, layout.Graph.Width, layout.Graph.Height, look with { Card = card }, frame: false);
            var info = Win32.BitmapInfoHeader.TopDown(layout.Graph.Width, layout.Graph.Height);
            Win32.SetDIBitsToDevice(hdc, layout.Graph.X, layout.Graph.Y, (uint)layout.Graph.Width, (uint)layout.Graph.Height, 0, 0, 0,
                (uint)layout.Graph.Height, px, ref info, 0);
        }
        Win32.SetBkMode(hdc, 1);   // TRANSPARENT
        void Line(string s, PreviewLayout.Box box, int size, int weight, Argb colour, bool wrap = false)
        {
            if (s.Length == 0 || box.Height <= 0) return;
            var font = Win32.CreateFontW(-size, 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");   // CLEARTYPE_QUALITY
            var old = Win32.SelectObject(hdc, font);
            Win32.SetTextColor(hdc, Win32.ColorRef(colour));
            var r = new Rect { Left = box.X, Top = box.Y, Right = box.X + box.Width, Bottom = box.Y + box.Height };
            Win32.DrawTextW(hdc, s, s.Length, ref r, wrap ? Win32.DtWordBreak | Win32.DtEndEllipsis | Win32.DtNoPrefix
                : Win32.DtSingleLine | Win32.DtEndEllipsis | Win32.DtNoPrefix | Win32.DtVCenter);
            Win32.SelectObject(hdc, old);
            Win32.DeleteObject(font);
        }
        var muted = _text.HasValue ? text : look.TextMuted;
        Line(words.Title, layout.Title, layout.TitleSize, 600, text);
        Line(words.Subtitle, layout.Subtitle, layout.TextSize, 400, muted);
        for (int i = 0; i < words.Numbers.Count; i++) Line(words.Numbers[i], layout.Numbers[i], layout.TextSize, 400, text, wrap: words.Message);
        Line(words.Label, layout.Label, layout.SmallSize, 400, muted, wrap: true);
    }
}
