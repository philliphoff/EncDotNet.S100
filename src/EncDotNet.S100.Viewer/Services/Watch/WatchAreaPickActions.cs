using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>
/// <b>Watch this area</b> and <b>Stop watching</b> in Object information
/// (shore watch design note P1, mocks A2 and A3): offered on a charted VTS
/// area, ship reporting service area or anchorage, whichever is true of it
/// now. <see cref="WatchAreaWorkflow"/> carries them out.
/// </summary>
internal static class WatchAreaPickActions
{
    /// <summary>The id of Watch this area.</summary>
    public const string WatchId = "watch.watch-area";

    /// <summary>The id of Stop watching.</summary>
    public const string StopId = "watch.stop-watching";

    /// <summary>
    /// The feature types a watch area can be made from: S-101 FC 2.0.0/2.1.0
    /// <c>VesselTrafficServiceArea</c> and <c>AnchorageArea</c> (S-57 cells
    /// load as S-101), and S-127 FC 2.0.0 <c>VesselTrafficServiceArea</c> and
    /// <c>ShipReportingService</c>, S-127's ship reporting area.
    /// </summary>
    public static IReadOnlySet<string> AreaFeatureTypes { get; } =
        new HashSet<string>(StringComparer.Ordinal) { "VesselTrafficServiceArea", "AnchorageArea", "ShipReportingService" };

    /// <summary>Registers both actions, once.</summary>
    /// <param name="registry">The host's pick actions.</param>
    /// <param name="state">The watch areas, which say which of the two applies.</param>
    public static void Register(PickActionRegistry registry, WatchAreaState state)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(state);
        if (registry.Actions.Any(a => a.Id == WatchId))
            return;
        registry.Register(new PickAction(WatchId, Strings.Watch_WatchThisArea, c => IsArea(c) && !IsWatched(c, state)));
        registry.Register(new PickAction(StopId, Strings.Watch_StopWatching, c => IsArea(c) && IsWatched(c, state)));
    }

    private static bool IsArea(PickContext context) => AreaFeatureTypes.Contains(context.FeatureType);

    private static bool IsWatched(PickContext context, WatchAreaState state) =>
        state.Current.FromFeature(context.FeatureRef, context.FeatureType) is not null;
}
