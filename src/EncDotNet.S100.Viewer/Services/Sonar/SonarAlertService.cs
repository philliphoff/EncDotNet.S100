using System.Globalization;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.Geodesy;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Notifications;

namespace EncDotNet.S100.Viewer.Services.Sonar;

/// <summary>
/// Says when the sonar sees too little water, or a seabed shallower than the
/// chart, ahead of own ship. There's one notification for each, for the worst
/// place: it updates as the ship moves, goes when the place is behind, and
/// once dismissed stays away unless another place turns up.
/// </summary>
internal sealed class SonarAlertService : IDisposable
{
    /// <summary>How long a finding must be gone before its notification goes.</summary>
    public static readonly TimeSpan ClearDelay = TimeSpan.FromSeconds(10);

    // Within this of a dismissed finding, another is the same shoal.
    private const double SamePlaceMetres = 200;

    private readonly SonarService _sonar;
    private readonly INotificationService _notifications;
    private readonly IMarinerSettingsProvider _mariner;
    private readonly Action<GeoPosition> _centreOn;
    private readonly Action<Action> _post;
    private readonly TimeProvider _time;
    private readonly Alert _breach = new();
    private readonly Alert _discrepancy = new();
    private bool _disposed;

    /// <summary>Creates the service.</summary>
    /// <param name="sonar">The sonar.</param>
    /// <param name="notifications">Where alerts show.</param>
    /// <param name="mariner">The depth unit.</param>
    /// <param name="centreOn">Centres the active map on a place.</param>
    /// <param name="post">Runs work on the UI thread.</param>
    /// <param name="time">The clock.</param>
    public SonarAlertService(
        SonarService sonar,
        INotificationService notifications,
        IMarinerSettingsProvider mariner,
        Action<GeoPosition> centreOn,
        Action<Action> post,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(sonar);
        ArgumentNullException.ThrowIfNull(notifications);
        ArgumentNullException.ThrowIfNull(mariner);
        ArgumentNullException.ThrowIfNull(centreOn);
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(time);
        _sonar = sonar;
        _notifications = notifications;
        _mariner = mariner;
        _centreOn = centreOn;
        _post = post;
        _time = time;
        _sonar.Changed += OnSonarChanged;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _sonar.Changed -= OnSonarChanged;
    }

    private void OnSonarChanged(object? sender, EventArgs e) => _post(Refresh);

    private void Refresh()
    {
        if (_disposed)
            return;
        var sonar = _sonar.Current;
        Refresh(_breach, sonar, LookAheadFindingKind.UkcBreach, Strings.Sonar_Alert_Breach);
        Refresh(_discrepancy, sonar, LookAheadFindingKind.ChartDiscrepancy, Strings.Sonar_Alert_Discrepancy);
    }

    private void Refresh(Alert alert, SonarSnapshot sonar, LookAheadFindingKind kind, string title)
    {
        var now = _time.GetUtcNow();
        if (!sonar.IsOn)
        {
            alert.Close();
            return;
        }

        // Findings of a kind are worst first.
        if (sonar.Report?.Findings.FirstOrDefault(f => f.Kind == kind) is not { } worst)
        {
            alert.GoneSince ??= now;
            if (now - alert.GoneSince >= ClearDelay)
                alert.Close();
            return;
        }

        alert.GoneSince = null;
        var message = SonarText.Detail(worst, sonar.Configuration.RequiredUkc, _mariner.Current.DepthUnit);
        if (sonar.SourceKind == SonarSourceKind.Simulated)
            message = string.Format(CultureInfo.CurrentCulture, Strings.Sonar_Alert_SimulatedFormat, message);

        if (alert.Handle is { IsDismissed: false } shown)
        {
            alert.Position = worst.Position;
            shown.Update(title, message);
            return;
        }

        if (alert.Position is { } dismissed && Wgs84Geodesy.GeodesicDistanceMetres(dismissed, worst.Position) <= SamePlaceMetres)
            return;

        alert.Position = worst.Position;
        alert.Handle = _notifications.Create(title)
            .WithSeverity(NotificationSeverity.Warning)
            .WithContent(message)
            .Persistent()
            .WithAction(Strings.Sonar_Alert_Show, () => Show(alert), dismissOnInvoke: false)
            .Show();
        _notifications.Announce(title + ". " + message);
    }

    private void Show(Alert alert)
    {
        if (alert.Position is { } position)
            _centreOn(position);
    }

    private sealed class Alert
    {
        public INotificationHandle? Handle { get; set; }

        public GeoPosition? Position { get; set; }

        public DateTimeOffset? GoneSince { get; set; }

        public void Close()
        {
            Handle?.Dismiss();
            Handle = null;
            Position = null;
            GoneSince = null;
        }
    }
}
