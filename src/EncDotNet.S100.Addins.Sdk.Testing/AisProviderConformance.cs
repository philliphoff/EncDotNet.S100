using EncDotNet.S100.Addins.Protocol.Ais.V1;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>
/// Checks an add-in's <c>ais.provider.v1</c> service for the behaviour the
/// host relies on but the <c>.proto</c> file doesn't state.
/// </summary>
/// <remarks>
/// <para>The checks:</para>
/// <list type="bullet">
/// <item><description>the first command must be <c>Subscribe</c>; anything else ends the call with <see cref="StatusCode.InvalidArgument"/>;</description></item>
/// <item><description>a status arrives before or with the first reports;</description></item>
/// <item><description>reports respect the areas and MMSIs of <c>Subscribe</c>, and of <c>UpdateArea</c> and <c>UpdateMmsis</c> once they've had time to take effect;</description></item>
/// <item><description>an add-in that receives only <c>area</c>, as an older host sends, treats it as one area;</description></item>
/// <item><description>no positions arrive when <c>include_positions</c> is false;</description></item>
/// <item><description>a heartbeat doesn't end the call.</description></item>
/// </list>
/// <para>
/// The add-in must report positions within <see cref="AddinConformanceOptions.ObserveFor"/>.
/// The suite picks a target it reports and builds its areas and MMSIs around it.
/// </para>
/// </remarks>
public static class AisProviderConformance
{
    private const double BoxHalfSize = 0.1;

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
        var client = new AisTestClient(channel);
        var run = new ConformanceRun("ais.provider.v1");

        await run.CheckAsync("GetCapabilities answers", async () =>
        {
            await client.GetCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }).ConfigureAwait(false);

