using EncDotNet.S100.Addins.Protocol.Alerts.V1;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>
/// Checks an add-in's <c>alerts.provider.v1</c> service for the behaviour the
/// host relies on but the <c>.proto</c> file doesn't state.
/// </summary>
/// <remarks>
/// <para>The checks:</para>
/// <list type="bullet">
/// <item><description>a call whose first command isn't <c>subscribe</c> ends with <c>INVALID_ARGUMENT</c>;</description></item>
/// <item><description>the first message of <c>Stream</c> carries a status;</description></item>
/// <item><description>each alert raised has an id of at most 128 characters, a severity, a title of at most 120 characters, text of at most 1000, and a position in range or none;</description></item>
/// <item><description>an event raises or clears an id at most once, and clears only ids raised;</description></item>
/// <item><description>acknowledging an alert, or an id the add-in doesn't know, doesn't end the call.</description></item>
/// </list>
/// <para>
/// An add-in that raises nothing on its own passes, but checks less: set the
/// options' <see cref="AddinConformanceOptions.Config"/>, or the
/// <see cref="FakeHostServices"/> it reads, so that it raises an alert.
/// </para>
/// </remarks>
public static class AlertsProviderConformance
{
    /// <summary>The longest id.</summary>
    private const int MaxIdLength = 128;

    /// <summary>The longest title.</summary>
    private const int MaxTitleLength = 120;

    /// <summary>The longest text.</summary>
    private const int MaxTextLength = 1000;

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
        var client = new AlertsTestClient(channel);
        var run = new ConformanceRun("alerts.provider.v1");

        await run.CheckAsync("A call that doesn't subscribe first ends with INVALID_ARGUMENT", async () =>
        {
            await using var stream = client.Open();
            await AlertsTestClient.AcknowledgeAsync(stream, "none", cancellationToken).ConfigureAwait(false);
            return await ConformanceChecks.ExpectInvalidArgumentAsync(stream, options.ResponseTimeout, cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);

        await using var stream = await client.SubscribeAsync(options.Config, cancellationToken).ConfigureAwait(false);
        AlertsServerEvent? first = null;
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

        var events = await stream.ReadForAsync(options.ObserveFor, cancellationToken).ConfigureAwait(false);
        List<AlertsServerEvent> all = first is null ? [.. events] : [first, .. events];

        await run.CheckAsync("Each alert is well formed", () =>
            Task.FromResult(all.SelectMany(evt => evt.Raised).Select(CheckAlert).FirstOrDefault(problem => problem is not null))).ConfigureAwait(false);

        await run.CheckAsync("Each event raises or clears an id once, and clears only ids raised", () =>
            Task.FromResult(CheckSequence(all))).ConfigureAwait(false);

        await run.CheckAsync("Acknowledging doesn't end the call", async () =>
        {
            var raised = all.SelectMany(evt => evt.Raised).Select(alert => alert.Id).LastOrDefault();
            await AlertsTestClient.AcknowledgeAsync(stream, raised ?? "conformance.unknown", cancellationToken).ConfigureAwait(false);
            await AlertsTestClient.AcknowledgeAsync(stream, "conformance.unknown", cancellationToken).ConfigureAwait(false);
            try
            {
                await stream.ReadForAsync(options.SettleTime, cancellationToken).ConfigureAwait(false);
            }
            catch (RpcException ex)
            {
                return $"The call ended with {ex.StatusCode}: {ex.Status.Detail}";
            }

            return stream.IsCompleted ? "The call ended." : null;
        }).ConfigureAwait(false);

        return run.ToReport();
    }

    private static string? CheckAlert(Alert alert)
    {
        if (alert.Id.Length is 0 or > MaxIdLength)
        {
            return $"An alert's id has {alert.Id.Length} characters; it must have from 1 to {MaxIdLength}.";
        }

        if (alert.Severity is not (AlertSeverity.Alarm or AlertSeverity.Warning or AlertSeverity.Caution))
        {
            return $"Alert '{alert.Id}' has severity {alert.Severity}.";
        }

        if (string.IsNullOrWhiteSpace(alert.Title) || alert.Title.Length > MaxTitleLength)
        {
            return $"Alert '{alert.Id}' has a title of {alert.Title.Length} characters; it must have from 1 to {MaxTitleLength}.";
        }

        if (alert.Text.Length > MaxTextLength)
        {
            return $"Alert '{alert.Id}' has text of {alert.Text.Length} characters; it must have at most {MaxTextLength}.";
        }

        if (alert.HasLatitude != alert.HasLongitude)
        {
            return $"Alert '{alert.Id}' has a latitude or a longitude, but not both.";
        }

        return alert.HasLatitude && !ConformanceChecks.IsValidPosition(alert.Latitude, alert.Longitude)
            ? $"Alert '{alert.Id}' is at {alert.Latitude}, {alert.Longitude}, out of range."
            : null;
    }

    private static string? CheckSequence(IEnumerable<AlertsServerEvent> events)
    {
        var raised = new HashSet<string>(StringComparer.Ordinal);
        foreach (var evt in events)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in evt.Cleared)
            {
                if (!seen.Add(id))
                {
                    return $"One event clears '{id}' twice.";
                }

                if (!raised.Remove(id))
                {
                    return $"'{id}' is cleared but wasn't raised.";
                }
            }

            foreach (var alert in evt.Raised)
            {
                if (!seen.Add(alert.Id))
                {
                    return $"One event raises or clears '{alert.Id}' twice.";
                }

                raised.Add(alert.Id);
            }
        }

        return null;
    }
}
