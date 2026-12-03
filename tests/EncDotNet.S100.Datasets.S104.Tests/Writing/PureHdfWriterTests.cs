using System.Buffers.Binary;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Hdf5.PureHdf;
using PureHDF;

namespace EncDotNet.S100.Datasets.S104.Tests.Writing;

/// <summary>
/// The HDF5 writing layer (<see cref="Hdf5WriteGroup"/> and
/// <see cref="PureHdfWriter"/>) that the S-104 writer, and later grid
/// encoders, build on.
/// </summary>
public sealed class PureHdfWriterTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("purehdf-writer-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Write_KeepsAttributeTypesAndValues()
    {
        var root = new Hdf5WriteGroup()
            .SetAttribute("text", "hello")
            .SetAttribute("u8", (byte)8)
            .SetAttribute("u16", (ushort)360)
            .SetAttribute("u32", 7u)
            .SetAttribute("i32", 4326)
            .SetAttribute("i64", -5L)
            .SetAttribute("f32", 0.25f)
            .SetAttribute("f64", 1.125)
            .SetEnumAttribute("kind", Kind.Second);
        root.Group("A").Group("B").SetAttribute("deep", "yes");

        var path = Write(root);

        using (var raw = H5File.OpenRead(path))
        {
            Assert.Equal(H5DataTypeClass.Enumerated, raw.Attribute("kind").Type.Class);
            Assert.Equal(H5DataTypeClass.VariableLength, raw.Attribute("text").Type.Class);
            Assert.Equal(2, raw.Attribute("u16").Type.Size);
        }

        using var file = PureHdfFile.Open(path);
        Assert.Equal("hello", file.Root.ReadStringAttribute("text"));
        Assert.Equal(8, file.Root.ReadInt64Attribute("u8"));
        Assert.Equal(360, file.Root.ReadInt64Attribute("u16"));
        Assert.Equal(7, file.Root.ReadInt64Attribute("u32"));
        Assert.Equal(4326, file.Root.ReadInt64Attribute("i32"));
        Assert.Equal(-5, file.Root.ReadInt64Attribute("i64"));
        Assert.Equal(0.25, file.Root.ReadDoubleAttribute("f32"));
        Assert.Equal(1.125, file.Root.ReadDoubleAttribute("f64"));
        Assert.Equal(2, file.Root.ReadInt64Attribute("kind"));
        Assert.Equal("yes", file.Root.OpenGroup("A").OpenGroup("B").ReadStringAttribute("deep"));
    }

    [Fact]
    public void Write_NamesCompoundMembersFromTheAttribute()
    {
        var root = new Hdf5WriteGroup()
            .SetDataset("values", [new Row { Height = 1.5f, Trend = 2 }, new Row { Height = -0.5f, Trend = 1 }])
            .SetDataset("table", [new TextRow { Unit = "metre" }]);

        var path = Write(root);

        using var file = PureHdfFile.Open(path);
        var compound = file.Root.ReadRawCompoundDataset("values");
        Assert.Equal(2, compound.RecordCount);
        var height = Assert.IsType<CompoundMemberInfo>(compound.FindMember("waterLevelHeight"));
        var trend = Assert.IsType<CompoundMemberInfo>(compound.FindMember("waterLevelTrend"));
        Assert.Equal(CompoundMemberKind.Float32, height.Kind);
        Assert.Equal(CompoundMemberKind.UInt8, trend.Kind);
        var second = compound.Data.AsSpan(compound.RecordSize, compound.RecordSize);
        Assert.Equal(-0.5f, BinaryPrimitives.ReadSingleLittleEndian(second[height.Offset..]));
        Assert.Equal(1, second[trend.Offset]);
        using var raw = H5File.OpenRead(path);
        var member = Assert.Single(raw.Dataset("table").Type.Compound.Members);
        Assert.Equal("uom.name", member.Name);
        Assert.Equal(H5DataTypeClass.VariableLength, member.Type.Class);
    }

    [Fact]
    public void Write_GivesAGridItsDimensions()
    {
        var root = new Hdf5WriteGroup().SetDataset("grid", [1f, 2f, 3f, 4f, 5f, 6f], 2, 3);

        var path = Write(root);

        using var raw = H5File.OpenRead(path);
        var dataset = raw.Dataset("grid");
        Assert.Equal([2ul, 3ul], dataset.Space.Dimensions);
        Assert.Equal([1f, 2f, 3f, 4f, 5f, 6f], dataset.Read<float[]>());
    }

    [Fact]
    public void Group_RejectsBadAndClashingNames()
    {
        var root = new Hdf5WriteGroup().SetDataset("values", [1f]);

        Assert.Throws<ArgumentException>(() => root.Group("values"));
        Assert.Throws<ArgumentException>(() => root.Group("a/b"));
        Assert.Throws<ArgumentException>(() => root.Group(""));
        root.Group("child");
        Assert.Throws<ArgumentException>(() => root.SetDataset("child", [1f]));
        Assert.Throws<ArgumentException>(() => root.SetDataset("grid", [1f, 2f, 3f], 2, 2));
    }

    [Fact]
    public void RemoveAttribute_LeavesItOutOfTheFile()
    {
        var root = new Hdf5WriteGroup()
            .SetAttribute("kept", 1)
            .SetAttribute("removed", 2)
            .RemoveAttribute("removed")
            .RemoveAttribute("neverSet");

        Assert.Equal(["kept"], root.Attributes.Keys);
        using var file = PureHdfFile.Open(Write(root));
        Assert.True(file.Root.AttributeExists("kept"));
        Assert.False(file.Root.AttributeExists("removed"));
    }

    [Fact]
    public void RemoveGroup_LeavesItAndItsContentsOutOfTheFile()
    {
        var root = new Hdf5WriteGroup();
        root.Group("kept").SetAttribute("a", 1);
        root.Group("removed").SetDataset("values", [1f, 2f]);
        root.RemoveGroup("removed").RemoveGroup("neverAdded");

        Assert.Equal(["kept"], root.Groups.Keys);
        using var file = PureHdfFile.Open(Write(root));
        Assert.Equal(["kept"], file.Root.GroupNames);
    }

    [Fact]
    public void RenameGroup_KeepsItsContentsAndPlace()
    {
        var root = new Hdf5WriteGroup();
        root.Group("Group_001");
        root.Group("Group_003").SetAttribute("timePoint", "20260301T020000Z").SetDataset("values", [1f, 2f]);
        root.Group("Positioning");
        root.RemoveGroup("Group_001").RenameGroup("Group_003", "Group_001").RenameGroup("Positioning", "Positioning");

        Assert.Equal(["Group_001", "Positioning"], root.Groups.Keys);
        Assert.Equal("20260301T020000Z", root.Groups["Group_001"].Attributes["timePoint"]);
        using var file = PureHdfFile.Open(Write(root));
        var renamed = file.Root.OpenGroup("Group_001");
        Assert.Equal("20260301T020000Z", renamed.ReadStringAttribute("timePoint"));
        Assert.Equal([1f, 2f], renamed.ReadDataset<float>("values"));
    }

    [Fact]
    public void RenameGroup_RejectsMissingAndClashingNames()
    {
        var root = new Hdf5WriteGroup().SetDataset("values", [1f]);
        root.Group("a");
        root.Group("b");

        Assert.Throws<ArgumentException>(() => root.RenameGroup("missing", "c"));
        Assert.Throws<ArgumentException>(() => root.RenameGroup("a", "b"));
        Assert.Throws<ArgumentException>(() => root.RenameGroup("a", "values"));
        Assert.Throws<ArgumentException>(() => root.RenameGroup("a", "x/y"));
        Assert.Equal(["a", "b"], root.Groups.Keys);
    }

    private string Write(Hdf5WriteGroup root)
    {
        var path = Path.Combine(_directory, $"{Guid.NewGuid():N}.h5");
        PureHdfWriter.Write(root, path);
        return path;
    }

    private enum Kind : byte
    {
        First = 1,
        Second = 2,
    }

    private struct Row
    {
        [Hdf5Member("waterLevelHeight")] public float Height;
        [Hdf5Member("waterLevelTrend")] public byte Trend;
    }

    private struct TextRow
    {
        [Hdf5Member("uom.name")] public string Unit;
    }
}
