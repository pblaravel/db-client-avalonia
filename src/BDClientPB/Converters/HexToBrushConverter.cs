using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace BDClientPB.Converters;

public sealed class HexToBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string text && Color.TryParse(text, out var color))
            return new SolidColorBrush(color);
        return new SolidColorBrush(Color.Parse("#7C6AF2"));
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
