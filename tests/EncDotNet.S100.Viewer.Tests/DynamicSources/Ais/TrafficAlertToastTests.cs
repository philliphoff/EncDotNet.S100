using System.Globalization;
using Avalonia.Controls;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Notifications;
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

    public List<(uint Mmsi, TimeSpan Duration)> Mutes { get; } = [];

    public event EventHandler? Changed;

    public void Set(TrafficWatchState state, params TrafficAlert[] alerts)
    {
        WatchState = state;
        Alerts = alerts;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Set(params TrafficAlert[] alerts) => Set(TrafficWatchState.Watching, alerts);

    public void Acknowledge(uint mmsi) => Set(
        WatchState,
        [.. Alerts.Select(a => a.Mmsi == mmsi ? a with { Response = TrafficAlertResponse.Acknowledged } : a)]);

    public void AcknowledgeAll() => throw new NotSupportedException("It would acknowledge alerts the user hasn't seen.");

    public void Mute(uint mmsi, TimeSpan duration)
    {
        Mutes.Add((mmsi, duration));
        Set(WatchState, [.. Alerts.Select(a => a.Mmsi == mmsi ? a with { Response = TrafficAlertResponse.Muted } : a)]);
    }

    public void Unmute(uint mmsi)
    {
    }

    public DateTimeOffset? MutedUntil(uint mmsi) => null;

    public static TrafficAlert Alert(
        uint mmsi,
        string name,
        double nauticalMiles,
        double minutes,
        ColregsEncounterKind kind = ColregsEncounterKind.CrossingGiveWay) => new()
        {
            Mmsi = mmsi,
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
    private readonly List<uint> _shown = [];
    private int _opened;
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
            _alerts, _notifications, _time, new TrafficAlertToastActions(_shown.Add, () => _opened++, () => _simulated));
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
        _alerts.Acknowledge(Petrel.Mmsi);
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
            "Vessels", 60, "VESSELS", "AIS vessels", () => new Border(), new object(),
            persistAsLastSelected: false, visibility: null, name: "Vessels", badge: new TrafficAlertBadge(_alerts));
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

    private TrafficIndicatorViewModel Cell() =>
        new(_alerts, () => _opened++, () => _fixes.Add("own ship"), () => _fixes.Add("alerts"));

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

        _alerts.Acknowledge(Petrel.Mmsi);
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
