using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Validation;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// The Validation tab in the bottom dock (validation-findings-ux.md), backed by
/// <see cref="ValidationViewModel"/>. Handles the panel's keys, sizes the
/// details pane and puts copied text on the clipboard.
/// </summary>
/// <remarks>
/// The keys apply only while focus is inside the panel (D17): <c>↑</c>/<c>↓</c>
/// move the selection, <c>→</c> opens a group, <c>←</c> closes it or goes from
/// a finding to its group, <c>Enter</c> zooms, <c>Cmd/Ctrl+F</c> focuses the
/// search, <c>Cmd/Ctrl+C</c> copies the selection and <c>Esc</c> clears the
/// selection, then the search. A double-click zooms too; <c>Enter</c>, the
/// row menu's Zoom to and the details pane's button are its keyboard and
/// automation paths.
/// </remarks>
public partial class ValidationView : UserControl
{
    /// <summary>The details pane's width until its splitter is dragged.</summary>
    internal const double DefaultDetailsWidth = 380;

    /// <summary>The narrowest the details pane goes.</summary>
    internal const double MinDetailsWidth = 280;

    /// <summary>The widest the details pane goes, as a share of the panel.</summary>
    internal const double MaxDetailsShare = 0.6;

    private readonly ListBox? _list;
    private readonly Grid? _body;
    private readonly ColumnDefinition? _detailsColumn;
    private ValidationViewModel? _subscribed;
    private double _detailsWidth = DefaultDetailsWidth;

    public ValidationView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnTunnelKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnBubbleKeyDown, RoutingStrategies.Bubble);
        _list = this.FindControl<ListBox>("FindingsList");
        if (_list is not null)
            _list.DoubleTapped += OnListDoubleTapped;
        _body = this.FindControl<Grid>("ValidationBody");
        _detailsColumn = _body?.ColumnDefinitions.Count == 3 ? _body.ColumnDefinitions[2] : null;
        if (_body is not null)
            _body.SizeChanged += (_, _) => UpdateDetailsColumn();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private MainViewModel? Main => TopLevel.GetTopLevel(this)?.DataContext as MainViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Subscribe(TopLevel.GetTopLevel(this) is not null ? DataContext as ValidationViewModel : null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Subscribe(DataContext as ValidationViewModel);
        if (Main?.Layout.ValidationDetailsWidth is { } width)
            _detailsWidth = width;
        UpdateDetailsColumn();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Subscribe(null);
        base.OnDetachedFromVisualTree(e);
    }

    private void Subscribe(ValidationViewModel? viewModel)
    {
        if (ReferenceEquals(_subscribed, viewModel))
            return;
        if (_subscribed is not null)
        {
            _subscribed.CopyRequested -= OnCopyRequested;
            _subscribed.PropertyChanged -= OnViewModelPropertyChanged;
        }
        _subscribed = viewModel;
        if (_subscribed is not null)
        {
            _subscribed.CopyRequested += OnCopyRequested;
            _subscribed.PropertyChanged += OnViewModelPropertyChanged;
        }
        UpdateDetailsColumn();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ValidationViewModel.HasSelectedRow))
            UpdateDetailsColumn();
    }

    /// <summary>Sizes the details column as Logs does (D13).</summary>
    private void UpdateDetailsColumn()
    {
        if (_detailsColumn is null || _body is null)
            return;
        if (_subscribed is not { HasSelectedRow: true })
        {
            _detailsColumn.MinWidth = 0;
            _detailsColumn.MaxWidth = double.PositiveInfinity;
            _detailsColumn.Width = new GridLength(0);
            return;
        }
        var max = _body.Bounds.Width > 0
            ? Math.Max(MinDetailsWidth, _body.Bounds.Width * MaxDetailsShare)
            : double.PositiveInfinity;
        _detailsColumn.MinWidth = MinDetailsWidth;
        _detailsColumn.MaxWidth = max;
        _detailsColumn.Width = new GridLength(Math.Clamp(_detailsWidth, MinDetailsWidth, max));
    }

    private void OnDetailsSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        if (_detailsColumn is null || _detailsColumn.ActualWidth <= 0)
            return;
        _detailsWidth = _detailsColumn.ActualWidth;
        if (Main is { } main)
            main.Layout.ValidationDetailsWidth = _detailsWidth;
    }

    private void OnListDoubleTapped(object? sender, TappedEventArgs e)
    {
        // Pointer shortcut for Zoom to; Enter is the keyboard path (D10).
        if (IsIn<Button>(e.Source as Visual))
            return;
        if (_subscribed?.ZoomSelectedCommand is { } zoom && zoom.CanExecute(null))
            zoom.Execute(null);
    }

    private void OnTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || _subscribed is not { } viewModel)
            return;
        var source = e.Source as Visual;
        if (e.Key == Key.F && e.KeyModifiers == CommandModifiers())
        {
            if (this.FindControl<TextBox>("SearchBox") is { } search)
            {
                search.Focus(NavigationMethod.Tab);
                search.SelectAll();
                e.Handled = true;
            }
            return;
        }
        if (e.KeyModifiers != KeyModifiers.None)
            return;
        var inText = IsIn<TextBox>(source);
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = viewModel.ClearSelectionOrSearch();
                break;
            case Key.Up or Key.Down:
                if (viewModel.MoveSelection(e.Key == Key.Up ? -1 : 1))
                    ScrollToSelection();
                e.Handled = true;
                break;
            case Key.Right when !inText:
                e.Handled = viewModel.ExpandSelected();
                break;
            case Key.Left when !inText:
                if (viewModel.CollapseSelected())
                {
                    ScrollToSelection();
                    e.Handled = true;
                }
                break;
            case Key.Enter when !inText && !IsIn<Button>(source):
                if (viewModel.ZoomSelectedCommand.CanExecute(null))
                {
                    viewModel.ZoomSelectedCommand.Execute(null);
                    e.Handled = true;
                }
                break;
        }
    }

    private void ScrollToSelection()
    {
        if (_subscribed?.SelectedRow is { } row && _list is not null)
            _list.ScrollIntoView(row);
    }

    private void OnBubbleKeyDown(object? sender, KeyEventArgs e)
    {
        // Text boxes copy their own selection and mark the key handled first.
        if (e.Handled || _subscribed is not { HasSelectedRow: true } viewModel)
            return;
        var copy = this.GetPlatformSettings()?.HotkeyConfiguration.Copy;
        var isCopy = copy is not null
            ? copy.Any(g => g.Matches(e))
            : e.Key == Key.C && e.KeyModifiers == CommandModifiers();
        if (!isCopy)
            return;
        viewModel.CopySelectedCommand.Execute(null);
        e.Handled = true;
    }

    private KeyModifiers CommandModifiers() =>
        this.GetPlatformSettings()?.HotkeyConfiguration.CommandModifiers
        ?? (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);

    private static bool IsIn<T>(Visual? visual)
        where T : Visual
    {
        for (; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is T)
                return true;
        }
        return false;
    }

    private void OnCopyRequested(object? sender, string text)
    {
        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                _ = clipboard.SetTextAsync(text);
        }
        catch
        {
            // Best-effort; clipboard access can fail on some Linux WMs.
        }
    }
}
