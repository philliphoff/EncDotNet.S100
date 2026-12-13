using System.ComponentModel;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels.Activities;

/// <summary>The Vessels tab's badge: how many close approach alerts are new.</summary>
internal sealed class TrafficAlertBadge : IActivityTabBadge
{
    private static readonly PropertyChangedEventArgs CountChanged = new(nameof(BadgeCount));

    /// <summary>Creates the badge.</summary>
    /// <param name="alerts">The alerts.</param>
    public TrafficAlertBadge(ITrafficAlertService alerts)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        BadgeCount = CountNew(alerts);
        alerts.Changed += (_, _) =>
        {
            var count = CountNew(alerts);
            if (count == BadgeCount)
                return;
            BadgeCount = count;
            PropertyChanged?.Invoke(this, CountChanged);
        };
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc />
    public int BadgeCount { get; private set; }

    /// <inheritdoc />
    public string BadgeName => BadgeCount == 1
        ? Strings.Traffic_BadgeOne
        : TrafficAlertText.Format(Strings.Traffic_BadgeFormat, BadgeCount);

    /// <inheritdoc />
    public bool IsBadgeUrgent => true;

    private static int CountNew(ITrafficAlertService alerts) => alerts.Alerts.Count(a => a.Response == TrafficAlertResponse.New);
}
