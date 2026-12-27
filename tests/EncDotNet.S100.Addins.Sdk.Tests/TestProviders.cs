using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using EncDotNet.S100.Addins.Sdk.Ais;
using EncDotNet.S100.Addins.Sdk.Position;
using EncDotNet.S100.Addins.Sdk.Sonar;

namespace EncDotNet.S100.Addins.Sdk.Tests;

/// <summary>Options for the test providers.</summary>
[AddinOptions]
public sealed partial record ProviderTestOptions
{
    /// <summary>The time between reports, in milliseconds.</summary>
    [AddinOption("Interval (ms)")]
    [Range(1, 10_000)]
    public int IntervalMs { get; init; } = 20;

    /// <summary>Whether to fail.</summary>
    [AddinOption("Fail")]
    public bool Fail { get; init; }
}

/// <summary>Two vessels far apart, from a sequence.</summary>
public sealed class TwoVesselsProvider : AisProvider<ProviderTestOptions>
{
    public const uint North = 111_000_001;
    public const uint South = 111_000_002;

    public override AddinSourceKind SourceKind => AddinSourceKind.Replayed;

    public override bool ReportsLostTargets => true;

    public override double MaxAreaSpanDegrees => 5;

    protected override async IAsyncEnumerable<AisReport> ReadAsync(
        IAisSession<ProviderTestOptions> session,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var now = DateTimeOffset.UtcNow;
            yield return new AisStaticData { Mmsi = North, Timestamp = now, VesselName = "NORTH" };
            yield return new AisPositionReport { Mmsi = North, Timestamp = now, Latitude = 60, Longitude = 5 };
            yield return new AisPositionReport { Mmsi = South, Timestamp = now, Latitude = -40, Longitude = 170 };
            if (session.Options.Fail)
            {
                throw new InvalidOperationException("The feed broke.");
            }

            await Task.Delay(session.Options.IntervalMs, cancellationToken);
        }
    }
}

/// <summary>Reports a position out of range.</summary>
public sealed class BadPositionProvider : AisProvider<AddinNoOptions>
{
    protected override Task RunAsync(IAisSession<AddinNoOptions> session, CancellationToken cancellationToken)
    {
        session.Report(new AisPositionReport { Mmsi = 1, Timestamp = DateTimeOffset.UtcNow, Latitude = 91, Longitude = 0 });
        return Task.CompletedTask;
    }
}

/// <summary>Records each filter it's given, for the filter tests.</summary>
public sealed class FilterWatchingProvider(FilterLog log) : AisProvider<AddinNoOptions>
{
    protected override async Task RunAsync(IAisSession<AddinNoOptions> session, CancellationToken cancellationToken)
    {
        log.Filters.Enqueue(session.Filter);
        while (!cancellationToken.IsCancellationRequested)
        {
            log.Filters.Enqueue(await session.WaitForFilterChangeAsync(cancellationToken));
        }
    }
}

/// <summary>The filters a <see cref="FilterWatchingProvider"/> saw.</summary>
public sealed class FilterLog
{
    public System.Collections.Concurrent.ConcurrentQueue<AisFilter> Filters { get; } = new();
}

/// <summary>Own-ship fixes and headings.</summary>
public sealed class FixesProvider(RequestLog log) : PositionProvider<ProviderTestOptions>
{
    public override bool ProvidesAccuracy => true;

    protected override async Task RunAsync(IPositionSession<ProviderTestOptions> session, CancellationToken cancellationToken)
    {
        log.Requests.Enqueue(session.Request);
        _ = Task.Run(async () =>
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                log.Requests.Enqueue(await session.WaitForRequestChangeAsync(cancellationToken));
            }
        }, cancellationToken);

        for (var tick = 0; !cancellationToken.IsCancellationRequested; tick++)
        {
            await session.ReportHeadingAsync(new HeadingReading { Timestamp = DateTimeOffset.UtcNow, HeadingDegrees = 10 }, cancellationToken);
            await session.ReportHeadingAsync(new HeadingReading { Timestamp = DateTimeOffset.UtcNow, HeadingDegrees = 11 }, cancellationToken);
            await session.ReportFixAsync(
                new PositionFix { Timestamp = DateTimeOffset.UtcNow, Latitude = 50 + (tick * 1e-5), Longitude = -1, Quality = PositionFixQuality.Autonomous },
                cancellationToken);
            await Task.Delay(session.Options.IntervalMs, cancellationToken);
        }
    }
}

/// <summary>The requests a <see cref="FixesProvider"/> saw.</summary>
public sealed class RequestLog
{
    public System.Collections.Concurrent.ConcurrentQueue<PositionRequest> Requests { get; } = new();
}

/// <summary>A sonar that pings a flat seabed.</summary>
public sealed class FlatSeabedProvider : SonarProvider<ProviderTestOptions>
{
    public override string Model => "Flat seabed";

    public override bool IsSimulated => true;

    protected override async IAsyncEnumerable<SonarPing> ReadAsync(
        ISonarSession<ProviderTestOptions> session,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            yield return new SonarPing
            {
                Timestamp = DateTimeOffset.UtcNow,
                MaxRangeMetres = 50,
                SectorWidthDegrees = 60,
                Returns =
                [
                    new SonarReturn(10, 0, 8) { UncertaintyMetres = 0.2f },
                    new SonarReturn(20, 1, 8) { IsInWaterTarget = true },
                ],
            };
            await Task.Delay(session.Options.IntervalMs, cancellationToken);
        }
    }
}
