using CommunityToolkit.Mvvm.Input;

namespace Ogive.Features.Brass;

/// <summary>The lot's cases (kept weights, sorting, logs) are on the Cases sheet; this opens it on the
/// chosen lot.</summary>
public sealed partial class BrassViewModel
{
    /// <summary>Opens the Cases sheet on a lot (the shell's; null: no Cases button).</summary>
    public Action<string>? ShowCases { get; set; }

    [RelayCommand]
    void OpenCases()
    {
        if (SelectedId.Length > 0) ShowCases?.Invoke(SelectedId);
    }
}
