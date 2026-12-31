using EncDotNet.S100.DataModel;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Sonar;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;

/// <summary>
/// Surfaces persistent anti-grounding notifications for active debounced
/// own-ship <see cref="LiveUkcAlert"/> findings, coordinating with live forward
/// sonar so duplicate UKC breach toasts are suppressed for the same shoal (#2317).
/// </summary>
internal sealed class OwnShipLookAheadAlertService : IDisposable
{
    /// <summary>
    /// Distance within which an active live sonar <see cref="LookAheadFindingKind.UkcBreach"/>
    /// suppresses a duplicate chart UKC breach toast, or a manually dismissed toast
    /// stays suppressed for the same hazard location.
    /// </summary>
    public const double SamePlaceMetres = 200.0;

    private readonly IOwnShipLookAhead _lookAhead;
    private readonly SonarService? _sonar;
    private readonly INotificationService _notifications;
    private readonly IMarinerSettingsProvider _mariner;
    private readonly Action<GeoPosition> _centreOn;
    private readonly Action<Action> _post;
    private readonly TimeProvider _time;

    private INotificationHandle? _handle;
    private LiveUkcAlertKey? _currentKey;
    private GeoPosition? _currentPosition;
    private LiveUkcSeverity? _currentSeverity;

    private LiveUkcAlertKey? _dismissedKey;
    private GeoPosition? _dismissedPosition;
    private LiveUkcSeverity? _dismissedSeverity;

    private bool _disposed;

    /// <summary>Creates the anti-grounding alert service.</summary>
    /// <param name="lookAhead">Own-ship live UKC and look-ahead service.</param>
    /// <param name="sonar">Optional forward-looking sonar service for 200 m UKC deduplication.</param>
    /// <param name="notifications">Central notification service.</param>
    /// <param name="mariner">Provides the mariner's preferred depth unit.</param>
    /// <param name="centreOn">Centres the active map on a hazard position.</param>
    /// <param name="post">Marshals refreshes onto the UI thread.</param>
    /// <param name="time">Operational clock.</param>
    public OwnShipLookAheadAlertService(
        IOwnShipLookAhead lookAhead,
        SonarService? sonar,
        INotificationService notifications,
        IMarinerSettingsProvider mariner,
        Action<GeoPosition> centreOn,
        Action<Action> post,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(lookAhead);
        ArgumentNullException.ThrowIfNull(notifications);
        ArgumentNullException.ThrowIfNull(mariner);
        ArgumentNullException.ThrowIfNull(centreOn);
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(time);

        _lookAhead = lookAhead;
        _sonar = sonar;
        _notifications = notifications;
        _mariner = mariner;
        _centreOn = centreOn;
        _post = post;
        _time = time;

        _lookAhead.Changed += OnChanged;
        if (_sonar is not null)
            _sonar.Changed += OnChanged;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _lookAhead.Changed -= OnChanged;
        if (_sonar is not null)
            _sonar.Changed -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e) => _post(Refresh);

    private void Refresh()
    {
        if (_disposed)
            return;

        // Touch operational clock for consistency with operational timing guarantees.
        _ = _time.GetUtcNow();

        var snapshot = _lookAhead.Current;
        if (!snapshot.IsEnabled || !snapshot.IsOwnShipOn || snapshot.ActiveAlerts.Count == 0)
        {
            Close();
            return;
        }

        var sonarBreaches = GetActiveSonarUkcBreaches();
        LiveUkcAlert? worst = null;

        for (var i = 0; i < snapshot.ActiveAlerts.Count; i++)
        {
            var candidate = snapshot.ActiveAlerts[i];
            if (candidate.IsAcknowledged || !IsAlertable(candidate.Kind))
                continue;
            if (IsSuppressedBySonar(candidate, sonarBreaches))
                continue;
            if (worst is null || ComparePriority(candidate, worst) < 0)
                worst = candidate;
        }

        if (worst is null)
        {
            Close();
            return;
        }

        var title = OwnShipLookAheadText.AlertTitle(worst.Kind);
        var message = OwnShipLookAheadText.AlertDetail(worst, _mariner.Current.DepthUnit, snapshot.SourceKind);
        var severity = worst.Severity == LiveUkcSeverity.Critical
            ? NotificationSeverity.Error
            : NotificationSeverity.Warning;

        if (_handle is { IsDismissed: false } shown)
        {
            var escalated = _currentSeverity is { } prev && worst.Severity > prev;
            _currentKey = worst.AlertKey;
            _currentPosition = worst.Finding.Position;
            _currentSeverity = worst.Severity;
            shown.Update(title, message, severity);
            if (escalated)
                _notifications.Announce(title + ". " + message);
            return;
        }

        // If the previous handle was dismissed directly by the user (without Acknowledge),
        // avoid re-popping for the same alert kind within SamePlaceMetres unless severity escalated.
        if (_handle is { IsDismissed: true } && _currentKey is { } lastKey && _currentPosition is { } lastPos)
        {
            _dismissedKey = lastKey;
            _dismissedPosition = lastPos;
            _dismissedSeverity = _currentSeverity;
            _handle = null;
        }

        if (_dismissedKey == worst.AlertKey
            && _dismissedPosition is { } dismissedPos
            && _dismissedSeverity is { } dismissedSev
            && worst.Severity <= dismissedSev
            && Wgs84Geodesy.GeodesicDistanceMetres(dismissedPos, worst.Finding.Position) <= SamePlaceMetres)
        {
            return;
        }

        _dismissedKey = null;
        _dismissedPosition = null;
        _dismissedSeverity = null;

        _currentKey = worst.AlertKey;
        _currentPosition = worst.Finding.Position;
        _currentSeverity = worst.Severity;

        _handle = _notifications.Create(title)
            .WithSeverity(severity)
            .WithContent(message)
            .Persistent()
            .WithAction(Strings.OwnShipLookAhead_Alert_Show, ShowOnChart, dismissOnInvoke: false)
            .WithAction(Strings.OwnShipLookAhead_Alert_Acknowledge, AcknowledgeCurrent, dismissOnInvoke: true)
            .Show();
        _notifications.Announce(title + ". " + message);
    }

