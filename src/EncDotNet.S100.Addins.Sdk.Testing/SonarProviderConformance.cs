using EncDotNet.S100.Addins.Protocol.Sonar.V1;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>
/// Checks an add-in's <c>sonar.provider.v1</c> service for the behaviour the
/// host relies on but the <c>.proto</c> file doesn't state.
/// </summary>
/// <remarks>
/// <para>The checks:</para>
/// <list type="bullet">
/// <item><description><c>GetCapabilities</c> answers without options and names the sonar;</description></item>
/// <item><description>the first message of <c>Stream</c> carries a status;</description></item>
/// <item><description>pings arrive, unless the status is an error;</description></item>
/// <item><description>each ping's range and sector are in range, and its arrays are the same length or, for the optional ones, empty.</description></item>
/// </list>
/// </remarks>
public static class SonarProviderConformance
{
    /// <summary>Runs the checks.</summary>
    /// <param name="channel">The channel to the add-in.</param>
    /// <param name="options">How to talk to the add-in; the defaults when <c>null</c>.</param>
    /// <param name="cancellationToken">Stops the checks.</param>
    /// <returns>The report.</returns>
    public static async Task<AddinConformanceReport> RunAsync(
        ChannelBase channel,
        AddinConformanceOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(channel);
        options ??= new AddinConformanceOptions();
        var client = new SonarTestClient(channel);
        var run = new ConformanceRun("sonar.provider.v1");

        await run.CheckAsync("GetCapabilities answers without options and names the sonar", async () =>
        {
            var capabilities = await client.GetCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(capabilities.Model) ? "The model is empty." : null;
        }).ConfigureAwait(false);

        var request = new SonarSubscribeRequest();
        request.Config.Add(options.Config.ToDictionary());
        await using var stream = client.Subscribe(request);
        SonarServerEvent? first = null;
        await run.CheckAsync("The first message carries a status", async () =>
        {
            first = await stream.NextAsync(options.ResponseTimeout, cancellationToken).ConfigureAwait(false);
            return first switch
            {
                null => $"Nothing arrived in {options.ResponseTimeout}.",
                { Status: null } => "The first message has no status.",
                _ => null,
            };
        }).ConfigureAwait(false);

        static bool HasPingsOrFailed(SonarServerEvent evt) => evt.Pings.Count > 0 || evt.Status is { State: SonarStreamState.Error };
        var events = first is not null && HasPingsOrFailed(first)
            ? await stream.ReadForAsync(options.ObserveFor, cancellationToken).ConfigureAwait(false)
            : await ConformanceChecks.ObserveAsync(stream, options, HasPingsOrFailed, cancellationToken).ConfigureAwait(false);
        var all = first is null ? events : [first, .. events];
        var pings = all.SelectMany(evt => evt.Pings).ToList();
        var failed = all.LastOrDefault(evt => evt.Status is not null)?.Status is { State: SonarStreamState.Error };

        await run.CheckAsync("Pings arrive, unless the status is an error", () => Task.FromResult(
            pings.Count > 0 || failed ? null
            : $"No ping arrived in {options.ObserveFor + options.ResponseTimeout}. Set the conformance options' Config so that the add-in pings often.")).ConfigureAwait(false);

        await run.CheckAsync("Each ping is well formed", () =>
        {
            foreach (var ping in pings)
            {
                if (CheckPing(ping) is { } problem)
                {
                    return Task.FromResult<string?>(problem);
                }
            }

            return Task.FromResult<string?>(null);
        }).ConfigureAwait(false);

        return run.ToReport();
    }

    private static string? CheckPing(SonarPingProto ping)
    {
        if (!(ping.MaxRangeMetres > 0))
        {
            return $"max_range_metres is {ping.MaxRangeMetres}; it must be more than 0.";
        }

        if (!(ping.SectorWidthDeg > 0 && ping.SectorWidthDeg <= 360))
        {
            return $"sector_width_deg is {ping.SectorWidthDeg}; it must be more than 0 and at most 360.";
        }

        var count = ping.ForwardMetres.Count;
        if (ping.StarboardMetres.Count != count || ping.DepthMetres.Count != count)
        {
            return "forward_metres, starboard_metres and depth_metres have different lengths.";
        }

        if (ping.UncertaintyMetres.Count is not 0 && ping.UncertaintyMetres.Count != count)
        {
            return "uncertainty_metres is neither empty nor as long as depth_metres.";
        }

        if (ping.Confidence.Count is not 0 && ping.Confidence.Count != count)
        {
            return "confidence is neither empty nor as long as depth_metres.";
        }

        if (ping.IsInWaterTarget.Count is not 0 && ping.IsInWaterTarget.Count != count)
        {
            return "is_in_water_target is neither empty nor as long as depth_metres.";
        }

        return ping.TimestampUnixUs <= 0 ? "timestamp_unix_us isn't set." : null;
    }
}
