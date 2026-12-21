using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Ogive.Controls;
using Ogive.Core;
using Ogive.Features.Canvas;
using Ogive.Features.Ladder;
using Ogive.Features.Shell;

namespace Ogive.Features.Tour;

/// <summary>The first-run tour: a lit hole around what the step is about and a card beside it. It only reads the
/// window to find its targets; it never touches a load.</summary>
public sealed partial class TourView : UserControl
{
    public TourView()
    {
        InitializeComponent();
        SheetFocus.GiveBack(this);
        LayoutUpdated += (_, _) => Place();
        PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty) return;
            // the keys go to Next once the card is shown (focusing it in this change is too early: it does not take)
            if (IsVisible) Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (IsEffectivelyVisible) Next.Focus(); }, Avalonia.Threading.DispatcherPriority.Input);
            else _placed = _missing = "";
        };
    }

    /// <summary>The control a step points at, or null when it is not on screen.</summary>
    Control? Target(string id)
    {
        if (TopLevel.GetTopLevel(this) is not Visual top) return null;
        var all = top.GetVisualDescendants().OfType<Control>().ToList();
        Control? Named(params string[] names) => names.Select(n => all.FirstOrDefault(c => c.Name == n && c.IsEffectivelyVisible)).FirstOrDefault(c => c != null);
        return id switch
        {
            "pick" => all.FirstOrDefault(c => c.Name == "Inspector"),
            "drag" => all.OfType<ScrubField>().FirstOrDefault(f => f.Field is FieldViewModel v && v.Def == Fields.Temperature && f.IsEffectivelyVisible)
                      ?? all.OfType<ScrubField>().FirstOrDefault(f => f.IsEffectivelyVisible),
            "assist" => all.OfType<Button>().FirstOrDefault(b => b.DataContext is FieldViewModel { HasAssist: true } && b.IsEffectivelyVisible),
            "pin" => Named("PinButton", "PinRow"),
            "ladder" => Named("LadderSummary") ?? all.OfType<LadderView>().FirstOrDefault(c => c.IsEffectivelyVisible),
            "measured" => Named("MeasureStart", "MeasureTabs"),
            "card" => Named("TabStrip"),
            "find" => all.FirstOrDefault(c => c.Name == "SearchButton"),
            _ => null,
        };
    }

    string _placed = "";
    string _missing = "";

    void Place()
    {
        if (!IsVisible || DataContext is not ShellViewModel shell || Bounds.Width < 10) return;
        var hole = default(Rect);
        string id = shell.TourId;
        var target = Target(id);
        if (target is { IsEffectivelyVisible: true } t)
        {
            _missing = "";
            if (_placed != id) { _placed = id; if (id is "assist" or "drag") t.BringIntoView(); }   // scrolls the inspector, nothing else
            if (t.TranslatePoint(default, this) is { } at && t.Bounds.Width > 0)
                hole = new Rect(at, t.Bounds.Size).Inflate(id == "pick" ? -6 : 5).Intersect(new Rect(Bounds.Size).Deflate(4));
        }
        else if (id.Length > 0 && _missing != id)
        {
            // nothing on screen to point at: leave the stop out (checked again after layout has settled)
            _missing = id;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (shell.TourId == id && Target(id) is not { IsEffectivelyVisible: true }) shell.TourDrop();
            }, Avalonia.Threading.DispatcherPriority.Background);
        }
        double w = Bounds.Width, h = Bounds.Height;
        double most = Math.Max(120, h - 24);   // Held to the window, so a long card scrolls rather than run off
        if (Math.Abs(Card.MaxHeight - most) > 0.5) Card.MaxHeight = most;
        double cw = Card.Bounds.Width, ch = Card.Bounds.Height;
        double x, y;
        if (hole.Width < 2) { x = (w - cw) / 2; y = (h - ch) / 2; }
        else if (hole.Right + 18 + cw <= w - 12) { x = hole.Right + 18; y = hole.Top + (id == "pick" ? 24 : -24); }
        else if (hole.Bottom + 14 + ch <= h - 12) { x = hole.Right - cw; y = hole.Bottom + 14; }
        else if (hole.Top - 14 - ch >= 12) { x = hole.Right - cw; y = hole.Top - 14 - ch; }
        else { x = hole.Right - cw - 14; y = hole.Bottom - ch - 14; }
        double left = Math.Round(Math.Clamp(x, 12, Math.Max(12, w - cw - 12))), top = Math.Round(Math.Clamp(y, 12, Math.Max(12, h - ch - 12)));
        if (Spot.Hole != hole) Spot.Hole = hole;
        if (Avalonia.Controls.Canvas.GetLeft(Card) != left) Avalonia.Controls.Canvas.SetLeft(Card, left);
        if (Avalonia.Controls.Canvas.GetTop(Card) != top) Avalonia.Controls.Canvas.SetTop(Card, top);
    }
}
