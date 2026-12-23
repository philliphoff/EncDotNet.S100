namespace EncDotNet.S100.Validation;

/// <summary>
/// The notes in the linked tables of S-158:98 Ed 1.0.0, which narrow the
/// checks that cite them (<see cref="S158Part98Check.Notes"/>). The summaries
/// are our own words; the notes themselves are IHO text.
/// </summary>
internal enum S158Part98Note
{
    /// <summary>
    /// <c>OverlapNotes</c> 1: one forecast or prediction may follow another
    /// for the same area with periods that overlap, as long as the periods
    /// aren't the same.
    /// </summary>
    SuccessiveForecasts,

    /// <summary><c>OverlapNotes</c> 2: a grid cell with the fill value doesn't count towards an overlap.</summary>
    FillValueCells,

    /// <summary>
    /// <c>OverlapNotes</c> 3: bounding boxes are approximate, so they may
    /// overlap by <see cref="S158Part98LinkedTables.BoundingBoxToleranceDegrees"/>.
    /// </summary>
    BoundingBoxTolerance,

    /// <summary><c>OverlapNotes</c> 4: a vector dataset's areas without data coverage don't count towards an overlap.</summary>
    NoDataCoverageRegions,

    /// <summary>
    /// <c>Datums</c> 1: in a grid dataset with more than one vertical datum, a
    /// feature's cells outside its domain extent polygon aren't checked.
    /// </summary>
    OutsideDomainExtent,
}
