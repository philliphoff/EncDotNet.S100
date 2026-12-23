using EncDotNet.S100.Addins.Protocol.Position.V1;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>
/// Checks an add-in's <c>position.provider.v1</c> service for the behaviour
/// the host relies on but the <c>.proto</c> file doesn't state.
/// </summary>
/// <remarks>
/// <para>The checks:</para>
/// <list type="bullet">
/// <item><description><c>GetCapabilities</c> says the add-in provides positions;</description></item>
/// <item><description>the first command must be <c>Subscribe</c>; anything else ends the call with <see cref="StatusCode.InvalidArgument"/>;</description></item>
/// <item><description>a status arrives before or with the first fix, fixes arrive, and each is in range and no older than the one before;</description></item>
/// <item><description><c>UpdateRequest</c> and a heartbeat don't end the call;</description></item>
/// <item><description><c>GetCurrentPosition</c> answers with a fix in range, or with <see cref="StatusCode.Unimplemented"/> so the host subscribes instead.</description></item>
/// </list>
/// </remarks>
public static class PositionProviderConformance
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
        var client = new PositionTestClient(channel);
        var run = new ConformanceRun("position.provider.v1");

        await run.CheckAsync("GetCapabilities says the add-in provides positions", async () =>
        {
            var capabilities = await client.GetCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
            return capabilities.ProvidesPosition ? null : "provides_position is false.";
        }).ConfigureAwait(false);

        await run.CheckAsync("A first command other than Subscribe ends the call with InvalidArgument", async () =>
        {
            await using var stream = client.Open();
            await stream.SendAsync(new PositionClientCommand { Heartbeat = new PositionHeartbeatCommand() }, cancellationToken).ConfigureAwait(false);
            return await ConformanceChecks.ExpectInvalidArgumentAsync(stream, options.ResponseTimeout, cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);

        var subscribe = new PositionSubscribeCommand { DesiredAccuracy = PositionAccuracyPreference.PositionAccuracyHigh };
        subscribe.Config.Add(options.Config.ToDictionary());
        await using var stream = await client.SubscribeAsync(subscribe, cancellationToken).ConfigureAwait(false);
        var events = await ConformanceChecks.ObserveAsync(stream, options, evt => evt.Fixes.Count > 0, cancellationToken).ConfigureAwait(false);

        await run.CheckAsync("A status arrives before or with the first fix", () => Task.FromResult(StatusFirst(events))).ConfigureAwait(false);
        await run.CheckAsync("Fixes arrive, in range and in order", () => Task.FromResult(CheckFixes(events, options))).ConfigureAwait(false);

        await run.CheckAsync("UpdateRequest and a heartbeat don't end the call", async () =>
        {
            await stream.SendAsync(new PositionClientCommand
            {
                UpdateRequest = new PositionUpdateRequestCommand
                {
                    DesiredAccuracy = PositionAccuracyPreference.PositionAccuracyBalanced,
                    MinUpdateIntervalMs = 1000,
                },
            }, cancellationToken).ConfigureAwait(false);
            await stream.SendAsync(new PositionClientCommand { Heartbeat = new PositionHeartbeatCommand { UnixTimeMilliseconds = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() } }, cancellationToken).ConfigureAwait(false);
            await stream.ReadForAsync(options.SettleTime, cancellationToken).ConfigureAwait(false);
            return stream.IsCompleted ? "The call ended." : null;
        }).ConfigureAwait(false);

        await run.CheckAsync("GetCurrentPosition answers with a fix, or with Unimplemented", async () =>
        {
            var request = new GetCurrentPositionRequest { TimeoutMs = (uint)options.ResponseTimeout.TotalMilliseconds };
            request.Config.Add(options.Config.ToDictionary());
            try
            {
                var response = await client.GetCurrentPositionAsync(request, cancellationToken).ConfigureAwait(false);
                return response.Fix is { } fix && !ConformanceChecks.IsValidPosition(fix.Latitude, fix.Longitude)
                    ? $"The fix {fix.Latitude}, {fix.Longitude} is out of range."
                    : null;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Unimplemented)
            {
                return null;
            }
        }).ConfigureAwait(false);

        return run.ToReport();
    }

    private static string? StatusFirst(IReadOnlyList<PositionServerEvent> events)
    {
        foreach (var evt in events)
        {
            if (evt.Status is not null)
            {
                return null;
            }

            if (evt.Fixes.Count > 0 || evt.Heading is not null)
            {
                return "A fix or heading arrived before any status.";
            }
        }

        return events.Count == 0 ? "Nothing arrived." : null;
    }

    private static string? CheckFixes(IReadOnlyList<PositionServerEvent> events, AddinConformanceOptions options)
    {
        var fixes = events.SelectMany(evt => evt.Fixes).ToList();
        if (fixes.Count == 0)
        {
            return $"No fix arrived in {options.ObserveFor + options.ResponseTimeout}. Set the conformance options' Config so that the add-in reports fixes.";
        }

        var previous = long.MinValue;
        foreach (var fix in fixes)
        {
            if (!ConformanceChecks.IsValidPosition(fix.Latitude, fix.Longitude))
            {
                return $"The fix {fix.Latitude}, {fix.Longitude} is out of range.";
            }

            if (!Enum.IsDefined(fix.Quality))
            {
                return $"The quality {(int)fix.Quality} isn't defined.";
            }

            if (fix.TimestampUnixMs < previous)
            {
                return "A fix is older than the one before it.";
            }

            previous = fix.TimestampUnixMs;
        }

        return null;
    }
}
