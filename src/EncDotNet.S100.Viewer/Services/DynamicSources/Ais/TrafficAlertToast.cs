using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.ViewModels.Notifications;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>What the traffic alert notification can do besides acknowledge and mute.</summary>
/// <param name="ShowOnChart">Selects an alert's vessel or pair and centres the map on it.</param>
/// <param name="ShowAnchorOnChart">Selects an anchor alert's vessel and centres the map on it.</param>
/// <param name="OpenVessels">Opens the Vessels panel.</param>
/// <param name="OpenWatch">Opens the Watch panel's Encounters tab.</param>
/// <param name="OpenAnchored">Opens the Watch panel's Anchored tab.</param>
/// <param name="IsOwnShipSimulated">Whether own ship's position is simulated.</param>
/// <param name="ShowComplianceOnChart">Optional: selects a compliance alert's violation, highlights its zone, and centres the map on it.</param>
/// <param name="OpenCompliance">Optional: opens the Watch panel's Compliance tab.</param>
internal sealed record TrafficAlertToastActions(
    Action<TrafficAlert> ShowOnChart,
    Action<AnchorAlert> ShowAnchorOnChart,
    Action OpenVessels,
    Action OpenWatch,
    Action OpenAnchored,
    Func<bool> IsOwnShipSimulated,
    Action<ComplianceAlert>? ShowComplianceOnChart = null,
    Action? OpenCompliance = null);

/// <summary>
/// The one notification for every new close approach and anchor alert, close
/// approaches first, updated in place.
/// It stays while any alert is new. Closing it isn't acknowledging: it comes
/// back only when another alert becomes new. Each alert that becomes new is
/// announced to a screen reader once; updates aren't.
/// </summary>
internal sealed class TrafficAlertToast : IDisposable
{
    /// <summary>How many alerts it lists, and the most it acknowledges at once: all must have been seen.</summary>
    internal const int MaxRows = 3;

    private readonly ITrafficAlertService _alerts;
    private readonly INotificationService _notifications;
    private readonly TimeProvider _time;
    private readonly TrafficAlertToastActions _actions;
    private HashSet<(TrafficAlertSubject Subject, DateTimeOffset Since)> _known = [];
    private INotificationHandle? _card;
    private CardButtons? _cardButtons;
    private TrafficAlertListViewModel? _cardList;

