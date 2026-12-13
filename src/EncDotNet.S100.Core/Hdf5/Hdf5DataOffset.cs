namespace EncDotNet.S100.Hdf5;

/// <summary>
/// Recognises the cell-centre form of an S-100 regularly gridded coverage
/// (data coding format 2): <c>dataOffsetCode</c> 5 with a <c>values</c> array
/// one row and one column smaller than the grid's points.
/// </summary>
/// <remarks>
/// <para>
/// S-100 Part 10c Table 10c-10 defines <c>dataOffsetCode</c> 1 to 4 as the
/// corners of a cell and 5 as its barycentre. S-104 and S-111 Ed 2.0.0 put the
/// values at the grid points by default and don't encode the code then
/// (S-104 §7.9.1, S-111 §7.9); "in exceptional circumstances" a producer puts
/// them at the cell centres and encodes 5, and then "numCOLS and numROWS must
/// be adjusted down by 1" (S-104 §10.2.2.7, Note; S-111 §7.9 refers to the
/// same clause). Such a grid has (<c>numPointsLatitudinal</c> − 1) ×
/// (<c>numPointsLongitudinal</c> − 1) values, the first at
/// <c>gridOrigin + gridSpacing / 2</c>.
/// </para>
/// <para>
/// A file that declares 5 but has a full
/// <c>numPointsLatitudinal</c> × <c>numPointsLongitudinal</c> array (as the
/// S-164 S-104 and S-111 test datasets do) isn't this form: its values are
/// read at the grid points.
/// </para>
/// </remarks>
public static class Hdf5DataOffset
{
    /// <summary>
    /// The <c>dataOffsetCode</c> for data at the barycentre (centre) of each
    /// cell (S-100 Part 10c Table 10c-10).
    /// </summary>
    public const int CellCentre = 5;

    /// <summary>
    /// Returns whether a regular-grid feature instance stores its values at
    /// cell centres in the reduced form, from its declared
    /// <c>dataOffsetCode</c> and the shape of its first time step's
    /// <c>values</c> dataset, without reading any values.
    /// </summary>
    /// <remarks>
    /// The code is the feature container's (S-104 and S-111 Ed 2.0.0
    /// Table 12-2 row 14), or else the instance's own. The first
    /// <c>Group_NNN</c> in ordinal order stands for the instance: every time
    /// step of an instance shares its grid (S-100 Part 10c §10.2.1.2).
    /// </remarks>
    /// <param name="featureContainer">The feature container group, such as <c>/WaterLevel</c>.</param>
    /// <param name="instance">The feature instance group, such as <c>/WaterLevel/WaterLevel.01</c>.</param>
    /// <param name="numPointsLatitudinal">The instance's declared <c>numPointsLatitudinal</c>.</param>
    /// <param name="numPointsLongitudinal">The instance's declared <c>numPointsLongitudinal</c>.</param>
    /// <returns><c>true</c> for the reduced cell-centre form.</returns>
    public static bool IsReducedCellCentreInstance(
        IHdf5Group featureContainer,
        IHdf5Group instance,
        long numPointsLatitudinal,
        long numPointsLongitudinal)
    {
        ArgumentNullException.ThrowIfNull(featureContainer);
        ArgumentNullException.ThrowIfNull(instance);

        int? code = ReadCode(featureContainer) ?? ReadCode(instance);
        if (code != CellCentre)
            return false;

        var firstGroup = instance.GroupNames
            .Where(n => n.StartsWith("Group_", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();
        if (firstGroup is null)
            return false;

        var shape = instance.OpenGroup(firstGroup).TryGetDatasetShape("values");
        return IsReducedCellCentreGrid(code, shape, numPointsLatitudinal, numPointsLongitudinal);
    }

    /// <summary>
    /// Returns whether a grid stores its values at cell centres in the
    /// reduced form: <paramref name="dataOffsetCode"/> is
    /// <see cref="CellCentre"/> and <paramref name="valuesShape"/> is
    /// (<paramref name="numPointsLatitudinal"/> − 1,
    /// <paramref name="numPointsLongitudinal"/> − 1), or a one-dimensional
    /// array of that many values.
    /// </summary>
    /// <param name="dataOffsetCode">The declared <c>dataOffsetCode</c>, or <c>null</c>.</param>
    /// <param name="valuesShape">
    /// The <c>values</c> dataset's dimensions
    /// (<see cref="IHdf5Group.TryGetDatasetShape"/>), or <c>null</c> when unknown.
    /// </param>
    /// <param name="numPointsLatitudinal">The declared <c>numPointsLatitudinal</c>.</param>
    /// <param name="numPointsLongitudinal">The declared <c>numPointsLongitudinal</c>.</param>
    /// <returns>
    /// <c>true</c> for the reduced cell-centre form; <c>false</c> otherwise,
    /// including when the shape is unknown or a grid would have no cells.
    /// </returns>
    public static bool IsReducedCellCentreGrid(
        int? dataOffsetCode,
        IReadOnlyList<ulong>? valuesShape,
        long numPointsLatitudinal,
        long numPointsLongitudinal)
    {
        if (dataOffsetCode != CellCentre || valuesShape is null)
            return false;
        if (numPointsLatitudinal < 2 || numPointsLongitudinal < 2)
            return false;

        ulong rows = (ulong)(numPointsLatitudinal - 1);
        ulong columns = (ulong)(numPointsLongitudinal - 1);
        return valuesShape.Count switch
        {
            2 => valuesShape[0] == rows && valuesShape[1] == columns,
            1 => valuesShape[0] == rows * columns,
            _ => false,
        };
    }

    private static int? ReadCode(IHdf5Group group) =>
        group.AttributeExists("dataOffsetCode") ? (int)group.ReadInt64Attribute("dataOffsetCode") : null;
}
