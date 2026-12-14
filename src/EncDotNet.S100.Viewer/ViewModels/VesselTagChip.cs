using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// A tag's chip on a vessel's row or detail. The Vessels panel shows these,
/// and the Watch panel's rows can show them as they are.
/// </summary>
/// <param name="Text">The chip's text: "DG".</param>
/// <param name="Name">The tag's full name, for the tooltip and a screen reader: "Dangerous cargo".</param>
/// <param name="Colour">Its colour.</param>
/// <param name="ToolTip">"Dangerous cargo · automatic · type 81".</param>
internal sealed record VesselTagChip(string Text, string Name, VesselMarkColour Colour, string ToolTip)
{
    /// <summary>The chips of a vessel's tags, in the same order.</summary>
    /// <param name="tags">The tags.</param>
    public static IReadOnlyList<VesselTagChip> From(IReadOnlyList<VesselTag> tags) =>
    [
        .. tags.Select(t => new VesselTagChip(
            t.Definition.ChipText,
            t.Definition.Name,
            t.Definition.Colour,
            VesselText.Join(t.Definition.Name, t.AutomaticSource))),
    ];
}
