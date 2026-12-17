using EncDotNet.S100.DataModel;
using EncDotNet.S100.Tracking;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>Reports to order, for what only counts them.</summary>
internal sealed class FakeWatchReports : IWatchReports
{
    /// <summary>An area around the gate.</summary>
    public static readonly GeoPosition[] Triangle = [new(47.5, -122.5), new(47.7, -122.5), new(47.7, -122.3), new(47.5, -122.5)];

    public WatchReports Current { get; private set; } = WatchReports.None;

    public event EventHandler? Changed;

    public void Set(params WatchReport[] reports)
    {
        Current = new WatchReports(reports);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>An overdue report, in "West" when it's the operator's and "East" otherwise.</summary>
    public static WatchReport Overdue(bool isMine)
    {
        var start = new DateTimeOffset(2026, 6, 1, 14, 0, 0, TimeSpan.Zero);
        var area = new WatchArea("harbour", "Harbour", Triangle)
        {
            ReportingLines = [WatchRig.Gate()],
        };
        var monitor = new ReportingMonitor(new WatchAreaSet([area]));
        var vessel = new ReportingVessel(TargetId.ForMmsi(WatchRig.Sprite));
        monitor.Observe(vessel, new GeoPosition(47.6, WatchRig.GateLongitude - 0.002), start);
        monitor.Observe(vessel, new GeoPosition(47.6, WatchRig.GateLongitude + 0.002), start.AddMinutes(1));
        monitor.Update(start.AddMinutes(10));
        return new WatchReport(Assert.Single(monitor.Items), "SEA SPRITE", isMine ? "West" : "East", isMine);
    }
}
