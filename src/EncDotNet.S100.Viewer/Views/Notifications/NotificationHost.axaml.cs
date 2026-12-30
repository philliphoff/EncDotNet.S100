using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.ViewModels.Notifications;

namespace EncDotNet.S100.Viewer.Views.Notifications;

/// <summary>
/// Overlay control that renders the active notifications produced by
/// <c>INotificationService</c>. Placed in the window's root panel and anchored
/// to a corner; cards stack with the newest closest to the corner. Caps the
/// default visible stack to <see cref="MaxVisibleCards"/> (prioritizing
/// persistent warning/error alerts) with an overflow toggle and one-click
/// Dismiss all, and pauses auto-dismiss timers while a card is hovered or
/// focused.
/// </summary>
internal sealed partial class NotificationHost : UserControl
{
    /// <summary>Maximum number of cards shown at once before collapsing into the overflow pill.</summary>
    internal const int MaxVisibleCards = 3;

    private readonly ItemsControl _itemsHost;
    private readonly TextBlock _announcement;
    private readonly Border _stackHeader;
    private readonly Button _overflowToggleButton;
    private readonly Border _stackHeaderSeparator;
    private readonly Button _dismissAllButton;
    private readonly ObservableCollection<NotificationViewModel> _visibleItems = [];
    private readonly ConditionalWeakTable<Border, CardHoldState> _cardHoldStates = new();

    private IEnumerable? _source;
    private INotifyCollectionChanged? _sourceNotifier;
    private bool _isStackExpanded;

