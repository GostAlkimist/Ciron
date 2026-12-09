using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;

namespace Ciron.UI.Controls;

/// <summary>Thicker border for the active tab, so it is told apart without relying on colour only.</summary>
public sealed class ActiveBorderConverter : IValueConverter
{
    public static ActiveBorderConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => new Thickness(value is true ? 3 : 0);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
