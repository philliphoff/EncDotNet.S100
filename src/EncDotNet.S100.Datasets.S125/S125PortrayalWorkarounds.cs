using EncDotNet.S100.Datasets.S101;
using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Datasets.S125;

/// <summary>
/// The portrayal workarounds of S-125 (encoding-independent portrayal design
/// note §6.1). The S-125 Portrayal Catalogue itself needs none; the aids are
/// drawn by a second pass over the S-101 Lua catalogue
/// (<see cref="S125AtonLuaRuleExecutor"/>), which has the S-101 catalogue's
/// defects.
/// </summary>
/// <remarks>
/// The projection of S-125 aids onto S-101 feature types
/// (<see cref="S125AtonPortrayalProjection"/>) is not a workaround: it is how
/// this library chooses to draw the aids, not an adaptation of a defect, and
/// the view it builds is the pass's input rather than a decorator over the
/// product's view.
/// </remarks>
public static class S125PortrayalWorkarounds
{
    /// <summary>
    /// The workarounds of the aids pass over the S-101 catalogue: the S-101
    /// <see cref="S101PortrayalWorkarounds.FeatureNameUsage"/> prelude (hook
    /// H2), as for an ENC. Scoped to the S-101 catalogue, so they don't match
    /// the S-125 catalogue's own pass.
    /// </summary>
    public static IReadOnlyList<PortrayalWorkaround> AidsPass { get; } =
    [
        S101PortrayalWorkarounds.FeatureNameUsage,
    ];
}
