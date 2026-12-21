using Avalonia;
using Avalonia.Controls;

namespace Ogive.Design;

/// <summary>Small attached helpers for XAML.</summary>
public static class Ui
{
    /// <summary>A tone name from a view model ("ok", "warn", "danger", "muted", "pin0" …) becomes the style class
    /// "tone-…", so the colour comes from the theme and follows it.</summary>
    public static readonly AttachedProperty<string?> ToneProperty = AvaloniaProperty.RegisterAttached<StyledElement, string?>("Tone", typeof(Ui));

    public static string? GetTone(StyledElement e) => e.GetValue(ToneProperty);
    public static void SetTone(StyledElement e, string? value) => e.SetValue(ToneProperty, value);

    static Ui()
    {
        ToneProperty.Changed.AddClassHandler<StyledElement>((e, args) =>
        {
            if (args.OldValue is string { Length: > 0 } old) e.Classes.Remove("tone-" + old);
            if (args.NewValue is string { Length: > 0 } now) e.Classes.Add("tone-" + now);
        });
    }
}
