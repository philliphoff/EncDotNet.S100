using static EncDotNet.S100.TestSupport.NetCdfFixtures;

namespace EncDotNet.S100.Datasets.NetCdf.Tests;

/// <summary>
/// FVCOM's exact time variables (<c>Itime</c>, <c>Itime2</c>, <c>Times</c>)
/// read in place of its float <c>time</c> (issue #1845).
/// </summary>
public sealed class FvcomTimesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("netcdf-fvcom-time-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string PathFor(string name) => Path.Combine(_dir, name);

    private static IEnumerable<DateTime> Expected => PointHours.Select(h => Run.AddHours(h));

    // What the float32 MJD time coordinate gives for each step.
    private static IEnumerable<DateTime> FloatTimes =>
        PointHours.Select(h => CfTimeUnits.Parse("days since 1858-11-17 00:00:00").ToUtc((float)((Run - Mjd0).TotalDays + h / 24)));

    private static IReadOnlyList<DateTime> Times(string path)
    {
        using var grid = NetCdfCurrentGrid.Open(path, new NetCdfCurrentGridOptions { Depth = 0 });
        return grid.Times;
    }

    private string Write(FixtureFile model, bool netCdf4 = false)
    {
        var path = PathFor(netCdf4 ? "fvcom4.nc" : "fvcom3.nc");
        if (netCdf4)
            WriteNetCdf4(path, model);
        else
            WriteNetCdf3(path, model);
        return path;
    }

    private static FixtureFile WithVariable(FixtureFile model, string name, Func<FixtureVariable, FixtureVariable> change)
    {
        int index = model.Variables.FindIndex(v => v.Name == name);
        model.Variables[index] = change(model.Variables[index]);
        return model;
    }

    [Fact]
    public void Float_modified_Julian_days_lose_minutes()
    {
        // The precondition for all of this: float32 near MJD 61338 resolves
        // 337.5 s, so the hourly steps don't come out on the hour.
        var times = Times(WriteFvcomCurrentNetCdf3(PathFor("float.nc"), floatTime: true));

        Assert.Equal(FloatTimes, times);
        Assert.NotEqual(Run.AddHours(1), times[1]);
        Assert.Equal(Run.AddHours(1), times[1], TimeSpan.FromMinutes(3));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Itime_and_Itime2_give_exact_times_over_float_time(bool netCdf4)
    {
        var path = Write(FvcomCurrentFile(timeVariables: FvcomTimeVariables.Integer, floatTime: true), netCdf4);

        Assert.Equal(Expected, Times(path));
    }

    [Fact]
    public void Itime_wins_when_it_disagrees_with_time()
    {
        // A time coordinate a whole day off: the integers are preferred.
        var model = WithVariable(
            FvcomCurrentFile(timeVariables: FvcomTimeVariables.Integer),
            "time",
            v => v with { Values = v.Values.Select(d => d + 1).ToArray() });

        Assert.Equal(Expected, Times(Write(model)));
    }

    [Fact]
    public void Itime_counts_from_the_epoch_in_its_own_units()
    {
        // FVCOM's DATE_REFERENCE: "days since <date>" instead of MJD.
        var reference = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
        var model = WithVariable(
            FvcomCurrentFile(timeVariables: FvcomTimeVariables.Integer, floatTime: true),
            "Itime",
            v => v with
            {
                Values = PointHours.Select(h => Math.Floor((Run.AddHours(h) - reference).TotalDays)).ToArray(),
                Attributes = new() { ["units"] = "days since 2026-10-01 00:00:00", ["format"] = "defined reference date", ["time_zone"] = "UTC" },
            });

        Assert.Equal(Expected, Times(Write(model)));
    }

    [Theory]
    [InlineData("seconds since 00:00:00")]
    [InlineData("")]
    public void Malformed_Itime2_falls_back_to_the_Times_strings(string units)
    {
        var model = WithVariable(
            FvcomCurrentFile(timeVariables: FvcomTimeVariables.Integer | FvcomTimeVariables.Strings, floatTime: true),
            "Itime2",
            v => v with { Attributes = units.Length == 0 ? new() : new() { ["units"] = units } });

        Assert.Equal(Expected, Times(Write(model)));
    }

    [Fact]
    public void Itime2_beyond_one_day_falls_back_to_the_Times_strings()
    {
        var model = WithVariable(
            FvcomCurrentFile(timeVariables: FvcomTimeVariables.Integer | FvcomTimeVariables.Strings, floatTime: true),
            "Itime2",
            v => v with { Values = v.Values.Select(ms => ms + 86_400_000).ToArray() });

        Assert.Equal(Expected, Times(Write(model)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Times_strings_are_read_when_Itime_is_unusable(bool netCdf4)
    {
        // Itime in idealised units ("days since 0.0") can't place a date.
        var model = WithVariable(
            FvcomCurrentFile(timeVariables: FvcomTimeVariables.Integer | FvcomTimeVariables.Strings, floatTime: true),
            "Itime",
            v => v with { Attributes = new() { ["units"] = "days since 0.0", ["time_zone"] = "none" } });

        Assert.Equal(Expected, Times(Write(model, netCdf4)));
    }

    [Fact]
    public void Malformed_Itime_without_Times_falls_back_to_time()
    {
        var model = WithVariable(
            FvcomCurrentFile(timeVariables: FvcomTimeVariables.Integer, floatTime: true),
            "Itime2",
            v => v with { Values = v.Values.Select(_ => -2147483647.0).ToArray() });

        Assert.Equal(FloatTimes, Times(Write(model)));
    }

    [Fact]
    public void Times_strings_stand_in_for_an_unreadable_time_coordinate()
    {
        var model = WithVariable(
            FvcomCurrentFile(timeVariables: FvcomTimeVariables.Strings),
            "time",
            v => v with { Attributes = new() { ["units"] = "days since 0.0", ["long_name"] = "time" } });

        Assert.Equal(Expected, Times(Write(model)));
    }

    [Fact]
    public void Times_strings_in_another_time_zone_are_not_read()
    {
        var model = WithVariable(
            FvcomCurrentFile(timeVariables: FvcomTimeVariables.Strings),
            "time",
            v => v with { Attributes = new() { ["units"] = "days since 0.0" } });
        model = WithVariable(model, "Times", v => v with { Attributes = new() { ["time_zone"] = "EST" } });

        var error = Assert.Throws<CfConventionsException>(() => Times(Write(model)));
        Assert.Contains("days since 0.0", error.Message);
    }

    [Fact]
    public void Without_Itime_the_time_coordinate_is_read_as_before()
    {
        // Times strings alone don't override a readable CF time coordinate.
        var model = WithVariable(
            FvcomCurrentFile(timeVariables: FvcomTimeVariables.Strings, floatTime: true),
            "Times",
            v => v with { Values = CharValues(PointHours.Select(_ => "2000-01-01T00:00:00.000000"), 26) });

        Assert.Equal(FloatTimes, Times(Write(model)));
        Assert.Equal(Expected, Times(WriteFvcomCurrentNetCdf3(PathFor("double.nc"))));
    }
}
