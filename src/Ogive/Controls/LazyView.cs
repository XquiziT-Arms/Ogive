using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls;

namespace Ogive.Controls;

/// <summary>Holds a sheet's view and builds it the first time the sheet opens, not when the window is made.
/// Before, the window built, styled and bound all 35 hidden sheets before its first frame. The view is made hidden, put in
/// the tree, then shown, so its own <c>IsVisible</c> handlers (<see cref="SheetFocus"/>, a sheet's first box) run as they
/// did when the window made it; after that <see cref="Open"/> only shows and hides it, as the <c>IsVisible</c> binding
/// did. The view gets its data from the holder (the sheet's view model).</summary>
public sealed class LazyView : Decorator
{
    public static readonly StyledProperty<bool> OpenProperty = AvaloniaProperty.Register<LazyView, bool>(nameof(Open));

    /// <summary>Whether the sheet is showing (bound to its view model's IsOpen).</summary>
    public bool Open { get => GetValue(OpenProperty); set => SetValue(OpenProperty, value); }

    /// <summary>The view's type (a control with a public constructor without arguments).</summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type? View
    {
        get => _view;
        set { _view = value; if (Open) Build(); }   // the binding of Open may come first
    }

    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    Type? _view;

    /// <summary>The view, or null before the sheet first opened.</summary>
    public Control? Built => Child;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != OpenProperty) return;
        bool open = change.GetNewValue<bool>();
        if (Child is { } view) { view.IsVisible = open; return; }
        if (!open || View == null) return;
        Build();
    }

    /// <summary>Makes the view now (when it is not made yet), shown when the sheet is open.</summary>
    public Control? Build()
    {
        if (Child != null || View == null) return Child;
        var view = (Control)Activator.CreateInstance(View)!;
        view.IsVisible = false;
        Child = view;
        view.IsVisible = Open;
        return view;
    }
}
