using System.Globalization;
using Avalonia.Controls;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Features;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Watch;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Tests.Notifications;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Activities;
using EncDotNet.S100.Viewer.ViewModels.Notifications;
using EncDotNet.S100.Viewer.Views;
using EncDotNet.S100.Viewer.Views.Notifications;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;

/// <summary>An <see cref="ITrafficAlertService"/> whose alerts the test sets.</summary>
internal sealed class FakeTrafficAlerts : ITrafficAlertService
{
    public static readonly DateTimeOffset Now = new(2026, 6, 1, 14, 21, 0, TimeSpan.Zero);

    public IReadOnlyList<TrafficAlert> Alerts { get; private set; } = [];

    public TrafficWatchState WatchState { get; private set; } = TrafficWatchState.Watching;

    public IReadOnlyList<TrafficAlert> OtherSectorAlerts { get; set; } = [];

    public IReadOnlyList<AnchorAlert> AnchorAlerts { get; set; } = [];

    public IReadOnlyList<AnchorAlert> OtherSectorAnchorAlerts { get; set; } = [];

    public IReadOnlyList<ComplianceAlert> ComplianceAlerts { get; set; } = [];

    public AreaWatchState AreaWatch { get; set; }

    public List<(TrafficAlertSubject Subject, TimeSpan Duration)> Mutes { get; } = [];

    public event EventHandler? Changed;

