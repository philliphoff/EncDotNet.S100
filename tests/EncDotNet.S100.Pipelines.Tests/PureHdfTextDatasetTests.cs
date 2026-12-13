using System.Text;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Hdf5.PureHdf;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// <see cref="IHdf5Group.DatasetNames"/> and
/// <see cref="IHdf5Group.ReadStringDataset"/> on <see cref="PureHdfFile"/>
/// (#1846: BAG metadata is a character array).
/// </summary>
public sealed class PureHdfTextDatasetTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"purehdf-text-{Guid.NewGuid():N}.h5");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void DatasetNames_ListsDatasetsButNotGroups()
    {
        var root = new Hdf5WriteGroup().SetDataset("values", new float[] { 1, 2 }).SetDataset("names", ["a"]);
        root.Group("child");
        PureHdfWriter.Write(root, _path);
        using var file = PureHdfFile.Open(_path);

        Assert.Equal(["names", "values"], file.Root.DatasetNames.Order(StringComparer.Ordinal));
        Assert.Equal(["child"], file.Root.GroupNames);
    }

    [Fact]
    public void ReadStringDataset_DecodesBytesAsUtf8_AndJoinsStrings()
    {
        PureHdfWriter.Write(
            new Hdf5WriteGroup()
                .SetDataset("bytes", Encoding.UTF8.GetBytes("Ålesund\0\0"))
                .SetDataset("strings", ["<a>", "b", "</a>"]),
            _path);
        using var file = PureHdfFile.Open(_path);

        Assert.Equal("Ålesund", file.Root.ReadStringDataset("bytes"));
        Assert.Equal("<a>b</a>", file.Root.ReadStringDataset("strings"));
    }

    [Fact]
    public void ReadStringDataset_RefusesNumbers()
    {
        PureHdfWriter.Write(new Hdf5WriteGroup().SetDataset("values", new float[] { 1, 2 }), _path);
        using var file = PureHdfFile.Open(_path);

        Assert.Throws<NotSupportedException>(() => file.Root.ReadStringDataset("values"));
    }
}