    /// <summary>Creates the notification, shown at once when an alert is already new.</summary>
    /// <param name="alerts">The alerts.</param>
    /// <param name="notifications">Shows the notification.</param>
    /// <param name="time">The clock.</param>
    /// <param name="actions">What its buttons do.</param>
    public TrafficAlertToast(
        ITrafficAlertService alerts,
        INotificationService notifications,
        TimeProvider time,
        TrafficAlertToastActions actions)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(notifications);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(actions);
        _alerts = alerts;
        _notifications = notifications;
        _time = time;
        _actions = actions;
        _alerts.Changed += OnChanged;
        Update();
    }

    private void OnChanged(object? sender, EventArgs e) => Update();

    private void Update()
    {
        Item[] current =
        [
            .. _alerts.Alerts.Where(a => a.Response == TrafficAlertResponse.New).Select(a => new Item(a, null, null)),
            .. _alerts.AnchorAlerts.Where(a => a.Response == TrafficAlertResponse.New).Select(a => new Item(null, a, null)),
            .. _alerts.ComplianceAlerts.Where(a => a.Response == TrafficAlertResponse.New).Select(a => new Item(null, null, a)),
        ];
        Item[] added = [.. current.Where(a => !_known.Contains((a.Subject, a.Since)))];
        _known = [.. current.Select(a => (a.Subject, a.Since))];
        if (current.Length == 0)
        {
            Close();
            return;
        }

        if (_card is null)
        {
            if (added.Length == 0)
                return; // The user closed it.
            _card = _notifications.Create(Title(current)).WithSeverity(NotificationSeverity.Warning).Persistent().Show();
            _card.Dismissed += OnDismissed;
        }

        Fill(_card, current);
        if (added.Length > 0)
            _notifications.Announce(Announcement(added));
    }

    private void Fill(INotificationHandle card, Item[] current)
    {
        var now = _time.GetUtcNow();
        card.Update(
            Title(current),
            WithSimulated(current is [var only] ? only.Detail(now) : OrderText(current), current));

        var list = current.Length == 1 ? null : new TrafficAlertListViewModel(
            [.. current.Take(MaxRows).Select(a => a.ToRow(now))],
            current.Length > MaxRows ? TrafficAlertText.Format(MoreFormat(current), current.Length - MaxRows) : null);
        if (list?.MoreText != _cardList?.MoreText || !(list?.Rows ?? []).SequenceEqual(_cardList?.Rows ?? []))
        {
            _cardList = list;
            card.SetCustomContent(list);
        }

        // New buttons lose the focus and an open Mute menu, so they change only when they do something else.
        var hasMore = current.Length > MaxRows;
        var buttons = new CardButtons(
            hasMore ? [] : [.. current.Select(a => a.Subject)],
            hasMore,
            current.Any(a => a.IsOwnShip),
            current.Any(a => a.Close?.Watch is not null),
            current.Any(a => a.Anchor is not null),
            current.Any(a => a.Compliance is not null));
        if (buttons.IsSameAs(_cardButtons))
            return;
        _cardButtons = buttons;
        card.SetActions(Buttons(current, buttons));
    }

    private static string OrderText(Item[] current) =>
        current.All(a => a.Close is not null) ? Strings.TrafficAlert_SoonestFirst
        : current.All(a => a.Anchor is not null) ? Strings.AnchorAlert_DraggingFirst
        : current.All(a => a.Compliance is not null) ? Strings.ComplianceAlert_SeverityFirst
        : Strings.AnchorAlert_CloseApproachesFirst;

    private static string MoreFormat(Item[] current) =>
        current.All(a => a.IsOwnShip) ? Strings.TrafficAlert_MoreFormat
        : current.All(a => !a.IsOwnShip) ? Strings.TrafficAlert_MoreInWatchFormat
        : Strings.TrafficAlert_MoreInBothFormat;

    private NotificationActionDescriptor[] Buttons(Item[] current, CardButtons buttons)
    {
        if (current is [var only])
        {
            // A dragging anchor or a blocked fairway can't be put off, only acknowledged.
            return
            [
                .. only.Close is { } close
                    ? [new NotificationActionDescriptor(Strings.TrafficAlert_Mute, static () => { }, Menu: MuteMenu(close.Subject, close.Name))]
                    : only.Compliance is { } compliance
                        ? [new NotificationActionDescriptor(Strings.TrafficAlert_Mute, static () => { }, Menu: MuteMenu(compliance.Subject, compliance.Name))]
                        : Array.Empty<NotificationActionDescriptor>(),
                new(Strings.TrafficAlert_ShowOnChart, () => Show(only), DismissOnInvoke: false),
                new(Strings.TrafficAlert_Acknowledge, () => _alerts.Acknowledge(only.Subject), IsPrimary: true, DismissOnInvoke: false),
            ];
        }

        // The one for own ship is the primary one when both panels have more.
        var open = new List<NotificationActionDescriptor>();
        if (buttons.HasWatch)
        {
            var openWatch = buttons.HasEncounter ? _actions.OpenWatch
                : buttons.HasAnchor ? _actions.OpenAnchored
                : (_actions.OpenCompliance ?? _actions.OpenWatch);
            open.Add(new(Strings.TrafficAlert_OpenWatch, openWatch, IsPrimary: buttons is { HasMore: true, HasOwnShip: false }));
        }
        if (buttons.HasOwnShip)
            open.Add(new(Strings.TrafficAlert_OpenVessels, _actions.OpenVessels, IsPrimary: buttons.HasMore));
        if (buttons.HasMore)
            return [.. open];
        return
        [
            .. open,
            new(
                TrafficAlertText.Format(Strings.TrafficAlert_AcknowledgeAllFormat, buttons.Subjects.Length),
                () => AcknowledgeEach(buttons.Subjects),
                IsPrimary: true,
                DismissOnInvoke: false),
        ];
    }

    private void Show(Item item)
    {
        if (item.Close is { } close)
            _actions.ShowOnChart(close);
        else if (item.Anchor is { } anchor)
            _actions.ShowAnchorOnChart(anchor);
        else if (item.Compliance is { } compliance)
            _actions.ShowComplianceOnChart?.Invoke(compliance);
    }

    // Only those the notification listed: one that became new since stays new.
    private void AcknowledgeEach(TrafficAlertSubject[] subjects)
    {
        foreach (var subject in subjects)
            _alerts.Acknowledge(subject);
    }

    private NotificationActionMenu MuteMenu(TrafficAlertSubject subject, string name)
    {
        NotificationActionMenuItem For(string label, TimeSpan duration) => new(label, () => _alerts.Mute(subject, duration));
        return new(
            TrafficAlertText.Format(Strings.TrafficAlert_MuteHeaderFormat, name),
            [
                For(Strings.TrafficAlert_Mute30Minutes, TimeSpan.FromMinutes(30)),
                For(Strings.TrafficAlert_Mute1Hour, TimeSpan.FromHours(1)),
                For(Strings.TrafficAlert_Mute2Hours, TimeSpan.FromHours(2)),
            ]);
    }

    private static string Title(Item[] alerts) => alerts is [var only]
        ? only.Title(isSpoken: false)
        : TrafficAlertText.Format(
            alerts.All(a => a.Close is not null) ? Strings.TrafficAlert_SeveralTitleFormat
            : alerts.All(a => a.Anchor is not null) ? Strings.AnchorAlert_SeveralTitleFormat
            : alerts.All(a => a.Compliance is not null) ? Strings.ComplianceAlert_SeveralTitleFormat
            : Strings.AnchorAlert_MixedTitleFormat,
            alerts.Length);

    private string Announcement(Item[] added)
    {
        var now = _time.GetUtcNow();
        return WithSimulated(
            added is [var only] ? only.Announcement(now)
                : added.All(a => a.Close is not null) && added[0].Close is { } soonest ? TrafficAlertText.Format(
                    Strings.TrafficAlert_AnnounceSeveralFormat,
                    added.Length,
                    TrafficAlertText.SpokenName(soonest),
                    TrafficAlertText.Distance(soonest),
                    TrafficAlertText.Time(soonest, now))
                : TrafficAlertText.Format(Strings.AnchorAlert_AnnounceSeveralFormat, added.Length, added[0].Announcement(now)),
            added);
    }

    // An alert between two other vessels doesn't depend on own ship.
    private string WithSimulated(string text, Item[] alerts) =>
        alerts.Any(a => a.IsOwnShip) && _actions.IsOwnShipSimulated() ? $"{text} {Strings.TrafficAlert_OwnShipSimulated}" : text;

    private void OnDismissed(object? sender, EventArgs e) => Forget();

    private void Close()
    {
        var card = _card;
        Forget();
        card?.Dismiss();
    }

    private void Forget()
    {
        if (_card is not null)
            _card.Dismissed -= OnDismissed;
        _card = null;
        _cardButtons = null;
        _cardList = null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _alerts.Changed -= OnChanged;
        Close();
    }

    /// <summary>A close approach, anchor, or chart compliance alert.</summary>
    private sealed record Item(TrafficAlert? Close, AnchorAlert? Anchor, ComplianceAlert? Compliance)
    {
        public TrafficAlertSubject Subject => Close?.Subject ?? Anchor?.Subject ?? Compliance?.Subject ?? default;

        public DateTimeOffset Since => Close?.Since ?? Anchor?.Since ?? Compliance?.Since ?? default;

        public bool IsOwnShip => Close is { Watch: null };

        public string Title(bool isSpoken) =>
            Close is not null ? TrafficAlertText.Title(Close, isSpoken)
            : Anchor is not null ? WatchAnchorText.Title(Anchor)
            : Compliance is not null ? WatchComplianceText.Title(Compliance)
            : string.Empty;

        public string Detail(DateTimeOffset now) =>
            Close is not null ? TrafficAlertText.Detail(Close, now)
            : Anchor is not null ? WatchAnchorText.Detail(Anchor, now)
            : Compliance is not null ? WatchComplianceText.Detail(Compliance, now)
            : string.Empty;

        public string Announcement(DateTimeOffset now) => $"{Title(isSpoken: true)}. {Detail(now)}";

        public TrafficAlertRow ToRow(DateTimeOffset now) =>
            Close is not null ? new(Close.Name, TrafficAlertText.Distance(Close), TrafficAlertText.Time(Close, now))
            : Anchor is not null ? new(
                Anchor.Name,
                Anchor.Kind == AnchorAlertKind.Dragging ? Strings.Watch_Anchor_Dragging : Strings.Watch_Anchor_InFairway,
                WatchAnchorText.Duration(now - Anchor.Since))
            : Compliance is not null ? new(
                Compliance.Name,
                WatchComplianceText.Metric(Compliance.Violation),
                WatchAnchorText.Duration(now - Compliance.Violation.EnteredAt))
            : new(string.Empty, string.Empty, string.Empty);
    }

    /// <summary>What the card's buttons do, whatever order the alerts are in.</summary>
    private sealed record CardButtons(
        TrafficAlertSubject[] Subjects, bool HasMore, bool HasOwnShip, bool HasEncounter, bool HasAnchor, bool HasCompliance)
    {
        public bool HasWatch => HasEncounter || HasAnchor || HasCompliance;

        public bool IsSameAs(CardButtons? other) =>
            other is not null
            && (HasMore, HasOwnShip, HasEncounter, HasAnchor, HasCompliance)
                == (other.HasMore, other.HasOwnShip, other.HasEncounter, other.HasAnchor, other.HasCompliance)
            && Subjects.ToHashSet().SetEquals(other.Subjects);
    }
}
