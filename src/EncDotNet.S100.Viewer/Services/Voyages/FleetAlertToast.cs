using System.Globalization;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.ViewModels.Notifications;

namespace EncDotNet.S100.Viewer.Services.Voyages;

/// <summary>What the coalesced fleet alert notification can do besides acknowledge and mute (#2223).</summary>
/// <param name="ShowOnChart">Selects the alert's vessel and centres the map on its position.</param>
/// <param name="ReviewFindings">Opens the Findings list for the vessel's remaining voyage.</param>
/// <param name="OpenVessels">Opens the Vessels panel.</param>
internal sealed record FleetAlertToastActions(
    Action<FleetAlert> ShowOnChart,
    Action<FleetAlert> ReviewFindings,
    Action OpenVessels);

/// <summary>
/// The single persistent notification for all unacknowledged (<see cref="FleetAlertState.New"/>)
/// proactive fleet and voyage alerts (#2223), updated in place, worst severity first.
/// Closing the card does not acknowledge the alerts; it reappears only when another
/// alert becomes new or escalates. Each new or escalated alert is announced to screen
/// readers once.
/// </summary>
internal sealed class FleetAlertToast : IDisposable
{
    /// <summary>Maximum rows listed in the coalesced card, and maximum acknowledged at once from the toast.</summary>
    internal const int MaxRows = 3;

    private readonly IFleetAlertService _alerts;
    private readonly INotificationService _notifications;
    private readonly FleetAlertToastActions _actions;
    private HashSet<(string AlertId, DateTimeOffset RaisedAt, FleetAlertSeverity Severity)> _known = [];
    private INotificationHandle? _card;
    private CardButtons? _cardButtons;
    private FleetAlertListViewModel? _cardList;

