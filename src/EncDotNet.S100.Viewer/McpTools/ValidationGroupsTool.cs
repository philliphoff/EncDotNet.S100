using System.ComponentModel;
using EncDotNet.S100.Datasets.Pipelines.Catalog;
using EncDotNet.S100.Datasets.Pipelines.Query;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.ViewModels.Validation;

namespace EncDotNet.S100.Viewer.McpTools;

/// <summary>Request for <see cref="GetValidationGroupsTool"/>.</summary>
/// <param name="DatasetId">The dataset, or null for the selected one.</param>
/// <param name="Search">A Validation tab search: text and <c>rule:</c>, <c>class:</c>, <c>attribute:</c> tokens, with <c>-</c> to hide.</param>
/// <param name="Severities">The severities to include; null or empty for all.</param>
/// <param name="IncludeFindings">Whether to list each group's findings.</param>
/// <param name="MaxFindingsPerGroup">The most findings to list per group.</param>
internal sealed record GetValidationGroupsRequest(
    string? DatasetId,
    string? Search,
    IReadOnlyList<string>? Severities,
    bool IncludeFindings,
    int? MaxFindingsPerGroup);

/// <summary>Result of get_validation_groups.</summary>
[Description("A dataset's validation findings grouped as the Validation tab groups them.")]
internal sealed record ValidationGroupsDto(
    [property: Description("The dataset id.")] string DatasetId,
    [property: Description("The product specification, e.g. 'S-57'.")] string Spec,
    [property: Description("'ready', 'no_rule_pack', 'not_loaded', 'checking' or 'failed', as select_dataset reports it.")] string State,
    [property: Description("The inspector's Validation line, or null when not loaded.")] string? Message,
    [property: Description("All findings, before the search and severities.")] int Total,
    [property: Description("Findings that pass the search and severities.")] int Shown,
    [property: Description("Groups (kinds of finding) in the dataset, before the search and severities.")] int TotalGroups,
    [property: Description("The groups with findings that pass, in the tab's order: Critical, Error, Warning, Info, then expected; then larger groups first.")] IReadOnlyList<ValidationGroupDto> Groups);

/// <summary>One kind of finding: the same rule, severity, expected-by clause, object class and attribute.</summary>
[Description("One kind of finding: the same rule, severity, expected-by clause, object class and attribute.")]
internal sealed record ValidationGroupDto(
    [property: Description("The rule id, e.g. 'S58-507'.")] string RuleId,
    [property: Description("'critical', 'error', 'warning', 'info' or 'expected'.")] string Severity,
    [property: Description("The clause that says to expect these findings, or null.")] string? ExpectedBy,
    [property: Description("The object class or feature type, or null.")] string? FeatureType,
    [property: Description("The attribute, or null.")] string? Attribute,
    [property: Description("The row's title: the rule's description, or 'For example: ' and a finding's message.")] string Title,
    [property: Description("The rule's description, or null when it has none.")] string? Description,
    [property: Description("The published check the rule implements, with its clause, or null.")] string? Check,
    [property: Description("Findings in the group.")] int Count,
    [property: Description("Findings in the group that pass the search and severities.")] int Shown,
    [property: Description("Passing findings with a location (a map marker).")] int Located,
    [property: Description("The passing findings, up to maxFindingsPerGroup; null unless includeFindings.")] IReadOnlyList<ValidationFindingDto>? Findings);

/// <summary>One finding in a group.</summary>
[Description("One validation finding.")]
internal sealed record ValidationFindingDto(
    [property: Description("The message.")] string Message,
    [property: Description("The feature it's about (FOID or HDF5 path), or null.")] string? FeatureId,
    [property: Description("Latitude of its point, or its box's centre; null without a location.")] double? Latitude,
    [property: Description("Longitude of its point, or its box's centre; null without a location.")] double? Longitude);

/// <summary>
/// Lists a dataset's validation findings grouped as the Validation tab groups
/// them (MCP <c>get_validation_groups</c>, validation-findings-ux D22). Reads
/// only: it doesn't change the tab or the selection.
/// </summary>
internal sealed class GetValidationGroupsTool(IViewerDatasetStateController datasets)
{
    /// <summary>The MCP tool name.</summary>
    public const string Name = "get_validation_groups";

    /// <summary>Default for <see cref="GetValidationGroupsRequest.MaxFindingsPerGroup"/>.</summary>
    internal const int DefaultMaxFindingsPerGroup = 20;

