using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;
using BDClientPB.Models;
using BDClientPB.ViewModels;

namespace BDClientPB.Views;

public sealed class ResultGridBinder : IDisposable
{
    private readonly DataGrid _grid;
    private readonly IResultPresenter _presenter;
    private readonly IDataTemplate _headerTemplate;
    private int _stamp = int.MinValue;

    public ResultGridBinder(DataGrid grid, IResultPresenter presenter, IDataTemplate headerTemplate)
    {
        _grid = grid;
        _presenter = presenter;
        _headerTemplate = headerTemplate;
        _presenter.PropertyChanged += OnPropertyChanged;
        _presenter.SelectionResetRequested += OnSelectionReset;
        _grid.Sorting += OnSorting;
        _grid.SelectionChanged += OnSelectionChanged;
        Rebuild();
    }

    public void Dispose()
    {
        _presenter.PropertyChanged -= OnPropertyChanged;
        _presenter.SelectionResetRequested -= OnSelectionReset;
        _grid.Sorting -= OnSorting;
        _grid.SelectionChanged -= OnSelectionChanged;
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IResultPresenter.ColumnsStamp))
            Rebuild();
    }

    private void Rebuild()
    {
        if (_presenter.ColumnsStamp == _stamp)
            return;
        _stamp = _presenter.ColumnsStamp;
        _grid.Columns.Clear();
        for (var i = 0; i < _presenter.Headers.Count; i++)
        {
            var index = i;
            var numeric = _presenter.Headers[i].Badge == "#";
            _grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = _presenter.Headers[i],
                HeaderTemplate = _headerTemplate,
                CellTemplate = new FuncDataTemplate<ResultRow>((_, _) => BuildCell(index, numeric), true),
                Width = new DataGridLength(1, DataGridLengthUnitType.SizeToCells),
                MinWidth = numeric ? 88 : 120,
                MaxWidth = 420,
                CanUserSort = true,
                CanUserResize = true,
                CanUserReorder = true,
            });
        }
    }

    private static Control BuildCell(int index, bool numeric)
    {
        var text = new TextBlock
        {
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            TextAlignment = numeric ? TextAlignment.Right : TextAlignment.Left,
            Margin = new Avalonia.Thickness(12, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        text.Bind(TextBlock.TextProperty, new Binding($"{nameof(ResultRow.Text)}[{index}]"));
        text.Bind(TextBlock.FontStyleProperty, new Binding($"{nameof(ResultRow.IsNull)}[{index}]")
        {
            Converter = NullFontStyleConverter.Instance,
        });
        text.Bind(TextBlock.OpacityProperty, new Binding($"{nameof(ResultRow.IsNull)}[{index}]")
        {
            Converter = NullOpacityConverter.Instance,
        });
        text.Bind(ToolTip.TipProperty, new Binding($"{nameof(ResultRow.Text)}[{index}]"));
        return text;
    }

    private void OnSorting(object? sender, DataGridColumnEventArgs e)
    {
        e.Handled = true;
        if (e.Column.Header is ColumnHeaderModel header)
            _presenter.SortBy(header.Name);
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _presenter.SetSelectedRows(_grid.SelectedItems.OfType<ResultRow>().ToList());
    }

    private void OnSelectionReset(object? sender, EventArgs e) => _grid.SelectedItems.Clear();

    private sealed class NullFontStyleConverter : IValueConverter
    {
        public static NullFontStyleConverter Instance { get; } = new();

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is true ? FontStyle.Italic : FontStyle.Normal;

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    private sealed class NullOpacityConverter : IValueConverter
    {
        public static NullOpacityConverter Instance { get; } = new();

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is true ? 0.45 : 1d;

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
