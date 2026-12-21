using System.Globalization;
using Avalonia.Data.Converters;

namespace Ogive.Controls;

/// <summary>Turns a tip's text (name on the first line, help below) into what a tooltip shows (<see cref="TipContent"/>),
/// for a binding.</summary>
public sealed class TipConverter : IValueConverter
{
    public static readonly TipConverter Instance = new();
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => TipContent.Of(value as string);
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
