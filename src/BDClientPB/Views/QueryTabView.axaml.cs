using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using BDClientPB.ViewModels;

namespace BDClientPB.Views;

public partial class QueryTabView : UserControl
{
    private ResultGridBinder? _binder;

    public QueryTabView()
    {
        InitializeComponent();
        Editor.AddHandler(KeyDownEvent, OnEditorKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Attach();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Attach();
    }

    private void Attach()
    {
        _binder?.Dispose();
        _binder = null;
        if (DataContext is not QueryTabViewModel viewModel)
            return;
        if (Application.Current?.FindResource("ColumnHeaderTemplate") is not IDataTemplate template)
            return;
        _binder = new ResultGridBinder(Grid, viewModel, template);
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
            return;
        if (DataContext is not QueryTabViewModel viewModel)
            return;
        e.Handled = true;
        viewModel.ExecuteCommand.Execute(null);
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        _binder?.Dispose();
        _binder = null;
        base.OnUnloaded(e);
    }
}
