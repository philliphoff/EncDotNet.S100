using System.Globalization;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.DynamicSources;

/// <summary>
/// "Start from this vessel" and "Shadow this vessel" as pick actions (data
/// source design note P4, own-ship UX design P7): offered on any picked
/// vessel with an MMSI, such as an AIS target, and carried out by
/// <see cref="IOwnShipVesselLink"/>.
/// </summary>
internal static class TakeHelmPickAction
{
    /// <summary>The id of Start from this vessel.</summary>
    public const string Id = "own-ship.take-helm";

    /// <summary>The id of Shadow this vessel.</summary>
    public const string ShadowId = "own-ship.shadow";

    /// <summary>Registers both actions, once.</summary>
    /// <param name="registry">The host's pick actions.</param>
    public static void Register(PickActionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        Register(registry, Id, Strings.PickReport_TakeHelm);
        Register(registry, ShadowId, Strings.PickReport_Shadow);
    }

    /// <summary>The mode an action id carries out, or <see langword="null"/> for another action.</summary>
    /// <param name="actionId">A pick action's id.</param>
    public static HelmVesselMode? ModeOf(string actionId) => actionId switch
    {
        Id => HelmVesselMode.StartFrom,
        ShadowId => HelmVesselMode.Shadow,
        _ => null,
    };

    /// <summary>Whether <paramref name="actionId"/> is one of these actions.</summary>
    /// <param name="actionId">A pick action's id.</param>
    public static bool IsHelmAction(string actionId) => ModeOf(actionId) is not null;

    /// <summary>The MMSI of the vessel among <paramref name="sections"/>, or <see langword="null"/>.</summary>
    /// <param name="sections">A pick's sections.</param>
    public static uint? MmsiOf(IEnumerable<PickSection> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        return sections.OfType<VesselSection>()
            .Select(v => uint.TryParse(v.Mmsi, NumberStyles.None, CultureInfo.InvariantCulture, out var mmsi) ? mmsi : (uint?)null)
            .FirstOrDefault(m => m is not null);
    }

    private static void Register(PickActionRegistry registry, string id, string label)
    {
        if (registry.Actions.Any(a => a.Id == id))
            return;
        // Own ship is picked like any vessel now (P5); it can't follow itself.
        registry.Register(new PickAction(
            id,
            label,
            context => context.FeatureType != OwnShip.OwnShipSource.FeatureKind && MmsiOf(context.Sections) is not null));
    }
}