    private void ShowOnChart()
    {
        if (_currentPosition is { } pos)
            _centreOn(pos);
    }

    private void AcknowledgeCurrent()
    {
        if (_currentKey is { } key)
        {
            var handle = _handle;
            _handle = null;
            _currentKey = null;
            _currentPosition = null;
            _currentSeverity = null;
            handle?.Dismiss();
            _lookAhead.Acknowledge(key);
        }
    }

    private void Close()
    {
        _handle?.Dismiss();
        _handle = null;
        _currentKey = null;
        _currentPosition = null;
        _currentSeverity = null;
        _dismissedKey = null;
        _dismissedPosition = null;
        _dismissedSeverity = null;
    }

    private IReadOnlyList<GeoPosition> GetActiveSonarUkcBreaches()
    {
        if (_sonar?.Current is not { IsOn: true, Report.Findings: { Count: > 0 } findings })
            return [];

        List<GeoPosition>? positions = null;
        for (var i = 0; i < findings.Count; i++)
        {
            if (findings[i].Kind == LookAheadFindingKind.UkcBreach)
            {
                (positions ??= []).Add(findings[i].Position);
            }
        }

        return positions is null ? [] : positions;
    }

    private static bool IsSuppressedBySonar(LiveUkcAlert alert, IReadOnlyList<GeoPosition> sonarBreaches)
    {
        if (sonarBreaches.Count == 0)
            return false;
        if (alert.Kind is not (LiveUkcFindingKind.UnderHullUkcBreach or LiveUkcFindingKind.LookAheadUkcBreach))
            return false;

        var alertPos = alert.Finding.Position;
        for (var i = 0; i < sonarBreaches.Count; i++)
        {
            if (Wgs84Geodesy.GeodesicDistanceMetres(alertPos, sonarBreaches[i]) <= SamePlaceMetres)
                return true;
        }

        return false;
    }

    private static bool IsAlertable(LiveUkcFindingKind kind) => kind is
        LiveUkcFindingKind.LookAheadLand or
        LiveUkcFindingKind.UnderHullUkcBreach or
        LiveUkcFindingKind.LookAheadHazard or
        LiveUkcFindingKind.LookAheadUkcBreach or
        LiveUkcFindingKind.LookAheadSafetyContour;

    private static int ComparePriority(LiveUkcAlert a, LiveUkcAlert b)
    {
        var severity = b.Severity.CompareTo(a.Severity);
        if (severity != 0)
            return severity;

        var kind = KindRank(a.Kind).CompareTo(KindRank(b.Kind));
        if (kind != 0)
            return kind;

        return a.RaisedAt.CompareTo(b.RaisedAt);
    }

    private static int KindRank(LiveUkcFindingKind kind) => kind switch
    {
        LiveUkcFindingKind.LookAheadLand => 0,
        LiveUkcFindingKind.UnderHullUkcBreach => 1,
        LiveUkcFindingKind.LookAheadHazard => 2,
        LiveUkcFindingKind.LookAheadUkcBreach => 3,
        LiveUkcFindingKind.LookAheadSafetyContour => 4,
        _ => 5,
    };
}
