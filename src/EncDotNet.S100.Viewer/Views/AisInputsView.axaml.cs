using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>The AIS inputs in the Library: the list, reordered by dragging or with Alt+Up and Alt+Down, and the selected input's details.</summary>
public partial class AisInputsView : UserControl
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    private readonly DispatcherTimer _timer;
    private AisInputItemViewModel? _dragged;

    /// <summary>Creates the view.</summary>
    public AisInputsView()
    {
        InitializeComponent();
        _timer = new DispatcherTimer(TickInterval, DispatcherPriority.Background, (_, _) => ViewModel?.Tick());
        _timer.Stop();

        // Before the list, which moves the selection on Up and Down.
        InputList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
    }

    private AisInputsViewModel? ViewModel => DataContext as AisInputsViewModel;

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateTimer();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty)
        {
            UpdateTimer();
        }
    }

    /// <summary>The countdowns run only while they can be seen.</summary>
    private void UpdateTimer()
    {
        // Set by a style or binding before the constructor has made the timer.
        if (_timer is null)
        {
            return;
        }

        if (IsVisible && this.IsAttachedToVisualTree())
        {
            ViewModel?.Tick();
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Alt || e.Key is not (Key.Up or Key.Down) || ViewModel is not { } viewModel)
        {
            return;
        }

        var command = e.Key == Key.Up ? viewModel.MoveUpCommand : viewModel.MoveDownCommand;
        if (command.CanExecute(null))
        {
            command.Execute(null);
            FocusSelected();
        }

        e.Handled = true;
    }

    /// <summary>A row that moved has a new container, so the keyboard follows it there.</summary>
    private void FocusSelected() => Dispatcher.UIThread.Post(
        () =>
        {
            if (InputList.SelectedIndex is >= 0 and var index)
            {
                InputList.ScrollIntoView(index);
                InputList.ContainerFromIndex(index)?.Focus(NavigationMethod.Directional);
            }
        },
        DispatcherPriority.Loaded);

    private void OnHandlePressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: AisInputItemViewModel item } handle && e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed)
        {
            _dragged = item;
            e.Pointer.Capture(handle);
        }
    }

    private void OnHandleMoved(object? sender, PointerEventArgs e)
    {
        if (_dragged is not null && ViewModel is { } viewModel)
        {
            var gap = GapAt(e.GetPosition(InputList).Y);
            var from = viewModel.Items.IndexOf(_dragged);
            // The gaps beside the dragged row leave it where it is.
            ShowDrop(viewModel, gap == from || gap == from + 1 ? -1 : gap);
        }
    }

    private void OnHandleReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragged is { } item && ViewModel is { } viewModel)
        {
            var gap = GapAt(e.GetPosition(InputList).Y);
            var from = viewModel.Items.IndexOf(item);
            EndDrag();
            e.Pointer.Capture(null);
            if (from >= 0 && gap != from && gap != from + 1)
            {
                viewModel.MoveTo(item, gap > from ? gap - 1 : gap);
                viewModel.Selected = item;
                FocusSelected();
            }
        }
    }

    private void OnHandleCaptureLost(object? sender, PointerCaptureLostEventArgs e) => EndDrag();

    private void EndDrag()
    {
        _dragged = null;
        if (ViewModel is { } viewModel)
        {
            ShowDrop(viewModel, -1);
        }
    }

    /// <summary>The gap between rows nearest to a height in the list: 0 above the first row, the row count below the last.</summary>
    private int GapAt(double y)
    {
        var gap = 0;
        foreach (var container in InputList.GetRealizedContainers().OrderBy(InputList.IndexFromContainer))
        {
            if (container.TranslatePoint(new Point(0, container.Bounds.Height / 2), InputList) is { } middle && y > middle.Y)
            {
                gap = InputList.IndexFromContainer(container) + 1;
            }
        }

        return gap;
    }

    private static void ShowDrop(AisInputsViewModel viewModel, int gap)
    {
        for (var i = 0; i < viewModel.Items.Count; i++)
        {
            viewModel.Items[i].IsDropBefore = i == gap;
            viewModel.Items[i].IsDropAfter = i == viewModel.Items.Count - 1 && gap == viewModel.Items.Count;
        }
    }
}