    /// <summary>Largest accepted <see cref="GetValidationGroupsRequest.MaxFindingsPerGroup"/>.</summary>
    internal const int MaxFindingsPerGroupLimit = 500;

    private readonly IViewerDatasetStateController _datasets = datasets ?? throw new ArgumentNullException(nameof(datasets));

    /// <summary>Applies the request.</summary>
    public async Task<ToolResult<ValidationGroupsDto>> InvokeAsync(GetValidationGroupsRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        HashSet<ValidationSeverityKind>? kinds = null;
        foreach (var name in request.Severities ?? [])
        {
            if (ParseSeverity(name) is not { } kind)
                return ToolResult<ValidationGroupsDto>.Err(new InvalidArgument("severities", $"unknown severity '{name}'; expected 'critical', 'error', 'warning', 'info' or 'expected'"));
            (kinds ??= []).Add(kind);
        }
        var max = request.MaxFindingsPerGroup ?? DefaultMaxFindingsPerGroup;
        if (max is < 1 or > MaxFindingsPerGroupLimit)
            return ToolResult<ValidationGroupsDto>.Err(new InvalidArgument("maxFindingsPerGroup", $"expected 1–{MaxFindingsPerGroupLimit}"));

        var id = string.IsNullOrWhiteSpace(request.DatasetId) ? null : request.DatasetId.Trim();
        var snapshot = await _datasets.GetValidationAsync(id, ct).ConfigureAwait(false);
        if (snapshot is null)
        {
            return id is null
                ? ToolResult<ValidationGroupsDto>.Err(new InvalidArgument("datasetId", "no dataset is selected; pass a datasetId from list_datasets"))
                : ToolResult<ValidationGroupsDto>.Err(new DatasetNotFound(new DatasetId(id)));
        }
        return ToolResult<ValidationGroupsDto>.Ok(Build(snapshot, ValidationSearchQuery.Parse(request.Search), kinds, request.IncludeFindings, max));
    }

    /// <summary>Groups and filters <paramref name="snapshot"/>'s findings as the tab does.</summary>
    internal static ValidationGroupsDto Build(
        DatasetValidationSnapshot snapshot,
        ValidationSearchQuery query,
        IReadOnlySet<ValidationSeverityKind>? kinds,
        bool includeFindings,
        int maxFindingsPerGroup)
    {
        var groups = ValidationGroup.Build(snapshot.Findings, snapshot.Rules);
        List<ValidationGroupDto> shown = [];
        var shownFindings = 0;
        foreach (var group in groups)
        {
            if (kinds is not null && !kinds.Contains(group.Kind))
                continue;
            var visible = query.IsEmpty
                ? group.Findings
                : group.Findings.Where(f => query.Matches(f.Finding, group.Title)).ToArray();
            if (visible.Count == 0)
                continue;
            shownFindings += visible.Count;
            shown.Add(new ValidationGroupDto(
                group.Key.RuleId,
                group.Kind.ToString().ToLowerInvariant(),
                group.Key.ExpectedBy,
                group.Key.FeatureType,
                group.Key.Attribute,
                group.Title,
                group.Description,
                group.Rule?.SourceCheck is { } check
                    ? check.Clause is { Length: > 0 } clause ? $"{check}, {clause}" : check.ToString()
                    : null,
                group.Findings.Count,
                visible.Count,
                visible.Count(f => f.HasSpatialLocation),
                includeFindings ? visible.Take(maxFindingsPerGroup).Select(ToDto).ToArray() : null));
        }
        return new ValidationGroupsDto(
            snapshot.Id,
            snapshot.Spec,
            SelectDatasetTool.StateName(snapshot.State),
            snapshot.Message,
            snapshot.Findings.Count,
            shownFindings,
            groups.Count,
            shown);
    }

    private static ValidationFindingDto ToDto(EncDotNet.S100.Viewer.ViewModels.ValidationFindingViewModel finding)
    {
        var position = ValidationCopyText.PositionOf(finding.Finding);
        return new ValidationFindingDto(finding.Finding.Message, finding.Finding.RelatedFeatureId, position?.Latitude, position?.Longitude);
    }

    /// <summary>Parses a severity name (any casing), or null.</summary>
    internal static ValidationSeverityKind? ParseSeverity(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "critical" => ValidationSeverityKind.Critical,
        "error" => ValidationSeverityKind.Error,
        "warning" => ValidationSeverityKind.Warning,
        "info" => ValidationSeverityKind.Info,
        "expected" => ValidationSeverityKind.Expected,
        _ => null,
    };
}