    /// <summary>Initializes the control.</summary>
    public NotificationHost()
    {
        InitializeComponent();

        // The repo's manual AvaloniaXamlLoader.Load pattern does not generate
        // strongly-typed named fields, so resolve the controls by name.
        _itemsHost = this.FindControl<ItemsControl>("ItemsHost")
            ?? throw new InvalidOperationException(
                "NotificationHost.axaml is missing the 'ItemsHost' ItemsControl.");
        _announcement = this.FindControl<TextBlock>("Announcement")
            ?? throw new InvalidOperationException(
                "NotificationHost.axaml is missing the 'Announcement' TextBlock.");
        _stackHeader = this.FindControl<Border>("StackHeader")
            ?? throw new InvalidOperationException(
                "NotificationHost.axaml is missing the 'StackHeader' Border.");
        _overflowToggleButton = this.FindControl<Button>("OverflowToggleButton")
            ?? throw new InvalidOperationException(
                "NotificationHost.axaml is missing the 'OverflowToggleButton' Button.");
        _stackHeaderSeparator = this.FindControl<Border>("StackHeaderSeparator")
            ?? throw new InvalidOperationException(
                "NotificationHost.axaml is missing the 'StackHeaderSeparator' Border.");
        _dismissAllButton = this.FindControl<Button>("DismissAllButton")
            ?? throw new InvalidOperationException(
                "NotificationHost.axaml is missing the 'DismissAllButton' Button.");

        _itemsHost.ItemsSource = _visibleItems;
        _overflowToggleButton.Click += OnOverflowToggleClick;
        _dismissAllButton.Click += OnDismissAllClick;
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    /// <summary>
    /// The notifications to display, typically
    /// <c>INotificationService.Active</c>.
    /// </summary>
    public IEnumerable? ItemsSource
    {
        get => _source;
        set
        {
            if (ReferenceEquals(_source, value))
                return;

            if (_sourceNotifier is not null)
            {
                _sourceNotifier.CollectionChanged -= OnSourceCollectionChanged;
                _sourceNotifier = null;
            }

            _source = value;
            _isStackExpanded = false;

            if (value is INotifyCollectionChanged notifier)
            {
                _sourceNotifier = notifier;
                _sourceNotifier.CollectionChanged += OnSourceCollectionChanged;
            }

            SyncVisibleItems();
        }
    }

    /// <summary>Has a screen reader read <paramref name="text"/>, also when it's the same as the last one.</summary>
    /// <param name="text">What to read.</param>
    public void Announce(string text)
    {
        _announcement.Text = string.Empty;
        _announcement.Text = text;
    }

    private void OnSourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => SyncVisibleItems();

    private void OnOverflowToggleClick(object? sender, RoutedEventArgs e)
    {
        _isStackExpanded = !_isStackExpanded;
        SyncVisibleItems();
    }

    private void OnDismissAllClick(object? sender, RoutedEventArgs e)
    {
        var snapshot = SnapshotSource();
        foreach (var vm in snapshot)
        {
            if (vm.CloseCommand.CanExecute(null))
                vm.CloseCommand.Execute(null);
        }
    }

    private void SyncVisibleItems()
    {
        var all = SnapshotSource();
        if (all.Count <= MaxVisibleCards)
            _isStackExpanded = false;

        var selected = SelectVisibleItems(all, _isStackExpanded);
        ReconcileVisibleItems(selected);

        var hiddenCount = all.Count - selected.Count;
        var showOverflow = hiddenCount > 0 || (_isStackExpanded && all.Count > MaxVisibleCards);
        var showDismissAll = all.Count >= 2;

        if (showOverflow)
        {
            var label = _isStackExpanded
                ? Strings.Notification_ShowLess
                : string.Format(CultureInfo.CurrentCulture, Strings.Notification_OverflowMore, hiddenCount);
            _overflowToggleButton.Content = label;
            AutomationProperties.SetName(_overflowToggleButton, label);
            ToolTip.SetTip(_overflowToggleButton, label);
        }

        _overflowToggleButton.IsVisible = showOverflow;
        _dismissAllButton.IsVisible = showDismissAll;
        _stackHeaderSeparator.IsVisible = showOverflow && showDismissAll;
        _stackHeader.IsVisible = showOverflow || showDismissAll;
    }

    private List<NotificationViewModel> SnapshotSource()
    {
        var result = new List<NotificationViewModel>();
        if (_source is null)
            return result;

        foreach (var item in _source)
        {
            if (item is NotificationViewModel vm)
                result.Add(vm);
        }

        return result;
    }

    /// <summary>
    /// Picks up to <see cref="MaxVisibleCards"/> notifications when collapsed,
    /// keeping persistent warning/error alerts visible first and filling the
    /// remaining slots with the newest notifications while preserving stack order.
    /// </summary>
    internal static List<NotificationViewModel> SelectVisibleItems(
        IReadOnlyList<NotificationViewModel> all,
        bool expanded)
    {
        if (expanded || all.Count <= MaxVisibleCards)
            return [.. all];

        var chosen = new HashSet<int>();

        // Keep persistent warnings/errors visible (newest first if more than cap).
        for (var i = all.Count - 1; i >= 0 && chosen.Count < MaxVisibleCards; i--)
        {
            if (IsHighPriority(all[i]))
                chosen.Add(i);
        }

        // Fill remaining slots with newest notifications.
        for (var i = all.Count - 1; i >= 0 && chosen.Count < MaxVisibleCards; i--)
        {
            chosen.Add(i);
        }

        var result = new List<NotificationViewModel>(chosen.Count);
        for (var i = 0; i < all.Count; i++)
        {
            if (chosen.Contains(i))
                result.Add(all[i]);
        }

        return result;
    }

    private static bool IsHighPriority(NotificationViewModel vm) =>
        vm.IsPersistent && vm.Severity is NotificationSeverity.Warning or NotificationSeverity.Error;

    private void ReconcileVisibleItems(List<NotificationViewModel> target)
    {
        // Fast path: identical sequence avoids disturbing existing visuals/hover state.
        if (_visibleItems.Count == target.Count)
        {
            var same = true;
            for (var i = 0; i < target.Count; i++)
            {
                if (!ReferenceEquals(_visibleItems[i], target[i]))
                {
                    same = false;
                    break;
                }
            }

            if (same)
                return;
        }

        // Remove items no longer visible.
        for (var i = _visibleItems.Count - 1; i >= 0; i--)
        {
            if (!target.Contains(_visibleItems[i]))
                _visibleItems.RemoveAt(i);
        }

        // Insert or move items into target order.
        for (var i = 0; i < target.Count; i++)
        {
            var item = target[i];
            if (i < _visibleItems.Count && ReferenceEquals(_visibleItems[i], item))
                continue;

            var existingIndex = _visibleItems.IndexOf(item);
            if (existingIndex >= 0)
                _visibleItems.Move(existingIndex, i);
            else
                _visibleItems.Insert(i, item);
        }
    }

    private void OnCardPointerEntered(object? sender, PointerEventArgs e)
    {
        if (sender is Border card)
            UpdateCardHold(card, pointerOver: true, focused: null);
    }

    private void OnCardPointerExited(object? sender, PointerEventArgs e)
    {
        if (sender is Border card)
            UpdateCardHold(card, pointerOver: false, focused: null);
    }

    private void OnCardGotFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is Border card)
            UpdateCardHold(card, pointerOver: null, focused: true);
    }

    private void OnCardLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is Border card)
            UpdateCardHold(card, pointerOver: null, focused: false);
    }

    private void OnCardDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Border card && _cardHoldStates.TryGetValue(card, out var state))
        {
            state.PointerOver = false;
            state.Focused = false;
            state.HeldVm?.SetInteractionHold(false);
            state.HeldVm = null;
        }
    }

    private void UpdateCardHold(Border card, bool? pointerOver, bool? focused)
    {
        var state = _cardHoldStates.GetOrCreateValue(card);
        if (pointerOver is { } over)
            state.PointerOver = over;
        if (focused is { } foc)
            state.Focused = foc;

        var held = state.PointerOver || state.Focused;
        var currentVm = card.DataContext as NotificationViewModel;
        if (!ReferenceEquals(state.HeldVm, currentVm))
        {
            state.HeldVm?.SetInteractionHold(false);
            state.HeldVm = currentVm;
        }

        state.HeldVm?.SetInteractionHold(held);
    }

    private sealed class CardHoldState
    {
        public bool PointerOver { get; set; }

        public bool Focused { get; set; }

        public NotificationViewModel? HeldVm { get; set; }
    }
}
