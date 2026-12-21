using System.Globalization;
using EncDotNet.S100.Addins.Alerts;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Secrets;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.Addins;

/// <summary>
/// Shows the alerts of the add-ins that offer <c>alerts.provider.v1</c>
/// (#2178) as notifications, for each add-in that the user has allowed and
/// switched on with <b>Raise alerts</b> in Settings → Add-ins.
/// </summary>
/// <remarks>
/// An alarm shows as an error and a warning as a warning, and both stay until
/// acknowledged or cleared; a caution shows as information and goes by
/// itself. Acknowledging or dismissing a notification acknowledges its alert
/// with the add-in, and an alert the add-in clears takes its notification
/// with it. An acknowledged alert shows again only if its severity goes up.
/// </remarks>
internal sealed class AddinAlertService : IDisposable
{
    private readonly AddinHostManager _addins;
    private readonly ViewerSettings _settings;
    private readonly INotificationService _notifications;
    private readonly Action<GeoPosition> _centreOn;
    private readonly Action<Action> _post;
    private readonly Func<DiscoveredAddin, AddinAlertFeed> _createFeed;
    private readonly ILogger _logger;
    private readonly Dictionary<string, Running> _running = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, Shown>> _shown = new(StringComparer.Ordinal);
    private bool _syncPosted;
    private bool _disposed;

    /// <summary>Creates the service and starts the feeds that are switched on.</summary>
    /// <param name="addins">The add-ins.</param>
    /// <param name="settings">Where the switched-on add-ins are kept.</param>
    /// <param name="notifications">Where alerts show.</param>
    /// <param name="centreOn">Centres the active map on a place.</param>
    /// <param name="post">Runs work on the UI thread.</param>
    /// <param name="createFeed">Makes an add-in's feed.</param>
    /// <param name="logger">Receives failures to save the settings.</param>
    public AddinAlertService(
        AddinHostManager addins,
        ViewerSettings settings,
        INotificationService notifications,
        Action<GeoPosition> centreOn,
        Action<Action> post,
        Func<DiscoveredAddin, AddinAlertFeed> createFeed,
        ILogger<AddinAlertService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(addins);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(notifications);
        ArgumentNullException.ThrowIfNull(centreOn);
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(createFeed);
        _addins = addins;
        _settings = settings;
        _notifications = notifications;
        _centreOn = centreOn;
        _post = post;
        _createFeed = createFeed;
        _logger = (ILogger?)logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        _addins.Changed += OnAddinsChanged;
        Sync();
    }

    /// <summary>Makes the feed of an add-in, with its options from the manifest and secrets from <paramref name="secrets"/>.</summary>
    /// <param name="addins">The add-ins.</param>
    /// <param name="secrets">The secret store, or <see langword="null"/>.</param>
    /// <param name="time">The clock.</param>
    /// <param name="loggers">Makes the feed's logger.</param>
    /// <returns>The factory.</returns>
    public static Func<DiscoveredAddin, AddinAlertFeed> FeedFactory(AddinHostManager addins, ISecretStore? secrets, TimeProvider time, ILoggerFactory? loggers) =>
        addin => AddinAlertFeed.ForAddin(
            addins,
            addin.Id,
            file => AddinSecretScope.ResolveConfig(file, null, name => secrets?.Read(name), Environment.GetEnvironmentVariable),
            time,
            logger: loggers?.CreateLogger<AddinAlertFeed>());

    /// <summary>Raised on the UI thread when an add-in was switched on or off.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether an add-in offers alerts.</summary>
    /// <param name="addin">The add-in.</param>
    /// <returns>Whether its manifest declares <c>alerts.provider.v1</c>.</returns>
    public static bool OffersAlerts(DiscoveredAddin addin) =>
        addin.Manifest?.Capabilities.Contains(AddinCapabilities.AlertsProviderV1, StringComparer.Ordinal) == true;

    /// <summary>Whether an add-in's alerts are switched on.</summary>
    /// <param name="addinId">The add-in's id.</param>
    /// <returns>Whether they are.</returns>
    public bool IsEnabled(string addinId) =>
        _settings.Addins?.AlertAddins?.Contains(addinId, StringComparer.Ordinal) == true;

    /// <summary>Switches an add-in's alerts on or off, and keeps the choice.</summary>
    /// <param name="addinId">The add-in's id.</param>
    /// <param name="enabled">Whether they show.</param>
    public void SetEnabled(string addinId, bool enabled)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(addinId);
        if (IsEnabled(addinId) == enabled)
            return;
        _settings.Addins ??= new AddinSettings();
        var list = _settings.Addins.AlertAddins ??= [];
        if (enabled)
            list.Add(addinId);
        else
            list.RemoveAll(id => string.Equals(id, addinId, StringComparison.Ordinal));
        if (list.Count == 0)
            _settings.Addins.AlertAddins = null;
        try
        {
            _settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The change still applies to this session.
            _logger.LogWarning(ex, "Couldn't save the add-ins whose alerts show.");
        }

