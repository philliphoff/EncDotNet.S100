using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Cli.Tests;

/// <summary><c>s100 route check --block-coefficient/--confined</c> (#1185): the speed-based squat estimate.</summary>
public sealed class RouteCheckSquatTests
{
    private static readonly RouteFile Route = new(
        "route.rtz",
        "rtz",
        "1.1",
        null,
        null,
        [new GeoPosition(0, 0), new GeoPosition(0, 0.1)],
        new PassagePlan([new PassageLeg { Points = [new GeoPosition(0, 0), new GeoPosition(0, 0.1)], Speed = Speed.FromKnots(10) }]));

    private static RouteCheckCommand.Settings Settings(double? blockCoefficient, bool confined = false) =>
        new() { Route = "route.rtz", Datasets = ["charts"], DraftMeters = 10, SquatMeters = 0.2, BlockCoefficient = blockCoefficient, Confined = confined };

    [Fact]
    public void Without_a_block_coefficient_the_fixed_squat_is_used()
    {
        var leg = Assert.Single(RouteCheckCommand.Plan(Route, Settings(null), DateTimeOffset.UnixEpoch).Legs);

        Assert.Null(leg.SquatEstimate);
        Assert.Equal(SquatSource.Fixed, leg.AppliedSquat.Source);
        Assert.Equal(0.2, leg.AppliedSquat.Value.TotalMetres, 6);
    }

    [Theory]
    [InlineData(false, 0.8)]
    [InlineData(true, 1.6)]
    public void A_block_coefficient_estimates_the_squat_from_the_legs_speed(bool confined, double metres)
    {
        var leg = Assert.Single(RouteCheckCommand.Plan(Route, Settings(0.8, confined), DateTimeOffset.UnixEpoch).Legs);

        Assert.Equal(SquatSource.Estimated, leg.AppliedSquat.Source);
        Assert.Equal(metres, leg.AppliedSquat.Value.TotalMetres, 6);
    }

    [Theory]
    [InlineData(0.0, false, "--block-coefficient must be greater than 0 and at most 1.")]
    [InlineData(1.5, false, "--block-coefficient must be greater than 0 and at most 1.")]
    [InlineData(null, true, "--confined goes with --block-coefficient.")]
    public void Invalid_squat_estimate_options_are_rejected(double? blockCoefficient, bool confined, string message) =>
        Assert.Equal(message, Settings(blockCoefficient, confined).Validate().Message);
}
