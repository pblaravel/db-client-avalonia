using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BDClientPB.ViewModels.Workspace;

namespace BDClientPB.Views;

public partial class RowEditorView : UserControl
{
    private RowEditorViewModel? _viewModel;

    public RowEditorView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
            _viewModel.FocusRequested -= OnFocusRequested;
        _viewModel = DataContext as RowEditorViewModel;
        if (_viewModel is not null)
            _viewModel.FocusRequested += OnFocusRequested;
    }

    private void OnFocusRequested(RowFieldViewModel field) =>
        Dispatcher.UIThread.Post(() => FocusField(field), DispatcherPriority.Background);

    private void FocusField(RowFieldViewModel field)
    {
        if (FieldList.ContainerFromItem(field) is not { } container)
            return;

        container.BringIntoView();
        var input = container.GetVisualDescendants()
            .OfType<Control>()
            .FirstOrDefault(control => control is TextBox or ComboBox && control.IsEffectivelyVisible);
        input?.Focus();
        if (input is TextBox text)
            text.CaretIndex = text.Text?.Length ?? 0;
    }

    private void OnResize(object? sender, VectorEventArgs e) => Width = Math.Clamp(Bounds.Width - e.Vector.X, MinWidth, MaxWidth);
}
