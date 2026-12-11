using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Data.Converters;

namespace Ciron.UI.Controls;

/// <summary>
/// True when any of the bound booleans is true. Used to show a single card backdrop behind
/// whichever overlay sheet (menu, settings, Escudo, etc.) is open, so every sheet shares the
/// same elegant surface without each one carrying its own background.
/// </summary>
public sealed class AnyTrueConverter : IMultiValueConverter
{
    public static AnyTrueConverter Instance { get; } = new();

    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
        => values.Any(v => v is true);
}