        Sync();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Whether an add-in's feed is running.</summary>
    /// <param name="addinId">The add-in's id.</param>
    /// <returns>Whether it is.</returns>
    internal bool IsRunning(string addinId) => _running.ContainsKey(addinId);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _addins.Changed -= OnAddinsChanged;
        foreach (var id in _running.Keys.ToList())
            Stop(id);
    }

    /// <summary>
    /// Brings an add-in's notifications in line with its alerts. Runs on the
    /// UI thread.
    /// </summary>
    /// <param name="addinId">The add-in's id.</param>
    /// <param name="addinName">The add-in's name, for the notifications.</param>
    /// <param name="alerts">Its alerts now.</param>
    /// <param name="acknowledge">Acknowledges an alert with the add-in.</param>
    internal void Show(string addinId, string addinName, IReadOnlyList<AddinAlert> alerts, Action<string> acknowledge)
    {
        if (!_shown.TryGetValue(addinId, out var shown))
            _shown[addinId] = shown = new Dictionary<string, Shown>(StringComparer.Ordinal);

        var present = alerts.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in shown.Keys.Where(id => !present.Contains(id)).ToList())
        {
            shown[gone].Close();
            shown.Remove(gone);
        }

        foreach (var alert in alerts)
        {
            var message = Message(alert, addinName);
            if (shown.TryGetValue(alert.Id, out var entry) && entry.Handle is { IsDismissed: false } live)
            {
                if (alert.IsAcknowledged)
                {
                    entry.Close();
                    continue;
                }

                entry.Alert = alert;
                live.Update(alert.Title, message, Severity(alert.Severity));
                continue;
            }

            if (alert.IsAcknowledged)
            {
                // Shown and acknowledged, or acknowledged elsewhere: stays away until it escalates.
                shown[alert.Id] = new Shown(alert);
                continue;
            }

            entry = shown[alert.Id] = new Shown(alert);
            var builder = _notifications.Create(alert.Title)
                .WithSeverity(Severity(alert.Severity))
                .WithContent(message)
                .WithAction(Strings.AddinAlert_Acknowledge, static () => { }, isPrimary: true);
            if (alert.Severity != AddinAlertSeverity.Caution)
                builder = builder.Persistent();
            if (alert.Position is not null)
                builder = builder.WithAction(Strings.AddinAlert_Show, () => ShowPlace(entry), dismissOnInvoke: false);
            var handle = builder.Show();
            entry.Attach(handle, () => acknowledge(entry.Alert.Id));
            _notifications.Announce(alert.Title + ". " + message);
        }

        if (shown.Count == 0)
            _shown.Remove(addinId);
    }

    private static NotificationSeverity Severity(AddinAlertSeverity severity) => severity switch
    {
        AddinAlertSeverity.Alarm => NotificationSeverity.Error,
        AddinAlertSeverity.Warning => NotificationSeverity.Warning,
        _ => NotificationSeverity.Info,
    };

    private static string Message(AddinAlert alert, string addinName) => string.IsNullOrWhiteSpace(alert.Text)
        ? string.Format(CultureInfo.CurrentCulture, Strings.AddinAlert_FromFormat, addinName)
        : string.Format(CultureInfo.CurrentCulture, Strings.AddinAlert_MessageFormat, alert.Text, addinName);

    private void ShowPlace(Shown entry)
    {
        if (entry.Alert.Position is { } position)
            _centreOn(position);
    }

    private void OnAddinsChanged(object? sender, EventArgs e)
    {
        if (_syncPosted)
            return;
        _syncPosted = true;
        _post(() =>
        {
            _syncPosted = false;
            Sync();
        });
    }

    private void Sync()
    {
        if (_disposed)
            return;
        var wanted = _addins.GetAll()
            .Where(a => a.TrustState == AddinTrustState.Allowed && OffersAlerts(a) && IsEnabled(a.Id))
            .ToDictionary(a => a.Id, StringComparer.Ordinal);
        foreach (var id in _running.Keys.Where(id => !wanted.ContainsKey(id)).ToList())
            Stop(id);
        foreach (var (id, addin) in wanted)
        {
            if (_running.ContainsKey(id))
                continue;
            var feed = _createFeed(addin);
            var running = new Running(feed, addin.DisplayName);
            running.OnChanged = (_, _) => _post(() =>
            {
                if (_running.TryGetValue(id, out var current) && current == running)
                    Show(id, running.Name, feed.Alerts, feed.Acknowledge);
            });
            feed.Changed += running.OnChanged;
            _running[id] = running;
            feed.Start();
        }
    }

    private void Stop(string addinId)
    {
        if (!_running.Remove(addinId, out var running))
            return;
        if (running.OnChanged is { } handler)
            running.Feed.Changed -= handler;
        if (_shown.Remove(addinId, out var shown))
        {
            foreach (var entry in shown.Values)
                entry.Close();
        }

        // Stopping releases the add-in; nothing waits on it.
        _ = running.Feed.DisposeAsync().AsTask();
    }

    private sealed class Running(AddinAlertFeed feed, string name)
    {
        public AddinAlertFeed Feed { get; } = feed;

        public string Name { get; } = name;

        public EventHandler? OnChanged { get; set; }
    }

    private sealed class Shown(AddinAlert alert)
    {
        private EventHandler? _onDismissed;

        public AddinAlert Alert { get; set; } = alert;

        public INotificationHandle? Handle { get; private set; }

        public void Attach(INotificationHandle handle, Action acknowledge)
        {
            Handle = handle;
            _onDismissed = (_, _) => acknowledge();
            handle.Dismissed += _onDismissed;
        }

        /// <summary>Takes the notification away without acknowledging the alert.</summary>
        public void Close()
        {
            if (Handle is { } handle)
            {
                if (_onDismissed is not null)
                    handle.Dismissed -= _onDismissed;
                handle.Dismiss();
            }

            Handle = null;
        }
    }
}
