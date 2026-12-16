using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.ViewModels.Notifications;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>What the close approach notification can do besides acknowledge and mute.</summary>
/// <param name="ShowOnChart">Selects an alert's vessel or pair and centres the map on it.</param>
/// <param name="OpenVessels">Opens the Vessels panel.</param>
/// <param name="OpenWatch">Opens the Watch panel's Encounters tab.</param>
/// <param name="IsOwnShipSimulated">Whether own ship's position is simulated.</param>
internal sealed record TrafficAlertToastActions(
    Action<TrafficAlert> ShowOnChart,
    Action OpenVessels,
    Action OpenWatch,
    Func<bool> IsOwnShipSimulated);

/// <summary>
/// The one notification for every new close approach alert, updated in place.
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
        TrafficAlert[] current = [.. _alerts.Alerts.Where(a => a.Response == TrafficAlertResponse.New)];
        TrafficAlert[] added = [.. current.Where(a => !_known.Contains((a.Subject, a.Since)))];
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

    private void Fill(INotificationHandle card, TrafficAlert[] current)
    {
        var now = _time.GetUtcNow();
        card.Update(
            Title(current),
            WithSimulated(current is [var only] ? TrafficAlertText.Detail(only, now) : Strings.TrafficAlert_SoonestFirst, current));

        var list = current.Length == 1 ? null : new TrafficAlertListViewModel(
            [.. current.Take(MaxRows).Select(a => new TrafficAlertRow(a.Name, TrafficAlertText.Distance(a), TrafficAlertText.Time(a, now)))],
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
            current.Any(a => a.Watch is null),
            current.Any(a => a.Watch is not null));
        if (buttons.IsSameAs(_cardButtons))
            return;
        _cardButtons = buttons;
        card.SetActions(Buttons(current, buttons));
    }

    private static string MoreFormat(TrafficAlert[] current) =>
        current.All(a => a.Watch is null) ? Strings.TrafficAlert_MoreFormat
        : current.All(a => a.Watch is not null) ? Strings.TrafficAlert_MoreInWatchFormat
        : Strings.TrafficAlert_MoreInBothFormat;

    private NotificationActionDescriptor[] Buttons(TrafficAlert[] current, CardButtons buttons)
    {
        if (current is [var only])
        {
            return
            [
                new(Strings.TrafficAlert_Mute, static () => { }, Menu: MuteMenu(only)),
                new(Strings.TrafficAlert_ShowOnChart, () => _actions.ShowOnChart(only), DismissOnInvoke: false),
                new(Strings.TrafficAlert_Acknowledge, () => _alerts.Acknowledge(only.Subject), IsPrimary: true, DismissOnInvoke: false),
            ];
        }

        // The one for own ship is the primary one when both panels have more.
        var open = new List<NotificationActionDescriptor>();
        if (buttons.HasWatch)
            open.Add(new(Strings.TrafficAlert_OpenWatch, _actions.OpenWatch, IsPrimary: buttons is { HasMore: true, HasOwnShip: false }));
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

    // Only those the notification listed: one that became new since stays new.
    private void AcknowledgeEach(TrafficAlertSubject[] subjects)
    {
        foreach (var subject in subjects)
            _alerts.Acknowledge(subject);
    }

    private NotificationActionMenu MuteMenu(TrafficAlert alert)
    {
        NotificationActionMenuItem For(string label, TimeSpan duration) => new(label, () => _alerts.Mute(alert.Subject, duration));
        return new(
            TrafficAlertText.Format(Strings.TrafficAlert_MuteHeaderFormat, alert.Name),
            [
                For(Strings.TrafficAlert_Mute30Minutes, TimeSpan.FromMinutes(30)),
                For(Strings.TrafficAlert_Mute1Hour, TimeSpan.FromHours(1)),
                For(Strings.TrafficAlert_Mute2Hours, TimeSpan.FromHours(2)),
            ]);
    }

    private static string Title(TrafficAlert[] alerts) => alerts is [var only]
        ? TrafficAlertText.Title(only)
        : TrafficAlertText.Format(Strings.TrafficAlert_SeveralTitleFormat, alerts.Length);

    private string Announcement(TrafficAlert[] added)
    {
        var now = _time.GetUtcNow();
        return WithSimulated(
            added is [var only]
                ? $"{TrafficAlertText.Title(only, isSpoken: true)}. {TrafficAlertText.Detail(only, now)}"
                : TrafficAlertText.Format(
                    Strings.TrafficAlert_AnnounceSeveralFormat,
                    added.Length,
                    TrafficAlertText.SpokenName(added[0]),
                    TrafficAlertText.Distance(added[0]),
                    TrafficAlertText.Time(added[0], now)),
            added);
    }

    // An alert between two other vessels doesn't depend on own ship.
    private string WithSimulated(string text, TrafficAlert[] alerts) =>
        alerts.Any(a => a.Watch is null) && _actions.IsOwnShipSimulated() ? $"{text} {Strings.TrafficAlert_OwnShipSimulated}" : text;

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

    /// <summary>What the card's buttons do, whatever order the alerts are in.</summary>
    private sealed record CardButtons(TrafficAlertSubject[] Subjects, bool HasMore, bool HasOwnShip, bool HasWatch)
    {
        public bool IsSameAs(CardButtons? other) =>
            other is not null
            && (HasMore, HasOwnShip, HasWatch) == (other.HasMore, other.HasOwnShip, other.HasWatch)
            && Subjects.ToHashSet().SetEquals(other.Subjects);
    }
}
