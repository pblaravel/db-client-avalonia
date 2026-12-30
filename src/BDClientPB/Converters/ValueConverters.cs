using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using BDClientPB.Core.Connections;
using BDClientPB.Core.Data;

namespace BDClientPB.Converters;

public static class ValueConverters
{
    public static FuncValueConverter<string?, Geometry?> Icon { get; } = new(name =>
        name is not null && Application.Current!.TryFindResource(name, out var icon) ? icon as Geometry : null);

    public static FuncValueConverter<string?, IBrush> Color { get; } = new(text =>
        new SolidColorBrush(Avalonia.Media.Color.TryParse(text, out var color) ? color : Avalonia.Media.Color.Parse(ConnectionColors.Default)));

    public static FuncValueConverter<bool, double> BusyOpacity { get; } = new(isBusy => isBusy ? 0.4 : 1);

    public static FuncValueConverter<string?, string> Preview { get; } = new(CellText.Preview);
}
