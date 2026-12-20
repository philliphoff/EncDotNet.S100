using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using Grpc.Core;

namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>Checks an add-in's <c>AddinHost</c> lifecycle service.</summary>
public static class AddinLifecycleConformance
{
    /// <summary>
    /// Checks <c>GetManifest</c>, <c>ValidateConfig</c> and <c>CheckHealth</c>.
    /// It doesn't call <c>Shutdown</c>, which would stop the add-in.
    /// </summary>
    /// <param name="channel">The channel to the add-in.</param>
    /// <param name="config">Values for the add-in's required options without defaults; <c>null</c> for none.</param>
    /// <param name="cancellationToken">Stops the checks.</param>
    /// <returns>The report.</returns>
    public static async Task<AddinConformanceReport> RunAsync(
        ChannelBase channel,
        IReadOnlyDictionary<string, string>? config = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var client = new AddinHost.AddinHostClient(channel);
        var run = new ConformanceRun("AddinHost");
        AddinManifest? manifest = null;

        await run.CheckAsync("GetManifest answers with a valid identity", async () =>
        {
            manifest = await client.GetManifestAsync(new GetManifestRequest(), cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!AddinIdentifiers.IsValid(manifest.Id))
            {
                return $"The id '{manifest.Id}' isn't valid: use letters, digits, '.', '-' and '_', starting with a letter or digit.";
            }

            return string.IsNullOrWhiteSpace(manifest.Version) ? "The version is empty." : null;
        }).ConfigureAwait(false);

        await run.CheckAsync("The manifest gives the current protocol version", () => Task.FromResult(
            manifest is null ? "There's no manifest."
            : manifest.ProtocolVersion == AddinCapabilities.CurrentProtocolVersion ? null
            : $"It gives {manifest.ProtocolVersion}; the host speaks {AddinCapabilities.CurrentProtocolVersion}.")).ConfigureAwait(false);

        await run.CheckAsync("The manifest lists each capability once", () => Task.FromResult(
            manifest is null ? "There's no manifest."
            : manifest.Capabilities.Count == 0 ? "It lists no capability."
            : manifest.Capabilities.Distinct(StringComparer.Ordinal).Count() != manifest.Capabilities.Count ? "It lists a capability more than once."
            : null)).ConfigureAwait(false);

        await run.CheckAsync("Option names are unique and defaults are for declared options", () =>
        {
            if (manifest is null)
            {
                return Task.FromResult<string?>("There's no manifest.");
            }

            var names = manifest.Options.Select(option => option.Name).ToList();
            if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count)
            {
                return Task.FromResult<string?>("Two options have the same name.");
            }

            var stray = manifest.DefaultOptions.Keys.FirstOrDefault(key => !names.Contains(key, StringComparer.Ordinal));
            return Task.FromResult(stray is null ? null : $"There's a default for '{stray}', which isn't an option.");
        }).ConfigureAwait(false);

        await run.CheckAsync("ValidateConfig accepts the defaults", async () =>
        {
            if (manifest is null)
            {
                return "There's no manifest.";
            }

            var request = new ValidateConfigRequest();
            request.Config.Add(manifest.DefaultOptions);
            foreach (var (key, value) in config ?? new Dictionary<string, string>())
            {
                request.Config[key] = value;
            }

            var response = await client.ValidateConfigAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
            return response.IsValid ? null : $"It refused them: {string.Join(" ", response.Errors)}";
        }).ConfigureAwait(false);

        await run.CheckAsync("CheckHealth answers with a status", async () =>
        {
            var health = await client.CheckHealthAsync(new CheckHealthRequest(), cancellationToken: cancellationToken).ConfigureAwait(false);
            return health.Status == ServingStatus.Unknown ? "The status is unknown." : null;
        }).ConfigureAwait(false);

        return run.ToReport();
    }
}
