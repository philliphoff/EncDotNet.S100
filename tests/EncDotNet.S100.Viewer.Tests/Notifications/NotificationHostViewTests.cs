using Avalonia.Automation;
using Avalonia.Controls;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Views.Notifications;

namespace EncDotNet.S100.Viewer.Tests.Notifications;

/// <summary>
/// The real notification host over a real <see cref="NotificationService"/>,
/// driven by clicks: cards show, their actions and close button work, they
/// auto-dismiss on the service's clock, and a long message can be expanded.
/// </summary>
public sealed class NotificationHostViewTests
{
    [AvaloniaFact]
    public void FourActions_LoadAndBindWithoutError()
    {
        var notifications = TestNotifications.Create();
        notifications.Create("Viewer update available")
            .WithContent("Version 2.5.0 is available to download from GitHub.")
            .WithAction("View release", static () => { }, isPrimary: true)
            .WithAction("Remind me later", static () => { })
            .WithAction("Skip this version", static () => { })
            .WithAction("Stop checking", static () => { })
            .Persistent()
            .Show();

        using var host = Show(notifications);

        Assert.Equal(4, host.FindAll<Button>("Notification.Action").Count);
    }

    [AvaloniaFact]
    public void An_error_shows_its_code_and_Help_opens_its_entry()
    {
        var urls = new RecordingUrls();
        var notifications = new NotificationService(new ImmediateUiDispatcher(), TimeProvider.System, urls);
        notifications.Create("Warning").WithContent("There's no permit.").WithErrorCode(ProtectionErrors.PermitMissing).Persistent().Show();
        var other = notifications.Create("Loading").Persistent().Show();
        using var host = Show(notifications);

        Assert.Equal("SND2102", Assert.Single(host.FindAll<SelectableTextBlock>("ErrorHelp.Code"), c => c.IsEffectivelyVisible).Text);
        var link = host.FindAll<Button>("ErrorHelp.Link").Single(b => b.IsEffectivelyVisible);
        Assert.Contains("SND2102", AutomationProperties.GetName(link), StringComparison.Ordinal);
        host.Click(link);
        Assert.Equal(["https://soundcharts.app/docs/error-codes.html#snd2102"], urls.Opened);
        Assert.Equal(2, notifications.Active.Count);
        Assert.DoesNotContain(host.FindAll<Button>("ErrorHelp.Report"), b => b.IsEffectivelyVisible);

        // A loading card that fails gets a code later.
        other.SetErrorCode(ProtectionErrors.DataCorrupt);
        host.Settle();
        Assert.Equal(2, host.FindAll<SelectableTextBlock>("ErrorHelp.Code").Count(c => c.IsEffectivelyVisible));
    }

    [AvaloniaFact]
    public void An_error_can_be_reported_and_its_card_stays()
    {
        var reported = new List<string>();
        var notifications = new NotificationService(
            new ImmediateUiDispatcher(), TimeProvider.System, new RecordingUrls(), reportError: code => reported.Add(code.Id));
        notifications.Create("Warning").WithErrorCode(ProtectionErrors.PermitMissing).Persistent().Show();
        using var host = Show(notifications);

        var report = host.FindAll<Button>("ErrorHelp.Report").Single(b => b.IsEffectivelyVisible);
        Assert.Contains("SND2102", AutomationProperties.GetName(report), StringComparison.Ordinal);
        host.Click(report);

        Assert.Equal(["SND2102"], reported);
        Assert.Single(notifications.Active);
    }

    [AvaloniaFact]
    public void Clicking_an_action_runs_it_and_dismisses_the_card()
    {
        var notifications = TestNotifications.Create();
        var viewed = 0;
        notifications.Create("Viewer update available")
            .WithAction("View release", () => viewed++, isPrimary: true)
            .WithAction("Remind me later", static () => { })
            .Persistent()
            .Show();
        using var host = Show(notifications);

        host.Click(host.FindAll<Button>("Notification.Action").Single(b => Equals(b.Content, "View release")));

        Assert.Equal(1, viewed);
        Assert.Empty(notifications.Active);
        Assert.False(host.IsShown("Notification.Card"));
    }

    [AvaloniaFact]
    public void An_action_that_keeps_the_card_leaves_it_open()
    {
        var notifications = TestNotifications.Create();
        var copied = 0;
        notifications.Create("Crash report")
            .WithAction("Copy details", () => copied++, dismissOnInvoke: false)
            .Persistent()
            .Show();
        using var host = Show(notifications);

        host.Click(host.Find<Button>("Notification.Action"));

        Assert.Equal(1, copied);
        Assert.True(host.IsShown("Notification.Card"));
    }

