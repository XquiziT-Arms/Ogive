using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input.TextInput;

namespace Ogive.Controls;

/// <summary>A box for a password. It draws as every other box (the text box's own look) with one • per
/// character, and tells a screen reader no more than it shows: its value is the dots (<see cref="PasswordBoxPeer"/>), never
/// the typed text, and a value set from outside is refused. It also tells the platform's text input that this is a
/// password (no suggestions, nothing learned or kept from it) as far as Avalonia lets a box say so. Avalonia 12.1 has no way
/// for a peer to set the screen reader's "is password" flag itself.</summary>
public class PasswordBox : TextBox
{
    public const char Dot = '•';

    protected override Type StyleKeyOverride => typeof(TextBox);

    public PasswordBox()
    {
        PasswordChar = Dot;
        TextInputOptions.SetContentType(this, TextInputContentType.Password);
        TextInputOptions.SetIsSensitive(this, true);
        TextInputOptions.SetShowSuggestions(this, false);
    }

    /// <summary>What a screen reader gets for <paramref name="text"/>: one • per character, or "" for none.</summary>
    public static string Masked(string? text) => string.IsNullOrEmpty(text) ? "" : new string(Dot, text.Length);

    protected override AutomationPeer OnCreateAutomationPeer() => new PasswordBoxPeer(this);
}

/// <summary>A password box as a screen reader gets it: an edit with its name, placeholder and help text,
/// whose value is the dots shown (<see cref="PasswordBox.Masked"/>) and whose value cannot be set from outside (a value
/// sent is refused: the box keeps what was typed). A change is said as dots too, so the typed text never leaves the box
/// through the screen reader's events.</summary>
public sealed class PasswordBoxPeer : ControlAutomationPeer, IValueProvider
{
    string _last;

    public PasswordBoxPeer(PasswordBox owner) : base(owner)
    {
        _last = PasswordBox.Masked(owner.Text);
        owner.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty) return;
            string now = PasswordBox.Masked(owner.Text);
            if (now == _last) return;
            string old = _last;
            _last = now;
            RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, old, now);
        };
    }

    PasswordBox Box => (PasswordBox)Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Edit;
    protected override string GetClassNameCore() => nameof(PasswordBox);
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;
    /// <summary>Its name as set, else its placeholder: never anything taken from its text.</summary>
    protected override string? GetNameCore() => AutomationProperties.GetName(Owner) is { Length: > 0 } name ? name : Box.PlaceholderText;

    public bool IsReadOnly => Box.IsReadOnly || !Box.IsEffectivelyEnabled;

    /// <summary>The dots shown, never the text typed.</summary>
    public string Value => PasswordBox.Masked(Box.Text);

    /// <summary>Refused: a password is typed into the box, never set through the screen reader (nothing changes).</summary>
    public void SetValue(string? value) { }
}
