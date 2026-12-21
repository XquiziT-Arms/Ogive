using System.Text.RegularExpressions;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

namespace Ogive.SelfTest;

/// <summary>The screen-reader name check, shared by the shots tool and the UI tests: every
/// control on screen that a screen reader stops at must say a real name. A button or list row whose content is not
/// plain text otherwise falls back to the content's <c>ToString</c>, which is a .NET type name
/// ("Avalonia.Controls.StackPanel") or a record dump ("LadderRow { Index = 0, … }").</summary>
public static partial class NameAudit
{
    /// <summary>One line per control on screen with no name or a name that is not words:
    /// <c>NO NAME scene: Button 'Avalonia.Controls.Grid'</c>.</summary>
    public static IEnumerable<string> Check(Window win, string scene)
    {
        foreach (var c in win.GetVisualDescendants().OfType<Control>())
        {
            if (!c.IsEffectivelyVisible || !Spoken(c)) continue;
            var peer = ControlAutomationPeer.CreatePeerForElement(c);
            bool drawn = c.GetType().Namespace == "Ogive.Controls";
            if (!peer.IsControlElement() && !drawn) continue;
            string name = peer.GetName() ?? "";
            string? why = !peer.IsControlElement() ? "not in the automation tree" : Bad(name);
            if (why != null) yield return $"NO NAME {scene}: {c.GetType().Name}{(string.IsNullOrEmpty(c.Name) ? "" : "#" + c.Name)} '{Short(name)}' ({why}) {Where(c)}";
        }
    }

    /// <summary>Every name a screen reader hears on screen, "Type = name", for reading through by hand.</summary>
    public static IEnumerable<string> Names(Window win)
    {
        foreach (var c in win.GetVisualDescendants().OfType<Control>())
        {
            if (!c.IsEffectivelyVisible || !Spoken(c)) continue;
            var peer = ControlAutomationPeer.CreatePeerForElement(c);
            if (peer.IsControlElement()) yield return $"{c.GetType().Name} = {peer.GetName()}";
        }
    }

    /// <summary>Why a spoken name is not a name, or null when it is one.</summary>
    public static string? Bad(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "empty";
        if (name.Contains("{0}") || name.Contains("{1}")) return "unfilled";
        if (TypeName().IsMatch(name)) return "a type name";
        if (RecordDump().IsMatch(name)) return "a record dump";
        if (TextKey().IsMatch(name)) return "a text key with no text";
        return null;
    }

    /// <summary>The controls a screen reader stops at and reads by name: anything pressed or picked (buttons, toggles,
    /// list rows, menu items, tabs), anything that takes the keys, and the controls Ogive draws itself.</summary>
    static bool Spoken(Control c)
    {
        if (c is Ogive.Controls.Icon or Ogive.Controls.LogoMark or Ogive.Controls.Spotlight or Ogive.Controls.DashedLine or Ogive.Controls.HistSwatch or Ogive.Controls.TradeSwatch) return false;   // decoration (a legend's swatch, read by its label)
        if (c is Ogive.Controls.HyphenText) return false;   // A text block that draws its soft hyphens, read as text like any other
        if (c is Ogive.Controls.LazyView) return false;   // Only holds a sheet's view, which is read itself
        if (c is Ogive.Controls.ColumnsPanel) return false;   // Only lays out the keyboard sheet's columns, read by their rows
        if (c is Border { Classes: var cls } && cls.Contains("overlay")) return true;   // a sheet's card is a window to a screen reader: named
        if (c is TextBox or ScrollViewer or ItemsControl and not ListBox and not ComboBox) return false;   // a text box speaks its text; lists are named by their rows
        if (c is Button or ToggleButton or ListBoxItem or ComboBoxItem or MenuItem or TabItem or CheckBox or RadioButton) return true;
        if (c.GetType().Namespace == "Ogive.Controls") return true;
        return c.Focusable && c.IsTabStop && c is not Window && c is not ContentPresenter && c is not Panel && c is not Border;
    }

    /// <summary>Where the control is, to find it in the views: the view it is in and its tooltip or first text.</summary>
    static string Where(Control c)
    {
        string view = c.GetVisualAncestors().OfType<UserControl>().FirstOrDefault()?.GetType().Name ?? "MainWindow";
        string? tip = ToolTip.GetTip(c) as string ?? c.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
        return $"[in {view}{(tip == null ? "" : ": " + Short(tip))}]";
    }

    static string Short(string s) => s.Length > 60 ? s[..57] + "…" : s;

    [GeneratedRegex(@"^(Avalonia|Ogive|System|Grt|CommunityToolkit)(\.\w+)+(`\d+)?(\[.*\])?$")]
    private static partial Regex TypeName();

    [GeneratedRegex(@"^\w+ \{ .*=.*\}$")]
    private static partial Regex RecordDump();

    /// <summary>"Ladder.OfLimitSpoken": what <c>Loc.T</c> gives back for a key missing from every language file.</summary>
    [GeneratedRegex(@"^[A-Z][A-Za-z0-9]*(\.[A-Z][A-Za-z0-9]*)+$")]
    private static partial Regex TextKey();
}
