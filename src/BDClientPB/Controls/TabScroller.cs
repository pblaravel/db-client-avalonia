using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;

namespace BDClientPB.Controls;

public sealed class TabScroller : ScrollViewer
{
    private const double WheelStep = 60;

    public static readonly StyledProperty<object?> ActiveItemProperty =
        AvaloniaProperty.Register<TabScroller, object?>(nameof(ActiveItem));

    public static readonly DirectProperty<TabScroller, bool> HasOverflowProperty =
        AvaloniaProperty.RegisterDirect<TabScroller, bool>(nameof(HasOverflow), scroller => scroller.HasOverflow);

    private bool _hasOverflow;

    public TabScroller()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
    }

    public object? ActiveItem
    {
        get => GetValue(ActiveItemProperty);
        set => SetValue(ActiveItemProperty, value);
    }

    public bool HasOverflow
    {
        get => _hasOverflow;
        private set => SetAndRaise(HasOverflowProperty, ref _hasOverflow, value);
    }

    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ActiveItemProperty)
            ShowActiveItemAfterLayout();
    }

    protected override void OnScrollChanged(ScrollChangedEventArgs e)
    {
        base.OnScrollChanged(e);
        HasOverflow = Extent.Width > Viewport.Width;
        if (e.ViewportDelta.X != 0)
            ShowActiveItemAfterLayout();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.Handled || !HasOverflow)
            return;

        Offset = Offset.WithX(Math.Clamp(Offset.X - (e.Delta.Y * WheelStep), 0, ScrollBarMaximum.X));
        e.Handled = true;
    }

    private void ShowActiveItemAfterLayout() => Dispatcher.UIThread.Post(ShowActiveItem, DispatcherPriority.Background);

    private void ShowActiveItem()
    {
        if (ActiveItem is { } item && Content is ItemsControl items)
            items.ContainerFromItem(item)?.BringIntoView();
    }
}
