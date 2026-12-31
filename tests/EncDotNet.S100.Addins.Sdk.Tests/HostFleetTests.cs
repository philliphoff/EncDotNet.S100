using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Alerts.V1;
using EncDotNet.S100.Addins.Protocol.Host.V1;
using EncDotNet.S100.Addins.Sdk.Alerts;
using EncDotNet.S100.Addins.Sdk.Testing;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Addins.Sdk.Tests;

/// <summary>
/// Covers <c>host.fleet.v1</c> in the SDK (<see cref="IHostFleetClient"/>),
/// <see cref="FakeHostServices.Fleet"/>, and the <c>FleetWatch.Sample</c>
/// add-in (conformance, alerts and webhook delivery).
/// </summary>
public sealed class HostFleetTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(AddinTestHost Host, IHostContext Context)> StartSdkHostAsync(
        FakeHostServices? services,
        Action<AddinHostServicesBuilder>? configure = null)
    {
        var host = await AddinTestHost.StartAsync(
            builder => builder
                .UseHostServices(configure ?? (s => s.Fleet()))
                .AddAlertProvider<ScriptedAlertProvider>(),
            hostServices: services,
            cancellationToken: Ct);
        var application = host.Application ?? throw new InvalidOperationException("No application.");
        return (host, application.Services.GetRequiredService<IHostContext>());
    }

    private static Task<AddinTestHost> StartFleetWatchSampleAsync(FakeHostServices? services) =>
        AddinTestHost.StartProcessAsync(
            "dotnet",
            [ConformanceTests.FindSample("EncDotNet.S100.Addins.FleetWatch.Sample")],
            hostServices: services,
            cancellationToken: Ct);

    [Fact]
    public async Task UseHostServices_fleet_declares_host_fleet_v1_in_manifest()
    {
        var (host, _) = await StartSdkHostAsync(null, s => s.Fleet().Fleet());
        await using var _ = host;

        Assert.Equal([AddinHostServices.FleetV1], host.Application?.Manifest.HostServices);
    }

    [Fact]
    public async Task Fleet_status_reflects_no_host_not_declared_not_granted_and_not_in_host()
    {
        var (noHost, noHostContext) = await StartSdkHostAsync(null, s => s.Fleet());
        await using (noHost)
        {
            Assert.Equal(HostServiceAvailability.NoHost, await noHostContext.Fleet.GetStatusAsync(Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => noHostContext.Fleet.GetAsync(Ct));
        }

        await using var services = await FakeHostServices.StartAsync(Ct);
        var (undeclaredHost, undeclaredContext) = await StartSdkHostAsync(services, s => s.OwnShip());
        await using (undeclaredHost)
        {
            Assert.Equal(HostServiceAvailability.NotDeclared, await undeclaredContext.Fleet.GetStatusAsync(Ct));
        }

        services.SetStatus(AddinHostServices.FleetV1, HostServiceStatus.NotGranted);
        var (deniedHost, deniedContext) = await StartSdkHostAsync(services, s => s.Fleet());
        await using (deniedHost)
        {
            Assert.Equal(HostServiceAvailability.NotGranted, await deniedContext.Fleet.GetStatusAsync(Ct));
            var denied = await Assert.ThrowsAsync<RpcException>(() => deniedContext.Fleet.GetAsync(Ct));
            Assert.Equal(StatusCode.PermissionDenied, denied.StatusCode);
        }

        services.SetStatus(AddinHostServices.FleetV1, HostServiceStatus.NotInHost);
        var (missingHost, missingContext) = await StartSdkHostAsync(services, s => s.Fleet());
        await using (missingHost)
        {
            Assert.Equal(HostServiceAvailability.NotInHost, await missingContext.Fleet.GetStatusAsync(Ct));
            var missing = await Assert.ThrowsAsync<RpcException>(() => missingContext.Fleet.GetAsync(Ct));
            Assert.Equal(StatusCode.Unimplemented, missing.StatusCode);
        }
    }

    [Fact]
    public async Task Fleet_get_and_watch_roundtrip_all_fields_via_FakeHostServices()
    {
        await using var services = await FakeHostServices.StartAsync(Ct);
        var now = new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero);
        var eta = now.AddHours(6);
        var planned = now.AddHours(5);
        var raised = now.AddMinutes(-15);
        var acked = now.AddMinutes(-5);
        var expected = new HostFleetState
        {
            UpdatedAt = now,
            Fleets =
            [
                new HostFleetInfo
                {
                    Id = "fleet:north",
                    Name = "North Sea Fleet",
                    ShortLabel = "NSF",
                    ColourKey = "Blue",
                    IsReadOnly = true,
                    VesselCount = 2,
                    LiveCount = 1,
                    StaleCount = 0,
                    SilentCount = 1,
                    UnheardCount = 0,
                },
            ],
            Members =
            [
                new HostFleetMember
                {
                    VesselKey = "imo:9074729",
                    FleetIds = ["fleet:north"],
                    Imo = 9074729,
                    Mmsi = 257123456,
                    Name = "MV Aurora",
                    CallSign = "LA1234",
                    Presence = HostFleetPresence.Live,
                    LastSeenAt = now.AddSeconds(-30),
                    SilenceDuration = TimeSpan.FromSeconds(30),
                    Latitude = 58.97,
                    Longitude = 5.73,
                    CourseOverGroundDegrees = 124.5,
                    SpeedOverGroundKnots = 13.2,
                    HeadingDegrees = 123.0,
                    ProfileDraftMetres = 8.0,
                    ReportedDraughtMetres = 9.2,
                    HasDraftDiscrepancy = true,
                    DraftDiscrepancyMetres = 1.2,
                    LiveUkc = new HostFleetLiveUkc
                    {
                        UnderHullUkcMetres = 2.8,
                        MinimumLookAheadUkcMetres = 0.7,
                        RequiredUkcMetres = 1.5,
                        WaterDepthMetres = 11.2,
                        DepthBasis = "adjusted",
                        IsUkcBreach = true,
                        IsGroundingAhead = false,
                        TimeToReach = TimeSpan.FromSeconds(240),
                        HazardSummary = "Shoal patch ahead",
                        EvaluatedAt = now.AddSeconds(-10),
                    },
                },
            ],
            Voyages =
            [
                new HostFleetVoyage
                {
                    VesselKey = "imo:9074729",
                    VoyageId = "voy-1",
                    RouteId = "route-1",
                    RouteName = "Stavanger to Bergen",
                    Status = HostFleetVoyageStatus.OffTrack,
                    NextWaypointIndex = 3,
                    CrossTrackMetres = 420.5,
                    ActiveCrossTrackLimitMetres = 250.0,
                    DistanceToGoMetres = 120_000,
                    TotalRouteDistanceMetres = 200_000,
                    ProgressFraction = 0.4,
                    EstimatedArrival = eta,
                    PlannedArrival = planned,
                    ScheduleVariance = TimeSpan.FromHours(1),
                    IsScheduleDelayed = true,
                    RiskVerdict = HostFleetRiskVerdict.MustReview,
                    NewRiskCount = 2,
                    TotalRiskCount = 3,
                    RiskSummary = "2 new S-124 warnings on leg 4",
                },
            ],
            Alerts =
            [
                new HostFleetAlert
                {
                    AlertId = "alert-1",
                    VesselKey = "imo:9074729",
                    VesselName = "MV Aurora",
                    FleetIds = ["fleet:north"],
                    Kind = HostFleetAlertKind.VoyageOffTrack,
                    Severity = HostFleetAlertSeverity.Warning,
                    State = HostFleetAlertState.Acknowledged,
                    Title = "Off track",
                    Summary = "MV Aurora is 420 m starboard of track.",
                    Latitude = 58.97,
                    Longitude = 5.73,
                    RouteId = "route-1",
                    RouteName = "Stavanger to Bergen",
                    RaisedAt = raised,
                    UpdatedAt = now,
                    AcknowledgedAt = acked,
                },
            ],
        };
        services.Fleet.Set(expected);

        var (host, context) = await StartSdkHostAsync(services);
        await using var _ = host;

        Assert.Equal(HostServiceAvailability.Available, await context.Fleet.GetStatusAsync(Ct));
        var got = await context.Fleet.GetAsync(Ct);

        Assert.Equal(now, got.UpdatedAt);
        var fleet = Assert.Single(got.Fleets);
        Assert.Equal("fleet:north", fleet.Id);
        Assert.Equal("North Sea Fleet", fleet.Name);
        Assert.Equal("NSF", fleet.ShortLabel);
        Assert.Equal("Blue", fleet.ColourKey);
        Assert.True(fleet.IsReadOnly);
        Assert.Equal(2, fleet.VesselCount);
        Assert.Equal(1, fleet.LiveCount);
        Assert.Equal(1, fleet.SilentCount);

        var member = Assert.Single(got.Members);
        Assert.Equal("imo:9074729", member.VesselKey);
        Assert.Equal(["fleet:north"], member.FleetIds);
        Assert.Equal(9074729, member.Imo);
        Assert.Equal(257123456u, member.Mmsi);
        Assert.Equal("MV Aurora", member.Name);
        Assert.Equal("LA1234", member.CallSign);
        Assert.Equal(HostFleetPresence.Live, member.Presence);
        Assert.Equal(now.AddSeconds(-30), member.LastSeenAt);
        Assert.Equal(TimeSpan.FromSeconds(30), member.SilenceDuration);
        Assert.Equal(58.97, member.Latitude);
        Assert.Equal(5.73, member.Longitude);
        Assert.Equal(124.5, member.CourseOverGroundDegrees);
        Assert.Equal(13.2, member.SpeedOverGroundKnots);
        Assert.Equal(123.0, member.HeadingDegrees);
        Assert.Equal(8.0, member.ProfileDraftMetres);
        Assert.Equal(9.2, member.ReportedDraughtMetres);
        Assert.True(member.HasDraftDiscrepancy);
        Assert.Equal(1.2, member.DraftDiscrepancyMetres);
        var liveUkc = Assert.IsType<HostFleetLiveUkc>(member.LiveUkc);
        Assert.Equal(2.8, liveUkc.UnderHullUkcMetres);
        Assert.Equal(0.7, liveUkc.MinimumLookAheadUkcMetres);
        Assert.Equal(1.5, liveUkc.RequiredUkcMetres);
        Assert.Equal(11.2, liveUkc.WaterDepthMetres);
        Assert.Equal("adjusted", liveUkc.DepthBasis);
        Assert.True(liveUkc.IsUkcBreach);
        Assert.False(liveUkc.IsGroundingAhead);
        Assert.Equal(TimeSpan.FromSeconds(240), liveUkc.TimeToReach);
        Assert.Equal("Shoal patch ahead", liveUkc.HazardSummary);
        Assert.Equal(now.AddSeconds(-10), liveUkc.EvaluatedAt);

        var voyage = Assert.Single(got.Voyages);
        Assert.Equal("imo:9074729", voyage.VesselKey);
        Assert.Equal("voy-1", voyage.VoyageId);
        Assert.Equal("route-1", voyage.RouteId);
        Assert.Equal("Stavanger to Bergen", voyage.RouteName);
        Assert.Equal(HostFleetVoyageStatus.OffTrack, voyage.Status);
        Assert.Equal(3, voyage.NextWaypointIndex);
        Assert.Equal(420.5, voyage.CrossTrackMetres);
        Assert.Equal(250.0, voyage.ActiveCrossTrackLimitMetres);
        Assert.Equal(120_000, voyage.DistanceToGoMetres);
        Assert.Equal(200_000, voyage.TotalRouteDistanceMetres);
        Assert.Equal(0.4, voyage.ProgressFraction);
        Assert.Equal(eta, voyage.EstimatedArrival);
        Assert.Equal(planned, voyage.PlannedArrival);
        Assert.Equal(TimeSpan.FromHours(1), voyage.ScheduleVariance);
        Assert.True(voyage.IsScheduleDelayed);
        Assert.Equal(HostFleetRiskVerdict.MustReview, voyage.RiskVerdict);
        Assert.Equal(2, voyage.NewRiskCount);
        Assert.Equal(3, voyage.TotalRiskCount);
        Assert.Equal("2 new S-124 warnings on leg 4", voyage.RiskSummary);

        var alert = Assert.Single(got.Alerts);
        Assert.Equal("alert-1", alert.AlertId);
        Assert.Equal("imo:9074729", alert.VesselKey);
        Assert.Equal("MV Aurora", alert.VesselName);
        Assert.Equal(["fleet:north"], alert.FleetIds);
        Assert.Equal(HostFleetAlertKind.VoyageOffTrack, alert.Kind);
        Assert.Equal(HostFleetAlertSeverity.Warning, alert.Severity);
        Assert.Equal(HostFleetAlertState.Acknowledged, alert.State);
        Assert.Equal("Off track", alert.Title);
        Assert.Equal("MV Aurora is 420 m starboard of track.", alert.Summary);
        Assert.Equal(58.97, alert.Latitude);
        Assert.Equal(5.73, alert.Longitude);
        Assert.Equal("route-1", alert.RouteId);
        Assert.Equal("Stavanger to Bergen", alert.RouteName);
        Assert.Equal(raised, alert.RaisedAt);
        Assert.Equal(now, alert.UpdatedAt);
        Assert.Equal(acked, alert.AcknowledgedAt);
        Assert.Null(alert.MutedUntil);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        stop.CancelAfter(TimeSpan.FromSeconds(10));
        var seen = new List<HostFleetState>();
        await foreach (var state in context.Fleet.WatchAsync(TimeSpan.FromMilliseconds(100), stop.Token))
        {
            seen.Add(state);
            if (seen.Count == 1)
            {
                services.Fleet.Clear();
            }
            else
            {
                break;
            }
        }

        Assert.Equal([1, 0], seen.Select(s => s.Fleets.Count));
        await AisProviderTests.WaitForAsync(() => services.Fleet.Watchers == 0);
    }

    [Fact]
    public async Task FleetWatch_sample_conforms_and_raises_diverted_offtrack_and_risk_alerts()
    {
        await using var services = await FakeHostServices.StartAsync(Ct);
        services.Fleet.Set(new HostFleetState
        {
            UpdatedAt = DateTimeOffset.UtcNow,
            Members =
            [
                new HostFleetMember
                {
                    VesselKey = "imo:9074729",
                    Name = "MV Aurora",
                    Presence = HostFleetPresence.Live,
                    Latitude = 58.97,
                    Longitude = 5.73,
                },
                new HostFleetMember
                {
                    VesselKey = "mmsi:366999111",
                    Name = "MV Borealis",
                    Presence = HostFleetPresence.Live,
                    Latitude = 59.10,
                    Longitude = 5.80,
                },
            ],
            Voyages =
            [
                new HostFleetVoyage
                {
                    VesselKey = "imo:9074729",
                    VoyageId = "voy-1",
                    RouteId = "route-1",
                    RouteName = "North Passage",
                    Status = HostFleetVoyageStatus.Diverted,
                    CrossTrackMetres = 2400,
                    RiskVerdict = HostFleetRiskVerdict.Clear,
                },
                new HostFleetVoyage
                {
                    VesselKey = "mmsi:366999111",
                    VoyageId = "voy-2",
                    RouteId = "route-2",
                    RouteName = "Fjord Transit",
                    Status = HostFleetVoyageStatus.OffTrack,
                    CrossTrackMetres = 350,
                    RiskVerdict = HostFleetRiskVerdict.MustReview,
                    NewRiskCount = 1,
                    TotalRiskCount = 1,
                    RiskSummary = "Shallow depth area ahead on leg 2",
                },
            ],
        });

        await using var host = await StartFleetWatchSampleAsync(services);
        (await AddinLifecycleConformance.RunAsync(host.Channel, cancellationToken: Ct)).ThrowIfFailed();
        (await AlertsProviderConformance.RunAsync(host.Channel, AisProviderTests.Quick, Ct)).ThrowIfFailed();

        await using var stream = await host.CreateAlertsClient().SubscribeAsync(
            new Dictionary<string, string> { ["MinIntervalMs"] = "250" },
            Ct);
        var raisedEvents = await AisProviderTests.ReadUntilAsync(
            stream,
            read => read.SelectMany(e => e.Raised).Select(a => a.Id).Distinct(StringComparer.Ordinal).Count() >= 3);

        var alerts = raisedEvents.SelectMany(e => e.Raised).GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.Last());
        Assert.Equal(Protocol.Alerts.V1.AlertSeverity.Alarm, alerts["fleet.diverted.imo:9074729"].Severity);
        Assert.Equal(58.97, alerts["fleet.diverted.imo:9074729"].Latitude);
        Assert.Equal(Protocol.Alerts.V1.AlertSeverity.Warning, alerts["fleet.offtrack.mmsi:366999111"].Severity);
        Assert.Equal(Protocol.Alerts.V1.AlertSeverity.Alarm, alerts["fleet.risk.mmsi:366999111"].Severity);
        Assert.Contains("Shallow depth area", alerts["fleet.risk.mmsi:366999111"].Text, StringComparison.Ordinal);

        // Return both vessels to on-track / clear risk and verify every alert clears.
        services.Fleet.Set(new HostFleetState
        {
            UpdatedAt = DateTimeOffset.UtcNow.AddSeconds(5),
            Members =
            [
                new HostFleetMember { VesselKey = "imo:9074729", Name = "MV Aurora", Presence = HostFleetPresence.Live },
                new HostFleetMember { VesselKey = "mmsi:366999111", Name = "MV Borealis", Presence = HostFleetPresence.Live },
            ],
            Voyages =
            [
                new HostFleetVoyage
                {
                    VesselKey = "imo:9074729",
                    VoyageId = "voy-1",
                    RouteId = "route-1",
                    RouteName = "North Passage",
                    Status = HostFleetVoyageStatus.OnTrack,
                    RiskVerdict = HostFleetRiskVerdict.Clear,
                },
                new HostFleetVoyage
                {
                    VesselKey = "mmsi:366999111",
                    VoyageId = "voy-2",
                    RouteId = "route-2",
                    RouteName = "Fjord Transit",
                    Status = HostFleetVoyageStatus.OnTrack,
                    RiskVerdict = HostFleetRiskVerdict.Clear,
                },
            ],
        });

        var clearedEvents = await AisProviderTests.ReadUntilAsync(
            stream,
            read => read.SelectMany(e => e.Cleared).Distinct(StringComparer.Ordinal).Count() >= 3);
        var clearedIds = clearedEvents.SelectMany(e => e.Cleared).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("fleet.diverted.imo:9074729", clearedIds);
        Assert.Contains("fleet.offtrack.mmsi:366999111", clearedIds);
        Assert.Contains("fleet.risk.mmsi:366999111", clearedIds);
    }

    [Fact]
    public async Task FleetWatch_sample_posts_json_webhook_payloads_when_WebhookUrl_is_configured()
    {
        await using var webhook = await LocalWebhookServer.StartAsync(Ct);
        await using var services = await FakeHostServices.StartAsync(Ct);
        services.Fleet.Set(new HostFleetState
        {
            UpdatedAt = new DateTimeOffset(2026, 12, 26, 19, 0, 0, TimeSpan.Zero),
            Members =
            [
                new HostFleetMember
                {
                    VesselKey = "imo:9074729",
                    Name = "MV Aurora",
                    Presence = HostFleetPresence.Live,
                    Latitude = 58.97,
                    Longitude = 5.73,
                },
            ],
            Voyages =
            [
                new HostFleetVoyage
                {
                    VesselKey = "imo:9074729",
                    VoyageId = "voy-1",
                    RouteId = "route-1",
                    RouteName = "North Passage",
                    Status = HostFleetVoyageStatus.Diverted,
                    CrossTrackMetres = 1800,
                },
            ],
        });

        await using var host = await StartFleetWatchSampleAsync(services);
        await using var stream = await host.CreateAlertsClient().SubscribeAsync(
            new Dictionary<string, string>
            {
                ["WebhookUrl"] = webhook.Url,
                ["MinIntervalMs"] = "250",
            },
            Ct);

        await AisProviderTests.WaitForAsync(() => webhook.Payloads.Count >= 1);
        using (var doc = JsonDocument.Parse(webhook.Payloads.First()))
        {
            var root = doc.RootElement;
            Assert.Equal("raised", root.GetProperty("event").GetString());
            Assert.Equal("fleet.diverted.imo:9074729", root.GetProperty("alertId").GetString());
            Assert.Equal("alarm", root.GetProperty("severity").GetString());
            Assert.Equal("imo:9074729", root.GetProperty("vesselKey").GetString());
            Assert.Equal("MV Aurora", root.GetProperty("vesselName").GetString());
            Assert.Equal(58.97, root.GetProperty("latitude").GetDouble(), 4);
            Assert.Equal(5.73, root.GetProperty("longitude").GetDouble(), 4);
        }

        services.Fleet.Clear();
        await AisProviderTests.WaitForAsync(() => webhook.Payloads.Count >= 2);
        using (var doc = JsonDocument.Parse(webhook.Payloads.Last()))
        {
            var root = doc.RootElement;
            Assert.Equal("cleared", root.GetProperty("event").GetString());
            Assert.Equal("fleet.diverted.imo:9074729", root.GetProperty("alertId").GetString());
        }
    }

    [Fact]
    public async Task FleetWatch_sample_reports_error_when_host_fleet_is_not_granted_or_missing()
    {
        await using var services = await FakeHostServices.StartAsync(Ct);
        services.SetStatus(AddinHostServices.FleetV1, HostServiceStatus.NotGranted);
        await using (var deniedHost = await StartFleetWatchSampleAsync(services))
        {
            await using var stream = await deniedHost.CreateAlertsClient().SubscribeAsync(cancellationToken: Ct);
            var events = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.Status?.State == AlertsStreamState.Error));
            Assert.Equal("host.fleet.v1 isn't granted.", events.Last().Status?.Message);
        }

        await using (var noHost = await StartFleetWatchSampleAsync(null))
        {
            await using var stream = await noHost.CreateAlertsClient().SubscribeAsync(cancellationToken: Ct);
            var events = await AisProviderTests.ReadUntilAsync(stream, read => read.Any(e => e.Status?.State == AlertsStreamState.Error));
            Assert.Equal("host.fleet.v1 needs a host.", events.Last().Status?.Message);
        }
    }

    /// <summary>Minimal local HTTP/1.1 listener capturing JSON POST payloads for webhook tests.</summary>
    private sealed class LocalWebhookServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private readonly ConcurrentQueue<string> _payloads = new();

        private LocalWebhookServer(TcpListener listener, int port)
        {
            _listener = listener;
            Url = $"http://127.0.0.1:{port}/webhook";
            _loop = Task.Run(() => AcceptLoopAsync(_cts.Token));
        }

        public string Url { get; }

        public IReadOnlyCollection<string> Payloads => _payloads;

        public static Task<LocalWebhookServer> StartAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            return Task.FromResult(new LocalWebhookServer(listener, port));
        }

        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync();
            _listener.Stop();
            try
            {
                await _loop;
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown.
            }

            _cts.Dispose();
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (SocketException)
                {
                    break;
                }

                await HandleAsync(client, ct);
            }
        }

        private async Task HandleAsync(TcpClient client, CancellationToken ct)
        {
            using (client)
            {
                await using var stream = client.GetStream();
                var buffer = new byte[16 * 1024];
                var headerEnd = -1;
                var contentLength = -1;
                var isChunked = false;
                var rawBytes = new MemoryStream();

                while (headerEnd < 0)
                {
                    var read = await stream.ReadAsync(buffer, ct);
                    if (read == 0)
                    {
                        return;
                    }

                    rawBytes.Write(buffer, 0, read);
                    var text = Encoding.ASCII.GetString(rawBytes.GetBuffer(), 0, (int)rawBytes.Length);
                    headerEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (headerEnd >= 0)
                    {
                        var headers = text[..headerEnd].Split("\r\n");
                        foreach (var header in headers)
                        {
                            if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
                                && int.TryParse(header["Content-Length:".Length..].Trim(), out var len))
                            {
                                contentLength = len;
                            }
                            else if (header.StartsWith("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase)
                                && header.Contains("chunked", StringComparison.OrdinalIgnoreCase))
                            {
                                isChunked = true;
                            }
                        }
                    }
                }

                var bodyStart = headerEnd + 4;
                string payload;
                if (isChunked)
                {
                    while (true)
                    {
                        var bodyText = Encoding.UTF8.GetString(rawBytes.GetBuffer(), bodyStart, (int)rawBytes.Length - bodyStart);
                        if (bodyText.Contains("0\r\n\r\n", StringComparison.Ordinal))
                        {
                            payload = DecodeChunked(bodyText);
                            break;
                        }

                        var read = await stream.ReadAsync(buffer, ct);
                        if (read == 0)
                        {
                            payload = DecodeChunked(bodyText);
                            break;
                        }

                        rawBytes.Write(buffer, 0, read);
                    }
                }
                else
                {
                    var expectedTotal = bodyStart + Math.Max(0, contentLength);
                    while (rawBytes.Length < expectedTotal)
                    {
                        var read = await stream.ReadAsync(buffer, ct);
                        if (read == 0)
                        {
                            break;
                        }

                        rawBytes.Write(buffer, 0, read);
                    }

                    var bodyLen = contentLength >= 0
                        ? Math.Min(contentLength, (int)rawBytes.Length - bodyStart)
                        : (int)rawBytes.Length - bodyStart;
                    payload = Encoding.UTF8.GetString(rawBytes.GetBuffer(), bodyStart, bodyLen);
                }

                _payloads.Enqueue(payload);
                var response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(response, ct);
            }
        }

        private static string DecodeChunked(string body)
        {
            var decoded = new StringBuilder();
            var index = 0;
            while (index < body.Length)
            {
                var lineEnd = body.IndexOf("\r\n", index, StringComparison.Ordinal);
                if (lineEnd < 0)
                {
                    break;
                }

                var sizeHex = body[index..lineEnd].Split(';')[0].Trim();
                if (!int.TryParse(sizeHex, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var size) || size == 0)
                {
                    break;
                }

                var dataStart = lineEnd + 2;
                if (dataStart + size > body.Length)
                {
                    decoded.Append(body[dataStart..]);
                    break;
                }

                decoded.Append(body, dataStart, size);
                index = dataStart + size + 2;
            }

            return decoded.ToString();
        }
    }
}
