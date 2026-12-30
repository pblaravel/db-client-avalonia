using System.ComponentModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using BDClientPB.Converters;
using BDClientPB.Core.Data;
using BDClientPB.ViewModels.Workspace;

namespace BDClientPB.Controls;

public sealed partial class ResultGrid : DataGrid
{
    private const double NarrowestColumn = 84;
    private const double WidestColumn = 340;
    private const double CellPadding = 26;
    private const double HeaderPadding = 34;
    private const double KeyIconWidth = 21;
    private const double NameFontSize = 12.5;
    private const double TypeFontSize = 11;
    private const int MeasuredCells = 8;

    public static readonly StyledProperty<ResultGridViewModel?> SourceProperty =
        AvaloniaProperty.Register<ResultGrid, ResultGridViewModel?>(nameof(Source));

    public static readonly StyledProperty<ICommand?> OpenCommandProperty =
        AvaloniaProperty.Register<ResultGrid, ICommand?>(nameof(OpenCommand));

    private bool _isSyncing;
    private bool _needsWidths;

    public ResultGrid()
    {
        InitializeComponent();
        Sorting += OnSorting;
        SelectionChanged += OnGridSelectionChanged;
        CurrentCellChanged += OnCurrentCellChanged;
        DoubleTapped += OnDoubleTapped;
    }

    public ResultGridViewModel? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public ICommand? OpenCommand
    {
        get => GetValue(OpenCommandProperty);
        set => SetValue(OpenCommandProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(DataGrid);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SourceProperty)
            return;

        var (previous, current) = change.GetOldAndNewValue<ResultGridViewModel?>();
        if (previous is not null)
            previous.PropertyChanged -= OnSourceChanged;
        if (current is null)
            return;

        current.PropertyChanged += OnSourceChanged;
        ShowColumns(current);
        ShowRows(current);
        ShowSelection(current);
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs change)
    {
        if (_isSyncing || Source is not { } source)
            return;

        switch (change.PropertyName)
        {
            case nameof(ResultGridViewModel.Headers):
                ShowColumns(source);
                break;
            case nameof(ResultGridViewModel.Rows):
                ShowRows(source);
                break;
            case nameof(ResultGridViewModel.SelectedRows):
                ShowSelection(source);
                break;
        }
    }

    private void ShowColumns(ResultGridViewModel source) => Sync(() =>
    {
        Columns.Clear();
        foreach (var header in source.Headers)
        {
            Columns.Add(new DataGridTemplateColumn
            {
                Header = header,
                CellTemplate = new FuncDataTemplate<ResultRow>((_, _) => CreateCell(header), supportsRecycling: true),
                CanUserSort = true,
                MinWidth = NarrowestColumn / 2,
                Width = new DataGridLength(MeasureColumn(header, [])),
            });
        }

        _needsWidths = true;
    });

    private void ShowRows(ResultGridViewModel source) => Sync(() =>
    {
        ItemsSource = source.Rows;
        if (!_needsWidths || source.Rows.Count == 0)
            return;

        _needsWidths = false;
        foreach (var column in Columns)
            column.Width = new DataGridLength(MeasureColumn((ColumnHeader)column.Header, source.Rows));
    });

    private void ShowSelection(ResultGridViewModel source) => Sync(() =>
    {
        SelectedItems.Clear();
        foreach (var row in source.SelectedRows)
            SelectedItems.Add(row);
        if (source.SelectedRows is [var first, ..])
            ScrollIntoView(first, null);
    });

    private void Sync(Action update)
    {
        var wasSyncing = _isSyncing;
        _isSyncing = true;
        try
        {
            update();
        }
        finally
        {
            _isSyncing = wasSyncing;
        }
    }

    private void OnGridSelectionChanged(object? sender, SelectionChangedEventArgs change)
    {
        if (!_isSyncing && Source is { } source)
            Sync(() => source.SelectedRows = SelectedItems.OfType<ResultRow>().ToArray());
    }

    private void OnCurrentCellChanged(object? sender, EventArgs change)
    {
        if (Source is { } source && CurrentColumn?.Header is ColumnHeader header)
            source.CurrentColumn = header;
    }

    private void OnSorting(object? sender, DataGridColumnEventArgs sorting)
    {
        sorting.Handled = true;
        if (sorting.Column.Header is ColumnHeader header)
            Source?.Sort(header);
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs tapped)
    {
        if ((tapped.Source as Visual)?.FindAncestorOfType<DataGridRow>(includeSelf: true) is not null && OpenCommand?.CanExecute(null) == true)
            OpenCommand.Execute(null);
    }

    private double MeasureColumn(ColumnHeader header, IReadOnlyList<ResultRow> rows)
    {
        var longest = rows
            .Select(row => CellText.Preview(row.Values[header.Index]))
            .OrderByDescending(text => text.Length)
            .Take(MeasuredCells)
            .Select(text => MeasureText(text, FontWeight.Normal, FontSize))
            .DefaultIfEmpty()
            .Max();
        var title = Math.Max(
            MeasureText(header.Name, FontWeight.SemiBold, NameFontSize),
            MeasureText(header.DataType, FontWeight.Normal, TypeFontSize));
        var width = Math.Max(longest + CellPadding, title + HeaderPadding + (header.IsKey ? KeyIconWidth : 0));
        return Math.Ceiling(Math.Clamp(width, NarrowestColumn, WidestColumn));
    }

    private double MeasureText(string text, FontWeight weight, double fontSize)
    {
        using var layout = new TextLayout(text, new Typeface(FontFamily, FontStyle.Normal, weight), fontSize, foreground: null);
        return layout.WidthIncludingTrailingWhitespace;
    }

    private static TextBlock CreateCell(ColumnHeader header)
    {
        var path = $"{nameof(ResultRow.Values)}[{header.Index}]";
        var cell = new TextBlock { Classes = { "cell" } };
        cell.Classes.Set("number", header.IsNumber);
        cell.Bind(TextBlock.TextProperty, new Binding(path) { Converter = ValueConverters.Preview });
        cell.BindClass("null", new Binding(path) { Converter = ObjectConverters.IsNull }, cell);
        return cell;
    }
}