    public void Set(TrafficWatchState state, params TrafficAlert[] alerts)
    {
        WatchState = state;
        Alerts = alerts;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Set(params TrafficAlert[] alerts) => Set(TrafficWatchState.Watching, alerts);

    public void Acknowledge(TrafficAlertSubject subject)
    {
        AnchorAlerts = [.. AnchorAlerts.Select(a => a.Subject == subject ? a with { Response = TrafficAlertResponse.Acknowledged } : a)];
        ComplianceAlerts = [.. ComplianceAlerts.Select(a => a.Subject == subject ? a with { Response = TrafficAlertResponse.Acknowledged } : a)];
        Set(WatchState, [.. Alerts.Select(a => a.Subject == subject ? a with { Response = TrafficAlertResponse.Acknowledged } : a)]);
    }

    public void SetAnchors(params AnchorAlert[] alerts)
    {
        AnchorAlerts = alerts;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetCompliance(params ComplianceAlert[] alerts)
    {
        ComplianceAlerts = alerts;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void AcknowledgeAll() => throw new NotSupportedException("It would acknowledge alerts the user hasn't seen.");

    public void Mute(TrafficAlertSubject subject, TimeSpan duration)
    {
        Mutes.Add((subject, duration));
        ComplianceAlerts = [.. ComplianceAlerts.Select(a => a.Subject == subject ? a with { Response = TrafficAlertResponse.Muted } : a)];
        Set(WatchState, [.. Alerts.Select(a => a.Subject == subject ? a with { Response = TrafficAlertResponse.Muted } : a)]);
    }

    public void Unmute(TrafficAlertSubject subject)
    {
    }

    public DateTimeOffset? MutedUntil(TrafficAlertSubject subject) => null;

    public static TrafficAlert Alert(
        uint mmsi,
        string name,
        double nauticalMiles,
        double minutes,
        ColregsEncounterKind kind = ColregsEncounterKind.CrossingGiveWay) => new()
        {
            Subject = mmsi,
            Name = name,
            Since = Now,
            Response = TrafficAlertResponse.New,
            Assessment = new EncounterAssessment
            {
                ReferenceId = TargetId.OwnShip,
                TargetId = TargetId.ForMmsi(mmsi),
                EvaluatedAt = Now,
                CurrentRange = Length.FromNauticalMiles(2.9),
                TrueBearing = Angle.FromDegrees(84),
                Cpa = Length.FromNauticalMiles(nauticalMiles),
                Tcpa = TimeSpan.FromMinutes(minutes),
                IsApproaching = true,
                ReferencePositionAtCpa = new GeoPosition(0, 0),
                TargetPositionAtCpa = new GeoPosition(0, 0),
                ColregsKind = kind,
                IsDangerous = true,
            },
        };

    /// <summary>Two vessels crossing in the operator's sector.</summary>
    public static TrafficAlert Pair { get; } = Between(11, "SEA SPRITE", 12, "NORDIC STAR", "Inner harbour", isMine: true);

    /// <summary>Two vessels crossing in someone else's.</summary>
    public static TrafficAlert OtherPair { get; } = Between(13, "FERRY", 14, "TUG", "Approaches", isMine: false);

    private static TrafficAlert Between(uint first, string firstName, uint second, string secondName, string place, bool isMine)
    {
        var pair = new TargetPair(TargetId.ForMmsi(first), TargetId.ForMmsi(second));
        var alert = Alert(first, $"{firstName} ↔ {secondName}", 0.12, 7);
        var area = new WatchArea(
            place,
            place,
            new GeoPosition[] { new(0, 0), new(0, 1), new(1, 1), new(1, 0), new(0, 0) });
        return alert with
        {
            Subject = pair,
            Watch = new WatchAlert(
                new AreaEncounter
                {
                    Pair = pair,
                    Location = new WatchLocation(area, null),
                    ClosestApproachPosition = new GeoPosition(0.5, 0.5),
                    Assessment = alert.Assessment,
                    State = EncounterAlertState.Alerting,
                },
                new WatchAlertVessel(pair.First, firstName),
                new WatchAlertVessel(pair.Second, secondName),
                isMine),
        };
    }

    /// <summary>A vessel dragging its anchor for 2 minutes, 0.06 NM outside its circle.</summary>
    public static AnchorAlert Dragging { get; } = AtAnchor(21, "HOLLIN BANK", AnchorAlertKind.Dragging);

    /// <summary>A vessel anchored in a fairway.</summary>
    public static AnchorAlert InFairway { get; } = AtAnchor(22, "GANNET ISLE", AnchorAlertKind.InFairway);

    private static AnchorAlert AtAnchor(uint mmsi, string name, AnchorAlertKind kind)
    {
        GeoPosition[] ring = [new(0, 0), new(0, 1), new(1, 1), new(1, 0), new(0, 0)];
        var location = new WatchLocation(new WatchArea("a", "Inner harbour", ring), null);
        var isDragging = kind == AnchorAlertKind.Dragging;
        return new AnchorAlert
        {
            Subject = TrafficAlertSubject.AtAnchor(TargetId.ForMmsi(mmsi), kind),
            Kind = kind,
            Name = name,
            Since = Now.AddMinutes(-2),
            Response = TrafficAlertResponse.New,
            Anchor = new WatchAnchor(
                new AnchoredVessel
                {
                    Report = new AnchorWatchVessel(new ReportingVessel(TargetId.ForMmsi(mmsi)) { Name = name }, new GeoPosition(0.5, 0.5), Now),
                    Locations = [location],
                    AnchorPosition = new GeoPosition(0.5, 0.5),
                    AnchoredAt = Now.AddHours(-3),
                    SwingRadius = Length.FromNauticalMiles(0.18),
                    DistanceFromAnchor = Length.FromNauticalMiles(isDragging ? 0.24 : 0),
                    DraggingSince = isDragging ? Now.AddMinutes(-2) : null,
                    Fairway = isDragging ? null : new AnchorGround("North channel", [new SurfacePart(ring, [])]),
                },
                location,
                IsMine: true),
        };
    }

    public static TrafficAlert Petrel { get; } = Alert(1, "NORTHERN PETREL", 0.2, 8);

    public static TrafficAlert Marrow { get; } = Alert(2, "ISLA MARROW", 0.34, 6);

    public static TrafficAlert Reach { get; } = Alert(3, "CALDER REACH", 0.41, 13);
}

/// <summary>The grouped close approach notification, the TRAFFIC cell and the Vessels badge.</summary>
public sealed class TrafficAlertToastTests : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly FakeTrafficAlerts _alerts = new();
    private readonly FakeTimeProvider _time = new(FakeTrafficAlerts.Now);
    private readonly NotificationService _notifications = TestNotifications.Create();
    private readonly List<string> _announced = [];
    private readonly List<TrafficAlertSubject> _shown = [];
    private int _opened;
    private int _openedWatch;
    private int _openedAnchored;
    private bool _simulated = true;

    public TrafficAlertToastTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    private static TrafficAlert Petrel => FakeTrafficAlerts.Petrel;

    private static TrafficAlert Marrow => FakeTrafficAlerts.Marrow;

    private static TrafficAlert Reach => FakeTrafficAlerts.Reach;

    private TrafficAlertToast Toast()
    {
        _notifications.Announced += (_, text) => _announced.Add(text);
        return new TrafficAlertToast(
            _alerts, _notifications, _time, new TrafficAlertToastActions(
                a => _shown.Add(a.Subject), a => _shown.Add(a.Subject), () => _opened++, () => _openedWatch++, () => _openedAnchored++, () => _simulated));
    }

    private NotificationViewModel Card => Assert.Single(_notifications.Active);

    private void Click(string label) => Assert.Single(Card.Actions, a => a.Label == label).Command.Execute(null);

    [Fact]
    public void One_vessel_is_named_with_its_prediction_and_acknowledged()
    {
        using var toast = Toast();
        Assert.Empty(_notifications.Active);

        _alerts.Set(Petrel);

        Assert.Equal("Possible close approach: NORTHERN PETREL", Card.Title);
        Assert.Equal("Predicted 0.20 NM in 8 min, crossing from starboard. Own ship is simulated.", Card.Message);
        Assert.True(Card.ShowsWholeMessage);
        Assert.Equal(["Mute…", "Show on chart", "Acknowledge"], Card.Actions.Select(a => a.Label));

        Click("Show on chart");
        Assert.Equal([1u], _shown);
        Assert.NotEmpty(_notifications.Active);

        Click("Acknowledge");
        Assert.Empty(_notifications.Active);
        Assert.Equal(TrafficAlertResponse.Acknowledged, _alerts.Alerts[0].Response);
    }

    [Fact]
    public void A_real_own_ship_isnt_called_simulated()
    {
        _simulated = false;
        using var toast = Toast();
        _alerts.Set(Petrel);

        Assert.Equal("Predicted 0.20 NM in 8 min, crossing from starboard.", Card.Message);
    }

    [Fact]
    public void Several_vessels_share_the_notification_and_are_acknowledged_together()
    {
        using var toast = Toast();
        _alerts.Set(Petrel);
        var card = Card;
        _alerts.Set(Marrow, Petrel, Reach);

        Assert.Same(card, Card);
        Assert.Equal("3 possible close approaches", Card.Title);
        Assert.Equal("Soonest first. Own ship is simulated.", Card.Message);
        var list = Assert.IsType<TrafficAlertListViewModel>(Card.CustomContent);
        Assert.Equal(new TrafficAlertRow("ISLA MARROW", "0.34 NM", "in 6 min"), list.Rows[0]);
        Assert.Equal(3, list.Rows.Count);
        Assert.False(list.HasMore);

        Click("Acknowledge all 3");
        Assert.Empty(_notifications.Active);
        Assert.All(_alerts.Alerts, a => Assert.Equal(TrafficAlertResponse.Acknowledged, a.Response));
    }

    [Fact]
    public void More_than_three_can_only_be_opened_in_vessels()
    {
        using var toast = Toast();
        _alerts.Set(Marrow, Petrel, Reach, FakeTrafficAlerts.Alert(4, "SABLE WIND", 0.4, 14), FakeTrafficAlerts.Alert(5, "TERN COVE", 0.4, 15));

        Assert.Equal("5 possible close approaches", Card.Title);
        var list = Assert.IsType<TrafficAlertListViewModel>(Card.CustomContent);
        Assert.Equal(3, list.Rows.Count);
        Assert.Equal("+2 more in Vessels", list.MoreText);
        Assert.Equal("Open Vessels", Assert.Single(Card.Actions).Label);

        Click("Open Vessels");
        Assert.Equal(1, _opened);
        Assert.All(_alerts.Alerts, a => Assert.Equal(TrafficAlertResponse.New, a.Response));
    }

    [Fact]
    public void A_pair_is_named_with_its_geometry_and_place_and_never_mentions_own_ship()
    {
        using var toast = Toast();
        _alerts.Set(FakeTrafficAlerts.Pair);

        Assert.Equal("Possible close approach: SEA SPRITE ↔ NORDIC STAR", Card.Title);
        Assert.Equal("Predicted 0.12 NM in 7 min, crossing, Inner harbour.", Card.Message);
        Assert.Equal(
            ["Possible close approach: SEA SPRITE and NORDIC STAR. Predicted 0.12 NM in 7 min, crossing, Inner harbour."],
            _announced);

        Click("Show on chart");
        Assert.Equal([FakeTrafficAlerts.Pair.Subject], _shown);
        Click("Acknowledge");
        Assert.Empty(_notifications.Active);
    }

    [Fact]
    public void Own_ship_and_watch_alerts_share_the_notification_and_open_their_own_panels()
    {
        using var toast = Toast();
        _alerts.Set(FakeTrafficAlerts.Pair, Petrel);
        Assert.Equal("Soonest first. Own ship is simulated.", Card.Message);
        Assert.Equal(["Open Watch", "Open Vessels", "Acknowledge all 2"], Card.Actions.Select(a => a.Label));
        Click("Open Watch");
        Assert.Equal((0, 1), (_opened, _openedWatch));

        _alerts.Set(FakeTrafficAlerts.Pair, Marrow, Petrel, Reach);
        Assert.Equal("+1 more in Watch and Vessels", Assert.IsType<TrafficAlertListViewModel>(Card.CustomContent).MoreText);
    }

    [Fact]
    public void A_dragging_anchor_is_acknowledged_but_never_muted()
    {
        using var toast = Toast();
        _alerts.SetAnchors(FakeTrafficAlerts.Dragging);

        Assert.Equal("Anchor dragging: HOLLIN BANK", Card.Title);
        Assert.Equal("0.06 NM outside its swing circle for 2 min, in Inner harbour.", Card.Message);
        Assert.Equal(["Show on chart", "Acknowledge"], Card.Actions.Select(a => a.Label));
        Assert.Equal([$"{Card.Title}. {Card.Message}"], _announced);

        Click("Show on chart");
        Assert.Equal([FakeTrafficAlerts.Dragging.Subject], _shown);
        Click("Acknowledge");
        Assert.Empty(_notifications.Active);
    }

    [Fact]
    public void A_vessel_anchored_in_a_fairway_says_which()
    {
        using var toast = Toast();
        _alerts.SetAnchors(FakeTrafficAlerts.InFairway);

        Assert.Equal("Anchored in a fairway: GANNET ISLE", Card.Title);
        Assert.Equal("At anchor for 3 h 0 min in North channel.", Card.Message);

        _alerts.SetAnchors(FakeTrafficAlerts.Dragging with { IsSignalLost = true });
        Assert.Equal("HOLLIN BANK stopped reporting at anchor", Card.Title);
    }

    [Fact]
    public void Anchor_alerts_and_close_approaches_share_the_notification()
    {
        using var toast = Toast();
        _alerts.SetAnchors(FakeTrafficAlerts.Dragging, FakeTrafficAlerts.InFairway);
        Assert.Equal(("2 anchor alerts", "Dragging first."), (Card.Title, Card.Message));
        Click("Open Watch");
        Assert.Equal((0, 1), (_openedWatch, _openedAnchored));

        _alerts.Set(FakeTrafficAlerts.Pair);
        Assert.Equal(("3 traffic alerts", "Close approaches first."), (Card.Title, Card.Message));
        var rows = Assert.IsType<TrafficAlertListViewModel>(Card.CustomContent).Rows;
        Assert.Equal(new TrafficAlertRow("HOLLIN BANK", "Dragging", "2 min"), rows[1]);
        Click("Acknowledge all 3");
        Assert.Empty(_notifications.Active);
    }

    [Fact]
    public void Closing_it_acknowledges_nothing_and_it_returns_only_for_another_alert()
    {
        using var toast = Toast();
        _alerts.Set(Petrel);
        Card.CloseCommand.Execute(null);

        Assert.Equal(TrafficAlertResponse.New, _alerts.Alerts[0].Response);
        _alerts.Set(Petrel with { Assessment = Petrel.Assessment with { Tcpa = TimeSpan.FromMinutes(7) } });
        Assert.Empty(_notifications.Active);

        _alerts.Set(Marrow, Petrel);
        Assert.Equal("2 possible close approaches", Card.Title);
    }

    [Fact]
    public void A_closer_vessel_comes_back_and_says_so()
    {
        using var toast = Toast();
        _alerts.Set(Petrel);
        _alerts.Acknowledge(Petrel.Subject);
        Assert.Empty(_notifications.Active);

        _alerts.Set(FakeTrafficAlerts.Alert(1, "NORTHERN PETREL", 0.08, 5) with { IsCloserThanAcknowledged = true });

        Assert.Equal("NORTHERN PETREL is closer than when acknowledged", Card.Title);
        Assert.Equal("Now predicted 0.08 NM in 5 min. Own ship is simulated.", Card.Message);
    }

    [Fact]
    public void A_silent_vessels_last_prediction_runs_on()
    {
        using var toast = Toast();
        _alerts.Set(Petrel);
        _time.Advance(TimeSpan.FromMinutes(3));
        _alerts.Set(Petrel with { IsSignalLost = true });
        Assert.Equal("NORTHERN PETREL stopped reporting", Card.Title);
        Assert.Equal("Last predicted 0.20 NM in 5 min. Own ship is simulated.", Card.Message);

        _time.Advance(TimeSpan.FromMinutes(7));
        _alerts.Set(Petrel with { IsSignalLost = true });
        Assert.Equal("Last predicted 0.20 NM 2 min ago. Own ship is simulated.", Card.Message);
        Assert.Single(_announced);
    }

    [Fact]
    public void Updates_keep_the_buttons_and_announce_nothing()
    {
        using var toast = Toast();
        _alerts.Set(Petrel);
        var buttons = Card.Actions.ToArray();
        _alerts.Set(Petrel with { Assessment = Petrel.Assessment with { Tcpa = TimeSpan.FromMinutes(7) } });

        Assert.Equal(buttons, Card.Actions);
        Assert.Equal("Predicted 0.20 NM in 7 min, crossing from starboard. Own ship is simulated.", Card.Message);
        Assert.Equal(
            ["Possible close approach: NORTHERN PETREL. Predicted 0.20 NM in 8 min, crossing from starboard. Own ship is simulated."],
            _announced);

        _alerts.Set(Marrow, Petrel, Reach);
        Assert.Equal("2 new possible close approaches. Soonest: ISLA MARROW, 0.34 NM in 6 min. Own ship is simulated.", _announced[^1]);
        Assert.Equal(2, _announced.Count);
    }

    [Theory]
    [InlineData(ColregsEncounterKind.HeadOn, "Predicted 0.20 NM in 8 min, meeting head-on.")]
    [InlineData(ColregsEncounterKind.CrossingStandOn, "Predicted 0.20 NM in 8 min, crossing from port.")]
    [InlineData(ColregsEncounterKind.Overtaking, "Predicted 0.20 NM in 8 min, own ship overtaking.")]
    [InlineData(ColregsEncounterKind.BeingOvertaken, "Predicted 0.20 NM in 8 min, overtaking own ship.")]
    [InlineData(ColregsEncounterKind.None, "Predicted 0.20 NM in 8 min.")]
    internal void The_geometry_is_worded_without_rules(ColregsEncounterKind kind, string expected) =>
        Assert.Equal(expected, TrafficAlertText.Detail(FakeTrafficAlerts.Alert(1, "X", 0.2, 8.7, kind), FakeTrafficAlerts.Now));

    [AvaloniaFact]
    public void Mute_opens_the_durations()
    {
        using var toast = Toast();
        _alerts.Set(Petrel);
        using var host = ShowHost();

        host.Click(host.Find<Button>("Notification.ActionMenu"));
        var flyout = Assert.IsType<MenuFlyout>(host.Find<Button>("Notification.ActionMenu").Flyout);
        Assert.True(flyout.IsOpen);
        var items = Card.Actions[0].MenuItems;
        Assert.Equal(["Mute NORTHERN PETREL for", "30 minutes", "1 hour", "2 hours"], items.Select(i => i.Label));
        Assert.False(items[0].IsChoice);

        // An update mustn't close the menu under the pointer.
        _alerts.Set(Petrel with { Assessment = Petrel.Assessment with { Tcpa = TimeSpan.FromMinutes(7) } });
        host.Settle();
        Assert.True(flyout.IsOpen);

        items[2].Command?.Execute(null);
        Assert.Equal([(1u, TimeSpan.FromHours(1))], _alerts.Mutes);
        Assert.Empty(_notifications.Active);
    }

    [AvaloniaFact]
    public void The_list_is_drawn_and_the_announcement_reaches_the_live_region()
    {
        using var toast = Toast();
        using var host = ShowHost();
        _alerts.Set(Marrow, Petrel);
        host.Settle();

        Assert.True(host.IsShown("Notification.Traffic"));
        Assert.Contains(host.All<TextBlock>(), t => t.Text == "ISLA MARROW");
        Assert.Equal(_announced[^1], host.Find<TextBlock>("Notification.Announcement").Text);
    }

    private ViewHost ShowHost()
    {
        var view = new NotificationHost { ItemsSource = _notifications.Active };
        _notifications.Announced += (_, text) => view.Announce(text);
        return ViewHost.Show(view, width: 420, height: 400);
    }

    [Fact]
    public void The_badge_counts_new_alerts_and_is_in_the_tabs_name()
    {
        var tab = new ActivityTab<object, UserControl>(
            "Vessels", 60, () => "VESSELS", "AIS vessels", () => new Border(), new object(),
            persistAsLastSelected: false, visibility: null, name: "Vessels", badge: TrafficAlertBadge.ForOwnShip(_alerts));
        var changed = new List<string?>();
        tab.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.Equal("Vessels", ((IActivityTab)tab).NameWithBadge);

        _alerts.Set(Marrow with { Response = TrafficAlertResponse.Muted }, Petrel);
        Assert.Equal(1, tab.BadgeCount);
        Assert.True(tab.IsBadgeUrgent);
        Assert.Equal("Vessels, 1 new close approach", ((IActivityTab)tab).NameWithBadge);
        Assert.Contains(nameof(IActivityTab.NameWithBadge), changed);

        _alerts.Set(Marrow, Petrel);
        Assert.Equal("Vessels, 2 new close approaches", ((IActivityTab)tab).NameWithBadge);
    }

    private readonly List<string> _fixes = [];
    private readonly FakeWatchReports _reports = new();
    private int _openedReports;

    private TrafficIndicatorViewModel Cell() =>
        new(_alerts, _reports, () => _opened++, () => _openedWatch++, () => _openedReports++, () => _openedAnchored++, () => _fixes.Add("own ship"), () => _fixes.Add("alerts"));

    [Fact]
    public void The_cell_says_how_many_and_how_many_are_new()
    {
        var cell = Cell();
        Assert.Equal("None within limits", cell.Text);
        Assert.False(cell.HasNew || cell.IsQuiet || cell.IsNotWatching);

        _alerts.Set(Marrow with { Response = TrafficAlertResponse.Acknowledged }, Petrel, Reach with { Response = TrafficAlertResponse.Muted });
        Assert.Equal("3 close approaches · 1 new", cell.Text);
        Assert.Equal("Traffic: 3 close approaches · 1 new", cell.AccessibleName);
        Assert.True(cell.HasNew);

        _alerts.Acknowledge(Petrel.Subject);
        Assert.Equal("3 close approaches", cell.Text);
        Assert.True(cell.IsQuiet);

        _alerts.Set(TrafficWatchState.NoInputReceiving, Petrel);
        Assert.Equal("1 close approach · 1 new · not watching", cell.Text);
        Assert.True(cell.HasNew);
        Assert.False(cell.IsNotWatching);
    }

    [Theory]
    [InlineData(TrafficWatchState.AlertsOff, "Not watching: alerts off")]
    [InlineData(TrafficWatchState.OwnShipOff, "Not watching: own ship off")]
    [InlineData(TrafficWatchState.NoInputReceiving, "Not watching: no AIS input receiving")]
    [InlineData(TrafficWatchState.OwnShipOutsideArea, "Not watching: own ship outside covered area")]
    internal void The_cell_says_why_nothing_is_watched(TrafficWatchState state, string expected)
    {
        var cell = Cell();
        _alerts.Set(state);

        Assert.Equal(expected, cell.Text);
        Assert.True(cell.IsVisible && cell.IsNotWatching);
    }

    [Fact]
    public void With_only_a_watch_the_cell_counts_encounters_and_doesnt_ask_for_own_ship()
    {
        var cell = Cell();
        _alerts.AreaWatch = AreaWatchState.Watching;
        _alerts.Set(TrafficWatchState.OwnShipOff);
        Assert.Equal("Watch clear", cell.Text);
        Assert.False(cell.HasFix || cell.IsNotWatching || cell.HasNew);

        var pair = FakeTrafficAlerts.Pair;
        _alerts.OtherSectorAlerts = [FakeTrafficAlerts.OtherPair];
        _alerts.Set(TrafficWatchState.OwnShipOff, pair);
        Assert.Equal("1 new · 1 encounter", cell.Text);
        Assert.True(cell.HasNew);
        Assert.Equal(
            ["Inner harbour (yours): 1 encounter, 1 new", "Approaches: 1 encounter, not counted", "Click to open Watch"],
            cell.Tooltip.Split(Environment.NewLine));
        cell.OpenCommand.Execute(null);
        Assert.Equal((0, 1), (_opened, _openedWatch));

        _alerts.Acknowledge(pair.Subject);
        Assert.Equal("1 encounter", cell.Text);
        Assert.True(cell.IsQuiet);

        _alerts.AreaWatch = AreaWatchState.NoInputReceiving;
        _alerts.Set(TrafficWatchState.OwnShipOff);
        Assert.Equal("Not watching: no AIS input receiving", cell.Text);
        Assert.True(cell.IsNotWatching);
    }

    [Fact]
    public void With_own_ship_and_a_watch_the_cell_counts_each()
    {
        var cell = Cell();
        _alerts.AreaWatch = AreaWatchState.Watching;
        _alerts.Set();
        Assert.Equal("None within limits", cell.Text);

        _alerts.Set(Petrel with { Response = TrafficAlertResponse.Acknowledged }, FakeTrafficAlerts.Pair);
        Assert.Equal("Own ship 1 · Watch 1, 1 new", cell.Text);
        cell.OpenCommand.Execute(null);
        Assert.Equal((0, 1), (_opened, _openedWatch));

        // A new one of own ship's comes first.
        _alerts.Set(Petrel, FakeTrafficAlerts.Pair);
        cell.OpenCommand.Execute(null);
        Assert.Equal((1, 1), (_opened, _openedWatch));

        // The watch being clear mustn't hide that own ship isn't watched.
        _alerts.Set(TrafficWatchState.OwnShipOutsideArea);
        Assert.Equal("Watch clear · own ship not watched", cell.Text);
        Assert.True(cell.IsNotWatching);
    }

    [Fact]
    public void Overdue_reports_turn_the_cell_amber_and_open_reports()
    {
        var cell = Cell();
        _alerts.AreaWatch = AreaWatchState.Watching;
        _alerts.Set(TrafficWatchState.OwnShipOff);
        _reports.Set(FakeWatchReports.Overdue(isMine: true), FakeWatchReports.Overdue(isMine: false));

        Assert.Equal("1 report overdue", cell.Text);
        Assert.True(cell.IsCaution && cell.IsOnlyOverdue);
        Assert.False(cell.IsNotWatching || cell.HasNew || cell.IsQuiet);
        Assert.Contains("West (yours): 1 report overdue", cell.Tooltip);
        Assert.Contains("East: 1 report overdue, not counted", cell.Tooltip);
        cell.OpenCommand.Execute(null);
        Assert.Equal((0, 0, 1), (_opened, _openedWatch, _openedReports));

        // A new encounter is red and comes first; once seen, the report does.
        _alerts.Set(TrafficWatchState.OwnShipOff, FakeTrafficAlerts.Pair);
        Assert.Equal("1 new · 1 encounter · 1 report overdue", cell.Text);
        Assert.True(cell.HasNew);
        Assert.False(cell.IsCaution);
        cell.OpenCommand.Execute(null);
        _alerts.Acknowledge(FakeTrafficAlerts.Pair.Subject);
        cell.OpenCommand.Execute(null);
        Assert.Equal((0, 1, 2), (_opened, _openedWatch, _openedReports));

        // With own ship watched too, only what there is is counted.
        _alerts.Set(TrafficWatchState.Watching);
        Assert.Equal("1 report overdue", cell.Text);
        _alerts.Set(TrafficWatchState.Watching, Petrel);
        Assert.Equal("Own ship 1, 1 new · 1 report overdue", cell.Text);
    }

    [Fact]
    public void A_dragging_anchor_is_counted_in_the_cell_and_opens_the_anchored_tab()
    {
        var cell = Cell();
        var badge = TrafficAlertBadge.ForWatch(_alerts, _reports);
        _alerts.AreaWatch = AreaWatchState.Watching;
        _alerts.OtherSectorAnchorAlerts = [FakeTrafficAlerts.InFairway];
        _alerts.SetAnchors(FakeTrafficAlerts.Dragging);
        _alerts.Set(TrafficWatchState.OwnShipOff);

        Assert.Equal("1 new · 1 dragging", cell.Text);
        Assert.True(cell.HasNew);
        Assert.Contains("Inner harbour (yours): 1 dragging", cell.Tooltip);
        Assert.Contains("Inner harbour: 1 anchored in a fairway, not counted", cell.Tooltip);
        Assert.Equal((1, "1 dragging"), (badge.BadgeCount, badge.BadgeName));
        cell.OpenCommand.Execute(null);
        Assert.Equal((0, 0, 0, 1), (_opened, _openedWatch, _openedReports, _openedAnchored));

        _reports.Set(FakeWatchReports.Overdue(isMine: true));
        _alerts.Set(TrafficWatchState.OwnShipOff, FakeTrafficAlerts.Pair);
        Assert.Equal("2 new · 1 encounter · 1 dragging · 1 report overdue", cell.Text);
        Assert.Equal("1 new encounter, 1 dragging, 1 report overdue", badge.BadgeName);

        _alerts.Acknowledge(FakeTrafficAlerts.Dragging.Subject);
        _alerts.Set(TrafficWatchState.Watching);
        Assert.Equal("1 dragging · 1 report overdue", cell.Text);
        Assert.True(cell.IsQuiet);
        Assert.Equal((1, "1 report overdue"), (badge.BadgeCount, badge.BadgeName));
    }

    [Fact]
    public void The_watch_badge_adds_the_overdue_reports_of_my_sectors()
    {
        var badge = TrafficAlertBadge.ForWatch(_alerts, _reports);
        _reports.Set(FakeWatchReports.Overdue(isMine: true), FakeWatchReports.Overdue(isMine: false));
        Assert.Equal((1, "1 report overdue"), (badge.BadgeCount, badge.BadgeName));

        _alerts.Set(FakeTrafficAlerts.Pair, Petrel);
        Assert.Equal((2, "1 new encounter, 1 report overdue"), (badge.BadgeCount, badge.BadgeName));
    }

    [Fact]
    public void Each_badge_counts_its_own_new_alerts()
    {
        var vessels = TrafficAlertBadge.ForOwnShip(_alerts);
        var watch = TrafficAlertBadge.ForWatch(_alerts, _reports);
        _alerts.OtherSectorAlerts = [FakeTrafficAlerts.OtherPair];
        _alerts.Set(Petrel, Marrow, FakeTrafficAlerts.Pair);

        Assert.Equal((2, 1), (vessels.BadgeCount, watch.BadgeCount));
        Assert.Equal("1 new encounter", watch.BadgeName);
    }

    [AvaloniaFact]
    public void Clicking_the_cell_opens_vessels_or_offers_the_fix()
    {
        var cell = Cell();
        using var host = ViewHost.Show(new TrafficIndicatorView { DataContext = cell }, width: 500, height: 300);
        host.Click(host.Find<Button>("Map.Traffic"));
        Assert.Equal(1, _opened);

        _alerts.Set(TrafficWatchState.OwnShipOff);
        host.Settle();
        host.Click(host.Find<Button>("Map.Traffic"));
        Assert.Equal(1, _opened);
        var flyout = Assert.IsType<Flyout>(Avalonia.Controls.Primitives.FlyoutBase.GetAttachedFlyout(host.Find<Button>("Map.Traffic")));
        Assert.True(flyout.IsOpen);
        Assert.Equal("Turn on own ship", cell.FixText);

        cell.FixCommand.Execute(null);
        _alerts.Set(TrafficWatchState.AlertsOff);
        cell.FixCommand.Execute(null);
        Assert.Equal(["own ship", "alerts"], _fixes);
    }

    [AvaloniaFact]
    public void The_cell_is_hidden_without_the_ais_layer()
    {
        _alerts.Set(TrafficWatchState.NotAvailable);
        using var host = ViewHost.Show(new TrafficIndicatorView { DataContext = Cell() }, width: 500, height: 60);

        Assert.False(host.IsShown("Map.Traffic"));
    }
}
