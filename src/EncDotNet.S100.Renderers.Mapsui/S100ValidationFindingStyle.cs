using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Renderers.Mapsui;

/// <summary>
/// Appearance for the reusable <see cref="S100ValidationFindingLayer"/>: the
/// per-severity accent colours plus the marker/outline weights used to plot a
/// dataset's spatially-located validation findings.
/// </summary>
/// <remarks>
/// Renderer-neutral and free of any application chrome or chart-palette coupling —
/// a host may re-theme it to match its own severity styling. The defaults mirror
/// the Viewer's validation badge palette (declared in
/// <c>Views/DatasetsView.axaml</c>): a dark red <c>#750B1C</c> critical, a red
/// <c>#D13438</c> error, an amber <c>#CA5010</c> warning, a blue <c>#007ACC</c>
/// info, a grey <c>#8A8886</c> expected finding, a white halo around point
/// markers, and a translucent (alpha 64, ~25%) severity-coloured fill inside a
/// bounding-box outline — so an application that adopts the reusable layer keeps a
/// familiar appearance without configuring anything.
/// </remarks>
public sealed record S100ValidationFindingStyle
{
    /// <summary>Accent colour (RGB bytes) for <see cref="ValidationSeverity.Critical"/> findings.</summary>
    public (byte R, byte G, byte B) CriticalColor { get; init; } = (0x75, 0x0B, 0x1C);

    /// <summary>Accent colour (RGB bytes) for <see cref="ValidationSeverity.Error"/> findings.</summary>
    public (byte R, byte G, byte B) ErrorColor { get; init; } = (0xD1, 0x34, 0x38);

    /// <summary>Accent colour (RGB bytes) for <see cref="ValidationSeverity.Warning"/> findings.</summary>
    public (byte R, byte G, byte B) WarningColor { get; init; } = (0xCA, 0x50, 0x10);

    /// <summary>Accent colour (RGB bytes) for <see cref="ValidationSeverity.Info"/> findings.</summary>
    public (byte R, byte G, byte B) InfoColor { get; init; } = (0x00, 0x7A, 0xCC);

    /// <summary>
    /// Accent colour (RGB bytes) for expected findings
    /// (<see cref="ValidationFinding.ExpectedBy"/>), whatever their severity.
    /// </summary>
    public (byte R, byte G, byte B) ExpectedColor { get; init; } = (0x8A, 0x88, 0x86);

    /// <summary>Halo/outline colour (RGB bytes) drawn around a point marker so it stays legible over chart content.</summary>
    public (byte R, byte G, byte B) HaloColor { get; init; } = (0xFF, 0xFF, 0xFF);

    /// <summary>Symbol scale of the filled point marker.</summary>
    public double PointMarkerScale { get; init; } = 0.7;

    /// <summary>Symbol scale of a selected finding's point marker (<see cref="S100ValidationFinding.Selected"/>).</summary>
    public double SelectedPointMarkerScale { get; init; } = 1.1;

    /// <summary>Width, in screen pixels, of a selected finding's bounding-box outline.</summary>
    public double SelectedBoundingBoxOutlineWidth { get; init; } = 4.0;

    /// <summary>Width, in screen pixels, of the halo stroke around a point marker.</summary>
    public double PointHaloWidth { get; init; } = 2.0;

    /// <summary>Width, in screen pixels, of the opaque outline around a bounding-box finding.</summary>
    public double BoundingBoxOutlineWidth { get; init; } = 2.0;

    /// <summary>
    /// Alpha (0..255) of the severity-coloured fill inside a bounding-box finding.
    /// Kept translucent so the underlying chart stays legible while still marking
    /// the flagged area. The outline itself is drawn opaque.
    /// </summary>
    public byte BoundingBoxFillAlpha { get; init; } = 64;

    /// <summary>
    /// Maps a finding's <see cref="ValidationSeverity"/> to its accent colour.
    /// Unknown severities fall back to <see cref="InfoColor"/>.
    /// </summary>
    public (byte R, byte G, byte B) SeverityColor(ValidationSeverity severity) => severity switch
    {
        ValidationSeverity.Critical => CriticalColor,
        ValidationSeverity.Error => ErrorColor,
        ValidationSeverity.Warning => WarningColor,
        _ => InfoColor,
    };

    /// <summary>
    /// The accent colour for <paramref name="finding"/>: <see cref="ExpectedColor"/>
    /// for an expected finding, otherwise <see cref="SeverityColor"/>.
    /// </summary>
    public (byte R, byte G, byte B) FindingColor(S100ValidationFinding finding) =>
        finding.Expected ? ExpectedColor : SeverityColor(finding.Severity);

    /// <summary>The default appearance (Viewer-matching badge palette and weights).</summary>
    public static S100ValidationFindingStyle Default { get; } = new();
}
