using System.ComponentModel;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines.Query;

namespace EncDotNet.S100.Mcp.Tools.Mutable;

/// <summary>Request payload for <see cref="SetCatalogueVersionTool"/>.</summary>
public sealed record SetCatalogueVersionRequest(
    [property: Description("Which bundled catalogue edition draws the product's charts: 'latest', 'match' or a bundled version such as '2.0.0'.")] string CatalogueVersion,
    [property: Description("The product whose catalogue edition is set; defaults to 'S-101'.")] string? Spec = null);

/// <summary>Result payload for <see cref="SetCatalogueVersionTool"/>.</summary>
public sealed record SetCatalogueVersionResult(
    [property: Description("The product whose catalogue edition was set.")] string Spec,
    [property: Description("The value now applied: 'latest', 'match' or a version.")] string CatalogueVersion,
    [property: Description("The value applied before this call; equal to CatalogueVersion when the call was a no-op.")] string Previous,
    [property: Description("The bundled catalogue versions, newest first.")] IReadOnlyList<string> Bundled,
    [property: Description("The product's open charts and the edition that now draws each.")] IReadOnlyList<CatalogueEditionInUse> Datasets);

/// <summary>
/// Mutating tool that sets which bundled catalogue edition draws a product's
/// charts (design note <c>catalogue-versions-ux.md</c> §6): <c>latest</c>
/// (older charts converted forward), <c>match</c> (each chart's own
/// major.minor) or a pinned bundled version. The values are those of
/// <c>s100 --catalogue-version</c> and the viewer's Edition setting.
/// </summary>
public sealed class SetCatalogueVersionTool
{
    /// <summary>The MCP tool name as exposed to clients.</summary>
    public const string Name = "set_catalogue_version";

    private const string DefaultSpec = "S-101";

    private readonly ICapabilityAccessor<ICatalogueEditionController> _editions;

    /// <summary>Creates the tool bound to a catalogue-edition controller accessor.</summary>
    /// <param name="editions">The host's catalogue edition controller.</param>
    public SetCatalogueVersionTool(ICapabilityAccessor<ICatalogueEditionController> editions)
    {
        ArgumentNullException.ThrowIfNull(editions);
        _editions = editions;
    }

    /// <summary>
    /// Sets the product's policy and redraws its open charts. Idempotent.
    /// Returns the previous value and the edition that now draws each chart.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="ct">Cancels the redraw.</param>
    /// <returns>The result, or an error naming the accepted values.</returns>
    public async Task<ToolResult<SetCatalogueVersionResult>> InvokeAsync(
        SetCatalogueVersionRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var controller = _editions.Current;
        if (controller is null)
        {
            return ToolResult<SetCatalogueVersionResult>.Err(
                new HostNotReady("the catalogue edition controller is not attached yet"));
        }

        var rawSpec = string.IsNullOrWhiteSpace(request.Spec) ? DefaultSpec : request.Spec.Trim();
        var spec = SpecName.TryNormalize(rawSpec, out var normalized) ? normalized : rawSpec;
        if (!controller.VersionedProducts.Contains(spec, StringComparer.Ordinal))
        {
            var versioned = controller.VersionedProducts.Count == 0
                ? "none is"
                : string.Join(", ", controller.VersionedProducts.Select(p => $"'{p}'")) + (controller.VersionedProducts.Count == 1 ? " is" : " are");
            return ToolResult<SetCatalogueVersionResult>.Err(new InvalidArgument(
                "spec", $"'{rawSpec}' has one bundled catalogue edition; of the products, {versioned} bundled at several"));
        }

        var bundled = controller.GetBundledVersions(spec).OrderDescending().ToList();
        var accepted = $"use 'latest', 'match' or a bundled version: {string.Join(", ", bundled)}";
        if (!CatalogueEditionPolicy.TryParse(request.CatalogueVersion, out var policy))
        {
            return ToolResult<SetCatalogueVersionResult>.Err(new InvalidArgument(
                "catalogueVersion", $"value '{request.CatalogueVersion}' isn't one of those; {accepted}"));
        }

        if (policy.PinnedVersion is { } pinned && !bundled.Contains(pinned))
        {
            return ToolResult<SetCatalogueVersionResult>.Err(new InvalidArgument(
                "catalogueVersion", $"{spec} {pinned} isn't bundled; {accepted}"));
        }

        var previous = controller.GetPolicy(spec);
        var datasets = await controller.SetPolicyAsync(spec, policy, ct).ConfigureAwait(false);
        return ToolResult<SetCatalogueVersionResult>.Ok(new SetCatalogueVersionResult(
            spec, policy.ToString(), previous.ToString(), [.. bundled.Select(v => v.ToString())], datasets));
    }
}
