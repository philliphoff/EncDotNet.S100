namespace EncDotNet.S100.Pipelines.Vector;

/// <summary>
/// Portrayal catalogue for vector (S-101-style) products. Composes the
/// rule-list and viewing-group surface required by <see cref="VectorPipeline"/>
/// with the three capability interfaces that supply rules and assets:
/// <see cref="IXsltRuleSource"/>, <see cref="ILuaRuleSource"/>, and
/// <see cref="IPortrayalAssetSource"/>.
/// </summary>
/// <remarks>
/// Concrete catalogues implement all capability interfaces. The
/// portrayal engine is chosen from <see cref="Rules"/> by
/// <see cref="PortrayalEngineSelector"/>: a catalogue whose rule files
/// are all Lua runs through the Lua engine (S-100 Part 9a §9a-10), one
/// whose rule files are all XSLT through the XSLT engine (Part 9
/// §9-10), and only the selected entry rule is executed.
/// </remarks>
public interface IVectorPortrayalCatalogue
    : IPortrayalCatalogue, IXsltRuleSource, ILuaRuleSource, IPortrayalAssetSource
{
    /// <summary>
    /// All rule files declared by the catalogue, in document order
    /// (S-100 Part 9 §9-13.3.28).
    /// </summary>
    IReadOnlyList<PortrayalRule> Rules { get; }

    /// <summary>Controls which viewing groups are currently visible.</summary>
    ViewingGroupController ViewingGroups { get; }

    /// <summary>
    /// Tracks the active S-100 Part 9 display-mode id for the
    /// catalogue. When the controller's active id changes the
    /// catalogue is responsible for resolving the corresponding
    /// viewing-group membership and pushing it into
    /// <see cref="ViewingGroups"/> via
    /// <see cref="ViewingGroupController.SetActiveModeMembership"/>.
    /// </summary>
    DisplayModeController DisplayModes { get; }

    /// <summary>
    /// Controls which S-100 Part 9 §11.6 display planes are currently
    /// visible. The pipeline queries this controller after
    /// viewing-group filtering to drop instructions whose plane is
    /// hidden.
    /// </summary>
    DisplayPlaneController DisplayPlanes { get; }
}
