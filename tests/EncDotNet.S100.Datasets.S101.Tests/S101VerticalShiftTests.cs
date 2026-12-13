namespace EncDotNet.S100.Datasets.S101.Tests;

/// <summary>
/// <see cref="S101VerticalShift"/>: depths get the water level added and
/// vertical clearances get the water level above their datum taken off
/// (<c>docs/design/clearance-water-level-adjustment.md</c> §2.5).
/// </summary>
public sealed class S101VerticalShiftTests
{
    [Fact]
    public void A_clearance_shift_is_per_feature_and_complex()
    {
        var shift = new S101VerticalShift(
            new Dictionary<uint, double> { [7] = 1.2 },
            (_, _) => null,
            new Dictionary<(uint, string), double> { [(9, "verticalClearanceFixed")] = -1.4 });

        Assert.Equal(1.2, shift.ForFeature(7));
        Assert.Equal(-1.4, shift.ForClearance(9, "verticalClearanceFixed"));
        Assert.Null(shift.ForClearance(9, "verticalClearanceOpen"));
        Assert.Null(shift.ForClearance(7, "verticalClearanceFixed"));
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("verticalClearanceFixed:1", "verticalClearanceFixed")]
    [InlineData("verticalClearanceFixed:1;verticalUncertainty:1", "verticalUncertainty")]
    [InlineData("malformed", null)]
    public void The_innermost_complex_of_a_path(string path, string? expected) =>
        Assert.Equal(expected, S101VerticalShift.InnermostComplex(path));

    [Fact]
    public void A_clearance_is_reduced_by_the_water_above_its_datum() =>
        Assert.Equal("21.6", S101VerticalShift.Shift("23.0", -1.4));
}
