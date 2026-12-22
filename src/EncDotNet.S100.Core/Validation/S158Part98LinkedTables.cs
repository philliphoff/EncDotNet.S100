using System.Collections.Frozen;

namespace EncDotNet.S100.Validation;

/// <summary>
/// The codes and tolerances in the linked tables of S-158:98 Ed 1.0.0,
/// generated from the IHO check list by <c>tools/s158-98-checks</c>:
/// <c>BoundingBoxToleranceDegrees</c>, how far bounding boxes in discovery
/// metadata may overlap (<c>OverlapNotes</c> note 3), and
/// <c>DefaultVectorOverlapMetres</c>, how far vector datasets may overlap when
/// their product specification sets no limit (check <c>98_3003</c>). The notes
/// are in <see cref="S158Part98Note"/>.
/// </summary>
internal static partial class S158Part98LinkedTables
{
    /// <summary>
    /// The <c>dataDynamicity</c> codes that check <c>98_2001</c> accepts for
    /// water level adjustment, with their S-104 Ed 2.0.0 Table 12-10 labels
    /// (<c>DataDynamicity</c> sheet).
    /// </summary>
    public static FrozenDictionary<int, string> WaterLevelAdjustmentDynamicities { get; } =
        CreateDataDynamicities().ToFrozenDictionary();
}