    [AvaloniaFact]
    public void The_close_button_dismisses_only_its_card()
    {
        var notifications = TestNotifications.Create();
        notifications.Create("First").Persistent().Show();
        notifications.Create("Second").Persistent().Show();
        using var host = Show(notifications);
        var first = notifications.Active.Single(n => n.Title == "First");

        var card = host.FindAll<Border>("Notification.Card").Single(b => ReferenceEquals(b.DataContext, first));
        host.Click(host.Find<Button>("Notification.Close", card));

        Assert.Equal(["Second"], notifications.Active.Select(n => n.Title));
        Assert.Single(host.FindAll<Border>("Notification.Card"));
    }

    [AvaloniaFact]
    public void A_card_auto_dismisses_on_the_services_clock()
    {
        var notifications = TestNotifications.Create(out var time);
        notifications.Create("Dataset loaded").AutoDismiss(TimeSpan.FromSeconds(5)).Show();
        using var host = Show(notifications);
        Assert.True(host.IsShown("Notification.Card"));

        time.Advance(TimeSpan.FromSeconds(4));
        host.Settle();
        Assert.True(host.IsShown("Notification.Card"));

        time.Advance(TimeSpan.FromSeconds(2));
        host.Settle();
        Assert.False(host.IsShown("Notification.Card"));
    }

    [AvaloniaFact]
    public void A_long_message_is_clamped_until_show_more_expands_it()
    {
        var notifications = TestNotifications.Create();
        notifications.Create("Validation finished")
            .WithContent(string.Join(" ", Enumerable.Repeat(
                "Feature 0123 has an attribute value outside the allowed range for its product specification.", 12)))
            .Persistent()
            .Show();
        using var host = Show(notifications);
        var body = host.Find<TextBlock>("Notification.Body");
        var clamped = body.Bounds.Height;

        // The toggle only appears because layout found the text truncated.
        host.Click(host.Find<Button>("Notification.ToggleExpand"));

        Assert.True(notifications.Active.Single().IsExpanded);
        Assert.True(body.Bounds.Height > clamped);
    }

    [AvaloniaFact]
    public void Stack_caps_at_three_cards_and_expands_with_overflow_toggle()
    {
        var notifications = TestNotifications.Create();
        for (var i = 1; i <= 5; i++)
            notifications.Create($"Notice {i}").WithContent($"Body {i}").Persistent().Show();

        using var host = Show(notifications);

        Assert.Equal(NotificationHost.MaxVisibleCards, host.FindAll<Border>("Notification.Card").Count);
        Assert.True(host.IsShown("Notification.StackHeader"));
        var overflow = host.Find<Button>("Notification.OverflowToggle");
        Assert.Equal("+2 more", overflow.Content);

        // Expanding reveals all 5 cards and flips the toggle to "Show less".
        host.Click(overflow);
        Assert.Equal(5, host.FindAll<Border>("Notification.Card").Count);
        Assert.Equal("Show less", overflow.Content);

        // Collapsing restores the 3-card cap.
        host.Click(overflow);
        Assert.Equal(NotificationHost.MaxVisibleCards, host.FindAll<Border>("Notification.Card").Count);
    }

    [AvaloniaFact]
    public void Stack_prioritizes_persistent_warnings_and_errors_when_capped()
    {
        var notifications = TestNotifications.Create();
        notifications.Create("Critical fleet alert").WithSeverity(NotificationSeverity.Error).WithContent("UKC").Persistent().Show();
        for (var i = 1; i <= 4; i++)
            notifications.Create($"Info {i}").WithContent($"Body {i}").Show();

        using var host = Show(notifications);

        var visibleTitles = host.FindAll<Border>("Notification.Card")
            .Select(b => ((EncDotNet.S100.Viewer.ViewModels.Notifications.NotificationViewModel)b.DataContext!).Title)
            .ToArray();
        Assert.Equal(3, visibleTitles.Length);
        Assert.Contains("Critical fleet alert", visibleTitles);
    }

    [AvaloniaFact]
    public void Dismiss_all_button_clears_every_active_notification()
    {
        var notifications = TestNotifications.Create();
        for (var i = 1; i <= 4; i++)
            notifications.Create($"Notice {i}").WithContent($"Body {i}").Persistent().Show();

        using var host = Show(notifications);
        Assert.True(host.IsShown("Notification.DismissAll"));

        host.Click(host.Find<Button>("Notification.DismissAll"));

        Assert.Empty(notifications.Active);
        Assert.False(host.IsShown("Notification.Card"));
        Assert.False(host.IsShown("Notification.StackHeader"));
    }

    [AvaloniaFact]
    public void Compact_ephemeral_confirmation_renders_with_compact_class()
    {
        var notifications = TestNotifications.Create();
        notifications.Create("Removed source").WithSeverity(NotificationSeverity.Info).Show();

        using var host = Show(notifications);

        var card = Assert.Single(host.FindAll<Border>("Notification.Card"));
        Assert.Contains("compact", card.Classes);
    }

    private static ViewHost Show(NotificationService notifications)
        => ViewHost.Show(new NotificationHost { ItemsSource = notifications.Active }, width: 420, height: 600);
}