    /// <summary>Creates the fleet alert toast, showing immediately if any alerts are already new.</summary>
    /// <param name="alerts">The fleet alert service.</param>
    /// <param name="notifications">The notification service.</param>
    /// <param name="actions">Callbacks for chart navigation, reviewing findings, and opening Vessels.</param>
    public FleetAlertToast(
        IFleetAlertService alerts,
        INotificationService notifications,
        FleetAlertToastActions actions)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(notifications);
        ArgumentNullException.ThrowIfNull(actions);
        _alerts = alerts;
        _notifications = notifications;
        _actions = actions;
        _alerts.Changed += OnChanged;
        Update();
    }

    private void OnChanged(object? sender, FleetAlertSnapshot snapshot) => Update();

    private void Update()
    {
        FleetAlert[] current = [.. _alerts.Current.Alerts.Where(a => a.State == FleetAlertState.New)];
        FleetAlert[] added = [.. current.Where(a => !_known.Contains((a.AlertId, a.RaisedAt, a.Severity)))];
        _known = [.. current.Select(a => (a.AlertId, a.RaisedAt, a.Severity))];

        if (current.Length == 0)
        {
            Close();
            return;
        }

        if (_card is null)
        {
            if (added.Length == 0)
                return; // The user closed it without acknowledging.
            _card = _notifications.Create(Title(current))
                .WithSeverity(SeverityOf(current))
                .WithWholeMessage()
                .Persistent()
                .Show();
            _card.Dismissed += OnDismissed;
        }

        Fill(_card, current);
        if (added.Length > 0)
            _notifications.Announce(Announcement(added));
    }

    private void Fill(INotificationHandle card, FleetAlert[] current)
    {
        card.Update(
            Title(current),
            current is [var only] ? FleetAlertText.Summary(only) : Strings.FleetAlert_WorstFirst,
            SeverityOf(current));

        var list = current.Length == 1
            ? null
            : new FleetAlertListViewModel(
                [.. current.Take(MaxRows).Select(ToRow)],
                current.Length > MaxRows
                    ? Format(Strings.FleetAlert_MoreFormat, current.Length - MaxRows)
                    : null);
        if (list?.MoreText != _cardList?.MoreText || !(list?.Rows ?? []).SequenceEqual(_cardList?.Rows ?? []))
        {
            _cardList = list;
            card.SetCustomContent(list);
        }

        // Preserve buttons while their actions are unchanged so focus and an open Mute menu stay intact.
        var hasMore = current.Length > MaxRows;
        var buttons = current is [var single]
            ? new CardButtons(
                [single.AlertId],
                HasMore: false,
                HasPosition: single.Position is not null,
                IsVoyageRisk: IsVoyageRisk(single.Kind))
            : new CardButtons(
                hasMore ? [] : [.. current.Select(a => a.AlertId)],
                HasMore: hasMore,
                HasPosition: false,
                IsVoyageRisk: false);
        if (buttons.IsSameAs(_cardButtons))
            return;
        _cardButtons = buttons;
        card.SetActions(Buttons(current, buttons));
    }

    private NotificationActionDescriptor[] Buttons(FleetAlert[] current, CardButtons buttons)
    {
        if (current is [var only])
        {
            if (buttons.HasPosition && buttons.IsVoyageRisk)
            {
                // Fold secondary actions into one menu so the card stays on a single action row.
                return
                [
                    new(Strings.Notification_MoreActions, static () => { }, Menu: MoreMenu(only)),
                    new(Strings.Voyage_ReviewFindings, () => _actions.ReviewFindings(only), DismissOnInvoke: false),
                    new(Strings.TrafficAlert_Acknowledge, () => _alerts.Acknowledge(only.AlertId), IsPrimary: true, DismissOnInvoke: false),
                ];
            }

            var actions = new List<NotificationActionDescriptor>(3)
            {
                new(Strings.TrafficAlert_Mute, static () => { }, Menu: MuteMenu(only)),
            };
            if (buttons.HasPosition)
                actions.Add(new(Strings.TrafficAlert_ShowOnChart, () => _actions.ShowOnChart(only), DismissOnInvoke: false));
            if (buttons.IsVoyageRisk)
                actions.Add(new(Strings.Voyage_ReviewFindings, () => _actions.ReviewFindings(only), DismissOnInvoke: false));
            actions.Add(new(Strings.TrafficAlert_Acknowledge, () => _alerts.Acknowledge(only.AlertId), IsPrimary: true, DismissOnInvoke: false));
            return [.. actions];
        }

        if (buttons.HasMore)
            return [new(Strings.TrafficAlert_OpenVessels, _actions.OpenVessels, IsPrimary: true)];

        return
        [
            new(Strings.TrafficAlert_OpenVessels, _actions.OpenVessels),
            new(
                Format(Strings.TrafficAlert_AcknowledgeAllFormat, buttons.AlertIds.Length),
                () => AcknowledgeEach(buttons.AlertIds),
                IsPrimary: true,
                DismissOnInvoke: false),
        ];
    }

    // Only acknowledge the alerts shown on the card.
    private void AcknowledgeEach(string[] alertIds)
    {
        foreach (var id in alertIds)
            _alerts.Acknowledge(id);
    }

    private NotificationActionMenu MuteMenu(FleetAlert alert)
    {
        NotificationActionMenuItem For(string label, TimeSpan duration) =>
            new(label, () => _alerts.Mute(alert.AlertId, duration));
        return new(
            Format(Strings.TrafficAlert_MuteHeaderFormat, FleetAlertText.VesselLabel(alert)),
            [
                For(Strings.TrafficAlert_Mute30Minutes, TimeSpan.FromMinutes(30)),
                For(Strings.TrafficAlert_Mute1Hour, TimeSpan.FromHours(1)),
                For(Strings.TrafficAlert_Mute2Hours, TimeSpan.FromHours(2)),
            ]);
    }

    private NotificationActionMenu MoreMenu(FleetAlert alert)
    {
        NotificationActionMenuItem ForMute(string label, TimeSpan duration) =>
            new(label, () => _alerts.Mute(alert.AlertId, duration));
        return new(
            FleetAlertText.VesselLabel(alert),
            [
                new(Strings.TrafficAlert_ShowOnChart, () => _actions.ShowOnChart(alert)),
                ForMute(Strings.TrafficAlert_Mute30Minutes, TimeSpan.FromMinutes(30)),
                ForMute(Strings.TrafficAlert_Mute1Hour, TimeSpan.FromHours(1)),
                ForMute(Strings.TrafficAlert_Mute2Hours, TimeSpan.FromHours(2)),
            ]);
    }

    private static NotificationSeverity SeverityOf(FleetAlert[] current) =>
        current.Max(a => a.Severity) switch
        {
            FleetAlertSeverity.Critical => NotificationSeverity.Error,
            FleetAlertSeverity.Warning => NotificationSeverity.Warning,
            _ => NotificationSeverity.Info,
        };

    private static string Title(FleetAlert[] alerts) => alerts is [var only]
        ? SingleTitle(only)
        : Strings.FleetAlert_SeveralTitle.Format(alerts.Length);

    private static string SingleTitle(FleetAlert alert) =>
        Format(Strings.FleetAlert_SingleTitleFormat, KindTitle(alert.Kind), FleetAlertText.VesselLabel(alert));

    private static string Announcement(FleetAlert[] added) => added is [var only]
        ? Format(Strings.FleetAlert_AnnounceSingleFormat, SingleTitle(only), FleetAlertText.Summary(only))
        : Strings.FleetAlert_AnnounceSeveral.Format(added.Length, SingleTitle(added[0]), FleetAlertText.Summary(added[0]));

    private static FleetAlertRow ToRow(FleetAlert alert) => new(
        FleetAlertText.VesselLabel(alert),
        KindTitle(alert.Kind),
        FleetAlertText.Summary(alert),
        alert.Severity == FleetAlertSeverity.Critical);

    private static bool IsVoyageRisk(FleetAlertKind kind) =>
        kind is FleetAlertKind.VoyageRiskAdded or FleetAlertKind.VoyageRiskWorsened;

    internal static string KindTitle(FleetAlertKind kind) => kind switch
    {
        FleetAlertKind.VoyageDiverted => Strings.FleetAlert_Kind_VoyageDiverted,
        FleetAlertKind.VoyageOffTrack => Strings.FleetAlert_Kind_VoyageOffTrack,
        FleetAlertKind.VoyageSignalLost => Strings.FleetAlert_Kind_VoyageSignalLost,
        FleetAlertKind.VoyageRiskAdded => Strings.FleetAlert_Kind_VoyageRiskAdded,
        FleetAlertKind.VoyageRiskWorsened => Strings.FleetAlert_Kind_VoyageRiskWorsened,
        FleetAlertKind.MmsiRebound => Strings.FleetAlert_Kind_MmsiRebound,
        FleetAlertKind.VoyageDelayed => Strings.FleetAlert_Kind_VoyageDelayed,
        FleetAlertKind.DraftDiscrepancy => Strings.FleetAlert_Kind_DraftDiscrepancy,
        FleetAlertKind.VesselSilent => Strings.FleetAlert_Kind_VesselSilent,
        FleetAlertKind.VoyageArrived => Strings.FleetAlert_Kind_VoyageArrived,
        FleetAlertKind.UkcBreach => Strings.FleetAlert_Kind_UkcBreach,
        FleetAlertKind.GroundingAhead => Strings.FleetAlert_Kind_GroundingAhead,
        _ => Strings.Settings_FleetAlerts_Section,
    };

    private static string Format(string format, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, format, args);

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

    private sealed record CardButtons(string[] AlertIds, bool HasMore, bool HasPosition, bool IsVoyageRisk)
    {
        public bool IsSameAs(CardButtons? other) =>
            other is not null
            && (HasMore, HasPosition, IsVoyageRisk) == (other.HasMore, other.HasPosition, other.IsVoyageRisk)
            && AlertIds.ToHashSet(StringComparer.Ordinal).SetEquals(other.AlertIds);
    }
}
