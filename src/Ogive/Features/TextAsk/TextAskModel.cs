using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Ogive.Features.TextAsk;

/// <summary>One question answered with a line of text, asked over the sheet it belongs to (a User line's name or
/// its Ba). The sheet stays open behind it; closing the sheet answers null.</summary>
public sealed partial class TextAskModel : ObservableObject
{
    TaskCompletionSource<string?>? _ask;

    [ObservableProperty] bool _isOpen;
    [ObservableProperty] string _title = "";
    [ObservableProperty] string _label = "";
    [ObservableProperty] string _text = "";
    /// <summary>The button that goes on.</summary>
    [ObservableProperty] string _doneText = "";

    /// <summary>Answers instead of the panel: title, label, suggested text; null = the panel asks (tests and the
    /// screenshots set it).</summary>
    public Func<string, string, string, Task<string?>>? Override { get; set; }

    /// <summary>Asks for a line of text, with <paramref name="suggested"/> typed in; null when the user goes back.</summary>
    public async Task<string?> Ask(string title, string label, string suggested, string done)
    {
        if (Override is { } answer) return await answer(title, label, suggested);
        _ask?.TrySetResult(null);
        var ask = _ask = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        (Title, Label, Text, DoneText) = (title, label, suggested, done);
        IsOpen = true;
        try { return await ask.Task; }
        finally
        {
            if (ReferenceEquals(_ask, ask)) { _ask = null; IsOpen = false; Text = ""; }
        }
    }

    [RelayCommand]
    public void Done()
    {
        if (string.IsNullOrWhiteSpace(Text)) return;
        _ask?.TrySetResult(Text.Trim());
    }

    [RelayCommand]
    public void Back() => _ask?.TrySetResult(null);
}
