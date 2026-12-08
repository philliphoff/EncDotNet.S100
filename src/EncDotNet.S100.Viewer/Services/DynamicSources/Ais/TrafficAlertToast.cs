using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.ViewModels.Notifications;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>What the close approach notification can do besides acknowledge and mute.</summary>
/// <param name="ShowOnChart">Selects a vessel and centres the map on it.</param>
/// <param name="OpenVessels">Opens the Vessels panel.</param>
/// <param name="IsOwnShipSimulated">Whether own ship's position is simulated.</param>
internal sealed record TrafficAlertToastActions(
    Action<uint> ShowOnChart,
    Action OpenVessels,
    Func<bool> IsOwnShipSimulated);

/// <summary>
/// The one notification for every new close approach alert, updated in place.
/// It stays while any alert is new. Closing it isn't acknowledging: it comes
/// back only when another alert becomes new. Each alert that becomes new is
/// announced to a screen reader once; updates aren't.
/// </summary>
internal sealed class TrafficAlertToast : IDisposable
{
    /// <summary>How many vessels it lists, and the most it acknowledges at once: all must have been seen.</summary>
    internal const int MaxRows = 3;

    private readonly ITrafficAlertService _alerts;
    private readonly INotificationService _notifications;
    private readonly TimeProvider _time;
    private readonly TrafficAlertToastActions _actions;
    private HashSet<(uint Mmsi, DateTimeOffset Since)> _known = [];
    private INotificationHandle? _card;
    private uint[] _cardVessels = [];
    private bool _cardHasMore;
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
        TrafficAlert[] added = [.. current.Where(a => !_known.Contains((a.Mmsi, a.Since)))];
        _known = [.. current.Select(a => (a.Mmsi, a.Since))];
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
            WithSimulated(current is [var only] ? TrafficAlertText.Detail(only, now) : Strings.TrafficAlert_SoonestFirst));

        var list = current.Length == 1 ? null : new TrafficAlertListViewModel(
            [.. current.Take(MaxRows).Select(a => new TrafficAlertRow(a.Name, TrafficAlertText.Distance(a), TrafficAlertText.Time(a, now)))],
            current.Length > MaxRows ? TrafficAlertText.Format(Strings.TrafficAlert_MoreFormat, current.Length - MaxRows) : null);
        if (list?.MoreText != _cardList?.MoreText || !(list?.Rows ?? []).SequenceEqual(_cardList?.Rows ?? []))
        {
            _cardList = list;
            card.SetCustomContent(list);
        }

        // New buttons lose the focus and an open Mute menu, so they change only when they do something else.
        var hasMore = current.Length > MaxRows;
        uint[] vessels = hasMore ? [] : [.. current.Select(a => a.Mmsi).Order()];
        if (hasMore == _cardHasMore && vessels.AsSpan().SequenceEqual(_cardVessels))
            return;
        _cardHasMore = hasMore;
        _cardVessels = vessels;
        card.SetActions(Buttons(current, vessels));
    }

    private NotificationActionDescriptor[] Buttons(TrafficAlert[] current, uint[] vessels)
    {
        if (current is [var only])
        {
            return
            [
                new(Strings.TrafficAlert_Mute, static () => { }, Menu: MuteMenu(only)),
                new(Strings.TrafficAlert_ShowOnChart, () => _actions.ShowOnChart(only.Mmsi), DismissOnInvoke: false),
                new(Strings.TrafficAlert_Acknowledge, () => _alerts.Acknowledge(only.Mmsi), IsPrimary: true, DismissOnInvoke: false),
            ];
        }

        var openVessels = new NotificationActionDescriptor(
            Strings.TrafficAlert_OpenVessels, _actions.OpenVessels, IsPrimary: current.Length > MaxRows);
        if (current.Length > MaxRows)
            return [openVessels];
        return
        [
            openVessels,
            new(
                TrafficAlertText.Format(Strings.TrafficAlert_AcknowledgeAllFormat, vessels.Length),
                () => AcknowledgeEach(vessels),
                IsPrimary: true,
                DismissOnInvoke: false),
        ];
    }

    // Only those the notification listed: one that became new since stays new.
    private void AcknowledgeEach(uint[] vessels)
    {
        foreach (var mmsi in vessels)
            _alerts.Acknowledge(mmsi);
    }

    private NotificationActionMenu MuteMenu(TrafficAlert alert)
    {
        NotificationActionMenuItem For(string label, TimeSpan duration) => new(label, () => _alerts.Mute(alert.Mmsi, duration));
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
        return WithSimulated(added is [var only]
            ? $"{TrafficAlertText.Title(only)}. {TrafficAlertText.Detail(only, now)}"
            : TrafficAlertText.Format(
                Strings.TrafficAlert_AnnounceSeveralFormat,
                added.Length,
                added[0].Name,
                TrafficAlertText.Distance(added[0]),
                TrafficAlertText.Time(added[0], now)));
    }

    private string WithSimulated(string text) =>
        _actions.IsOwnShipSimulated() ? $"{text} {Strings.TrafficAlert_OwnShipSimulated}" : text;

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
        _cardVessels = [];
        _cardHasMore = false;
        _cardList = null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _alerts.Changed -= OnChanged;
        Close();
    }
}
