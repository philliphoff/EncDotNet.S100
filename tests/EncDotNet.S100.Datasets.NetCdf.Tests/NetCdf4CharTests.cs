namespace EncDotNet.S100.Datasets.NetCdf.Tests;

/// <summary>
/// <c>NC_CHAR</c> variables in NetCDF-4 files written by netCDF-C, which
/// stores them as HDF5 datasets of one-byte fixed-length strings
/// (<c>tests/datasets/NetCDF</c>, built by
/// <c>tools/netcdf-fixtures/make_netcdf4_char_fixtures.py</c>).
/// </summary>
public sealed class NetCdf4CharTests
{
    private static readonly DateTime Run = new(2026, 10, 25, 0, 0, 0, DateTimeKind.Utc);

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "TestData", "NetCDF", name);

    [Fact]
    public void A_char_table_gives_one_trimmed_string_per_row()
    {
        using var file = NetCdfFile.Open(Fixture("netcdf4-char.nc"));
        var labels = file.FindVariable("labels")!;

        Assert.Equal(NetCdfFormat.NetCdf4, file.Format);
        Assert.Equal(NetCdfDataType.Char, labels.DataType);
        Assert.False(labels.IsNumeric);
        Assert.Equal(["label", "label_len"], labels.Dimensions.Select(d => d.Name));
        // NUL-padded, all NULs, exactly full (no NUL) and space-padded rows.
        Assert.Equal(["alpha", "", "sixsix", "pad"], file.ReadText(labels));
        Assert.Equal("a 2-D char table", labels.GetText("long_name"));
    }

    [Fact]
    public void A_one_dimensional_char_variable_is_one_string()
    {
        using var file = NetCdfFile.Open(Fixture("netcdf4-char.nc"));
        var name = file.FindVariable("name")!;

        Assert.Equal(NetCdfDataType.Char, name.DataType);
        Assert.Equal(["name_strlen"], name.Dimensions.Select(d => d.Name));
        Assert.Equal(["abc"], file.ReadText(name));
    }

    [Fact]
    public void Char_bytes_beyond_ASCII_are_read_as_UTF8()
    {
        // As the NetCDF-3 reader does: NC_CHAR holds bytes, and "ö" is two.
        using var file = NetCdfFile.Open(Fixture("netcdf4-char.nc"));

        Assert.Equal(["Göteborg"], file.ReadText(file.FindVariable("place")!));
    }

    [Fact]
    public void A_scalar_char_variable_is_one_character()
    {
        using var file = NetCdfFile.Open(Fixture("netcdf4-char.nc"));
        var flag = file.FindVariable("flag")!;

        Assert.Equal(NetCdfDataType.Char, flag.DataType);
        Assert.Empty(flag.Dimensions);
        Assert.Equal(["Y"], file.ReadText(flag));
    }

    [Fact]
    public void Char_variables_are_not_numbers()
    {
        using var file = NetCdfFile.Open(Fixture("netcdf4-char.nc"));

        Assert.Throws<ArgumentException>(() => file.ReadAll(file.FindVariable("labels")!));
        // The pure dimensions netCDF-C writes for the string lengths aren't variables.
        Assert.Null(file.FindVariable("label_len"));
        Assert.Equal(8, file.Dimensions.Single(d => d.Name == "name_strlen").Length);
    }

    [Fact]
    public void FVCOM_Times_read_from_a_chunked_char_variable()
    {
        using var file = NetCdfFile.Open(Fixture("fvcom-netcdf4-times.nc"));
        var times = file.FindVariable("Times")!;

        Assert.Equal(NetCdfDataType.Char, times.DataType);
        Assert.Equal(["time", "DateStrLen"], times.Dimensions.Select(d => d.Name));
        Assert.Equal(
            ["2026-10-25T00:00:00.000000", "2026-10-25T01:00:00.000000", "2026-10-25T02:00:00.000000"],
            file.ReadText(times));
    }

    [Fact]
    public void FVCOM_Times_give_exact_times_when_Itime_is_unusable()
    {
        // Itime is in idealised units ("days since 0.0") and time is float32
        // MJD, which lands minutes off the hour: only Times is exact.
        using var grid = NetCdfCurrentGrid.Open(Fixture("fvcom-netcdf4-times.nc"), new NetCdfCurrentGridOptions { Depth = 0 });

        Assert.Equal([Run, Run.AddHours(1), Run.AddHours(2)], grid.Times);
    }
}
