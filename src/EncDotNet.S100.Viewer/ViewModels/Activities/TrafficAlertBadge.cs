using System.ComponentModel;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels.Activities;

/// <summary>
/// How many close approach alerts are new: own ship's on the Vessels tab, the
/// operator's sectors' on the Watch tab.
/// </summary>
internal sealed class TrafficAlertBadge : IActivityTabBadge
{
    private static readonly PropertyChangedEventArgs CountChanged = new(nameof(BadgeCount));

    private readonly bool _isWatch;

    /// <summary>Creates the badge.</summary>
    /// <param name="alerts">The alerts.</param>
    /// <param name="isWatch">Whether it counts the watch areas' alerts rather than own ship's.</param>
    public TrafficAlertBadge(ITrafficAlertService alerts, bool isWatch)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        _isWatch = isWatch;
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
        ? _isWatch ? Strings.Watch_BadgeOne : Strings.Traffic_BadgeOne
        : TrafficAlertText.Format(_isWatch ? Strings.Watch_BadgeFormat : Strings.Traffic_BadgeFormat, BadgeCount);

    /// <inheritdoc />
    public bool IsBadgeUrgent => true;

    private int CountNew(ITrafficAlertService alerts) =>
        alerts.Alerts.Count(a => a.Response == TrafficAlertResponse.New && a.Watch is not null == _isWatch);
}
