namespace EncDotNet.S100.Datasets.S102.Grids;

/// <summary>The regular grid that the points of an XYZ file lie on.</summary>
/// <param name="OriginX">The x of the south-west node, in the CRS's units.</param>
/// <param name="OriginY">The y of the south-west node, in the CRS's units.</param>
/// <param name="SpacingX">The distance between columns.</param>
/// <param name="SpacingY">The distance between rows.</param>
/// <param name="Columns">The number of columns, west to east.</param>
/// <param name="Rows">The number of rows, south to north.</param>
public sealed record XyzLattice(double OriginX, double OriginY, double SpacingX, double SpacingY, int Columns, int Rows);