        await run.CheckAsync("A first command other than Subscribe ends the call with InvalidArgument", async () =>
        {
            await using var stream = client.Open();
            await stream.SendAsync(new AisClientCommand { Heartbeat = new AisHeartbeatCommand() }, cancellationToken).ConfigureAwait(false);
            return await ConformanceChecks.ExpectInvalidArgumentAsync(stream, options.ResponseTimeout, cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);

        AisPositionReportProto? target = null;
        await using (var stream = await client.SubscribeAsync(Subscribe(options), cancellationToken).ConfigureAwait(false))
        {
            var batches = await stream.ReadForAsync(options.ObserveFor, cancellationToken).ConfigureAwait(false);
            target = batches.SelectMany(batch => batch.Positions).FirstOrDefault();

            await run.CheckAsync("A status arrives before or with the first reports", () => Task.FromResult(StatusFirst(batches))).ConfigureAwait(false);
            await run.CheckAsync("Positions arrive", () => Task.FromResult(target is null
                ? $"No position arrived in {options.ObserveFor}. Set the conformance options' Config so that the add-in reports positions."
                : null)).ConfigureAwait(false);

            if (target is not null)
            {
                var box = BoxAround(target);
                await run.CheckAsync("UpdateArea replaces the areas", async () =>
                {
                    await stream.SendAsync(new AisClientCommand { UpdateArea = new AisUpdateAreaCommand { Area = box, Areas = { box } } }, cancellationToken).ConfigureAwait(false);
                    var after = await SettleAndReadAsync(stream, options, cancellationToken).ConfigureAwait(false);
                    return OutsideAreas(after, [box]);
                }).ConfigureAwait(false);

                await run.CheckAsync("UpdateMmsis replaces the MMSIs", async () =>
                {
                    await stream.SendAsync(new AisClientCommand { UpdateArea = new AisUpdateAreaCommand() }, cancellationToken).ConfigureAwait(false);
                    await stream.SendAsync(new AisClientCommand { UpdateMmsis = new AisUpdateMmsisCommand { Mmsis = { target.Mmsi } } }, cancellationToken).ConfigureAwait(false);
                    var after = await SettleAndReadAsync(stream, options, cancellationToken).ConfigureAwait(false);
                    return OtherMmsis(after, target.Mmsi);
                }).ConfigureAwait(false);

                await run.CheckAsync("A heartbeat doesn't end the call", async () =>
                {
                    await stream.SendAsync(new AisClientCommand { Heartbeat = new AisHeartbeatCommand { UnixTimeMilliseconds = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() } }, cancellationToken).ConfigureAwait(false);
                    await stream.ReadForAsync(options.SettleTime, cancellationToken).ConfigureAwait(false);
                    return stream.IsCompleted ? "The call ended." : null;
                }).ConfigureAwait(false);
            }
        }

        if (target is null)
        {
            foreach (var name in new[] { "Subscribe's areas are respected", "Subscribe's area alone is treated as one area", "Subscribe's MMSIs are respected", "No positions arrive when they aren't asked for" })
            {
                run.Skip(name, "Not checked: no position arrived to build the filter around.");
            }

            return run.ToReport();
        }

        var area = BoxAround(target);
        await run.CheckAsync("Subscribe's areas are respected", async () =>
        {
            var subscribe = Subscribe(options);
            subscribe.Areas.Add(area);
            subscribe.Area = area;
            return OutsideAreas(await ReadAsync(client, subscribe, options, cancellationToken).ConfigureAwait(false), [area]);
        }).ConfigureAwait(false);

        await run.CheckAsync("Subscribe's area alone is treated as one area", async () =>
        {
            var subscribe = Subscribe(options);
            subscribe.Area = area;
            return OutsideAreas(await ReadAsync(client, subscribe, options, cancellationToken).ConfigureAwait(false), [area]);
        }).ConfigureAwait(false);

        await run.CheckAsync("Subscribe's MMSIs are respected", async () =>
        {
            var subscribe = Subscribe(options);
            subscribe.Mmsis.Add(target.Mmsi);
            return OtherMmsis(await ReadAsync(client, subscribe, options, cancellationToken).ConfigureAwait(false), target.Mmsi);
        }).ConfigureAwait(false);

        await run.CheckAsync("No positions arrive when they aren't asked for", async () =>
        {
            var subscribe = Subscribe(options);
            subscribe.IncludePositions = false;
            var batches = await ReadAsync(client, subscribe, options, cancellationToken).ConfigureAwait(false);
            var count = batches.Sum(batch => batch.Positions.Count);
            return count == 0 ? null : $"{count} positions arrived.";
        }).ConfigureAwait(false);

        return run.ToReport();
    }

    private static AisSubscribeCommand Subscribe(AddinConformanceOptions options)
    {
        var subscribe = new AisSubscribeCommand { IncludePositions = true, IncludeStatic = true };
        subscribe.Config.Add(options.Config.ToDictionary());
        return subscribe;
    }

    private static async Task<IReadOnlyList<AisServerBatch>> ReadAsync(
        AisTestClient client,
        AisSubscribeCommand subscribe,
        AddinConformanceOptions options,
        CancellationToken cancellationToken)
    {
        await using var stream = await client.SubscribeAsync(subscribe, cancellationToken).ConfigureAwait(false);
        return await stream.ReadForAsync(options.ObserveFor, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<AisServerBatch>> SettleAndReadAsync(
        AddinTestStream<AisServerBatch> stream,
        AddinConformanceOptions options,
        CancellationToken cancellationToken)
    {
        await stream.ReadForAsync(options.SettleTime, cancellationToken).ConfigureAwait(false);
        return await stream.ReadForAsync(options.ObserveFor, cancellationToken).ConfigureAwait(false);
    }

    private static string? StatusFirst(IReadOnlyList<AisServerBatch> batches)
    {
        foreach (var batch in batches)
        {
            if (batch.Status is not null)
            {
                return null;
            }

            if (batch.Positions.Count + batch.StaticData.Count + batch.LostTargets.Count > 0)
            {
                return "Reports arrived before any status.";
            }
        }

        return batches.Count == 0 ? "Nothing arrived." : null;
    }

    private static string? OutsideAreas(IReadOnlyList<AisServerBatch> batches, IReadOnlyList<GeoBoundingBox> areas)
    {
        var outside = batches.SelectMany(batch => batch.Positions)
            .FirstOrDefault(p => !areas.Any(a => p.Latitude >= a.SouthLatitude && p.Latitude <= a.NorthLatitude
                && p.Longitude >= a.WestLongitude && p.Longitude <= a.EastLongitude));
        return outside is null ? null : $"MMSI {outside.Mmsi} was reported at {outside.Latitude}, {outside.Longitude}, outside the areas.";
    }

    private static string? OtherMmsis(IReadOnlyList<AisServerBatch> batches, uint mmsi)
    {
        var other = batches.SelectMany(batch => batch.Positions.Select(p => p.Mmsi)
                .Concat(batch.StaticData.Select(s => s.Mmsi))
                .Concat(batch.LostTargets.Select(l => l.Mmsi)))
            .FirstOrDefault(m => m != mmsi);
        return other == 0 ? null : $"MMSI {other} was reported; only {mmsi} was asked for.";
    }

    private static GeoBoundingBox BoxAround(AisPositionReportProto position) => AisTestClient.Box(
        Math.Max(-90, position.Latitude - BoxHalfSize),
        Math.Max(-180, position.Longitude - BoxHalfSize),
        Math.Min(90, position.Latitude + BoxHalfSize),
        Math.Min(180, position.Longitude + BoxHalfSize));
}
