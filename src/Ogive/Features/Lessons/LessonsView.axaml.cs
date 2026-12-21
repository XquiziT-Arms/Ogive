using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;

namespace Ogive.Features.Lessons;

/// <summary>The lessons sheet. The scrim closes it; the keys are the shell's (Esc) and the controls' own
/// (Tab, the arrows on the steps). A new lesson starts at its top, not where the last one was scrolled to.</summary>
public sealed partial class LessonsView : UserControl
{
    LessonsViewModel? _vm;

    public LessonsView()
    {
        InitializeComponent();
        Scrim.PointerPressed += (_, _) => (DataContext as LessonsViewModel)?.Close();
        Ogive.Controls.SheetFocus.FocusFirstOnShow(this);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Watch(VisualRoot != null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch(true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Watch(false);   // the shell outlives a closed window: it keeps no handler of a view
    }

    void Watch(bool on)
    {
        if (_vm != null) _vm.PropertyChanged -= Changed;
        _vm = on ? DataContext as LessonsViewModel : null;
        if (_vm != null) _vm.PropertyChanged += Changed;
    }

    void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LessonsViewModel.LessonId) or nameof(LessonsViewModel.IsOpen)) LessonScroll.Offset = default(Vector);
    }
}
