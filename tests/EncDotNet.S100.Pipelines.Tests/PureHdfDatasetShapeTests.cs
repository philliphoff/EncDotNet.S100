using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Hdf5.PureHdf;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// <see cref="IHdf5Group.TryGetDatasetShape"/> on <see cref="PureHdfFile"/>:
/// a dataset's dimensions without its data, used to recognise a cell-centre
/// grid (<c>dataOffsetCode</c> 5; S-104 Ed 2.0.0 §10.2.2.7 Note, #1849).
/// </summary>
public sealed class PureHdfDatasetShapeTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"purehdf-shape-{Guid.NewGuid():N}.h5");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void TryGetDatasetShape_ReturnsRowsThenColumns()
    {
        var root = new Hdf5WriteGroup()
            .SetDataset("grid", new float[6], 2, 3)
            .SetDataset("list", new int[] { 1, 2, 3, 4 });
        root.Group("child");
        PureHdfWriter.Write(root, _path);
        using var file = PureHdfFile.Open(_path);

        Assert.Equal([2UL, 3UL], file.Root.TryGetDatasetShape("grid"));
        Assert.Equal([4UL], file.Root.TryGetDatasetShape("list"));
    }

    [Fact]
    public void TryGetDatasetShape_IsNullForAGroupOrAMissingName()
    {
        var root = new Hdf5WriteGroup().SetDataset("values", new float[] { 1 });
        root.Group("child");
        PureHdfWriter.Write(root, _path);
        using var file = PureHdfFile.Open(_path);

        Assert.Null(file.Root.TryGetDatasetShape("child"));
        Assert.Null(file.Root.TryGetDatasetShape("missing"));
    }
}
