using Ogive.Core;
using Ogive.Features.Palette;

namespace Ogive.Features.Shell;

/// <summary>The Conditions sheet's place in the shell. Kept apart from the shell's main file,
/// which only lists the sheet with the others and calls <see cref="WeatherActions"/>.</summary>
public sealed partial class ShellViewModel
{
    public Weather.WeatherViewModel Weather { get; } = new();

    /// <summary>Opens Conditions: the open load's measured strings with their own conditions, and the weather logs
    /// imported from a meter's CSV file. The side files are read the first time.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void OpenWeather()
    {
        Palette.Close();
        AboutOpen = ModelOpen = false;
        Weather.Say = Say;
        Weather.SayProblem = (text, e) => SayProblem(text, e);
        Weather.CurrentLoad = () => Session;
        Weather.PickOpen = title => Host?.PickOpenFileAsync(title, Loc.T("Weather.CsvKind"), "csv", "txt") ?? Task.FromResult<string?>(null);
        Weather.Open(Units);
    }

    /// <summary>The search box's actions for it: open Conditions, and import a weather log.</summary>
    IEnumerable<PaletteItem> WeatherActions(string g)
    {
        yield return new("sun", Loc.T("Weather.Title"), Loc.T("Weather.Detail"), "", g, OpenWeather);
        yield return new("folder", Loc.T("Weather.ImportAction"), Loc.T("Weather.ImportDetail"), "", g, () =>
        {
            OpenWeather();
            if (Weather.IsOpen && Weather.CanEditLogs) _ = Weather.ImportCsv();
        });
    }
}
