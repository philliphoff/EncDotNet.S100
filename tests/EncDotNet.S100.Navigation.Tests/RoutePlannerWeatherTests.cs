using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Navigation.Tests;

/// <summary>
/// Forecast wind/wave and tropical cyclone avoidance in <see cref="RoutePlanner"/> (#1983).
/// </summary>
public sealed class RoutePlannerWeatherTests
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 15, 0, 0, 0, TimeSpan.Zero);

    private static RouteCheckSources OpenWaterSources(IRouteWeatherSource? weather = null, IReadOnlyList<IRouteCyclone>? cyclones = null) =>
        new()
        {
            WaterMask = new OpenWaterMask(),
            Depth = new ConstantDepthSource(20f),
            Weather = weather,
            Cyclones = cyclones,
        };

    [Fact]
    public void Detours_around_high_wind_zone_when_navigable_detour_exists()
    {
        // Route runs east from (0.025, 0.004) to (0.025, 0.046).
        // High-wind patch (30 kt) sits directly on the direct line around lat 0.020..0.030, lon 0.015..0.035.
        var galeMps = Speed.FromKnots(30).TotalMetresPerSecond;
        var calmMps = Speed.FromKnots(10).TotalMetresPerSecond;
        var weather = new SyntheticWeatherSource(
            windAt: (p, _) => p.Latitude is >= 0.020 and <= 0.030 && p.Longitude is >= 0.015 and <= 0.035 ? galeMps : calmMps,
            steps: [T0, T0.AddHours(3)]);
        var sources = OpenWaterSources(weather: weather);

        GeoPosition from = new(0.025, 0.004);
        GeoPosition to = new(0.025, 0.046);

        var withoutWeather = RoutePlanner.Plan(sources, new RoutePlanRequest([from, to], 2) { CellMeters = 40, At = T0 }, TestContext.Current.CancellationToken);
        Assert.NotNull(withoutWeather.Plan);
        Assert.Equal(2, withoutWeather.Plan!.Waypoints.Count);

        var withWeather = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([from, to], 2)
            {
                CellMeters = 40,
                At = T0,
                Weather = new RoutePlanWeather { MaxWindKnots = 20 },
            },
            TestContext.Current.CancellationToken);
        Assert.NotNull(withWeather.Plan);
        Assert.True(withWeather.Plan!.Waypoints.Count > 2, "Expected route to bend around the high-wind patch.");
        Assert.True(withWeather.Plan.DistanceMeters > withoutWeather.Plan.DistanceMeters);

        // Verify no sampled interior point along the planned route enters the core of the gale patch.
        Assert.DoesNotContain(SampleTrack(withWeather.Plan.Waypoints, 100), p =>
            p.Latitude is >= 0.022 and <= 0.028 && p.Longitude is >= 0.018 and <= 0.032);
    }

    [Fact]
    public void Still_plans_across_widespread_wind_because_weather_is_soft_penalty()
    {
        var galeMps = Speed.FromKnots(35).TotalMetresPerSecond;
        var weather = new SyntheticWeatherSource(windAt: (_, _) => galeMps, steps: [T0]);
        var sources = OpenWaterSources(weather: weather);

        var result = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.01, 0.004), new(0.01, 0.020)], 2)
            {
                CellMeters = 40,
                At = T0,
                Weather = new RoutePlanWeather { MaxWindKnots = 20 },
            },
            TestContext.Current.CancellationToken);

        Assert.NotNull(result.Plan);
        Assert.Null(result.Failure);
    }

    [Fact]
    public void Evaluates_wave_exceedance_over_forecast_window()
    {
        // Calm at T0 (1.0 m everywhere), rough seas (4.0 m) develop at T0+3h across the direct line.
        var weather = new SyntheticWeatherSource(
            waveAt: (p, t) => t >= T0.AddHours(2) && p.Latitude is >= 0.020 and <= 0.030 && p.Longitude is >= 0.015 and <= 0.035 ? 4.0 : 1.0,
            steps: [T0, T0.AddHours(3), T0.AddHours(6)]);
        var sources = OpenWaterSources(weather: weather);

        GeoPosition from = new(0.025, 0.004);
        GeoPosition to = new(0.025, 0.046);

        // At T0 alone (no ForecastEnd), seas are calm so the route goes straight.
        var atOnly = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([from, to], 2)
            {
                CellMeters = 40,
                At = T0,
                Weather = new RoutePlanWeather { MaxWaveHeightMeters = 2.5 },
            },
            TestContext.Current.CancellationToken);
        Assert.NotNull(atOnly.Plan);
        Assert.Equal(2, atOnly.Plan!.Waypoints.Count);

        // With ForecastEnd = T0+4h, the planner sees the 4.0 m wave patch at T0+3h and detours around it.
        var overWindow = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([from, to], 2)
            {
                CellMeters = 40,
                At = T0,
                Weather = new RoutePlanWeather { MaxWaveHeightMeters = 2.5, ForecastEnd = T0.AddHours(4) },
            },
            TestContext.Current.CancellationToken);
        Assert.NotNull(overWindow.Plan);
        Assert.True(overWindow.Plan!.Waypoints.Count > 2);
        Assert.DoesNotContain(SampleTrack(overWindow.Plan.Waypoints, 100), p =>
            p.Latitude is >= 0.022 and <= 0.028 && p.Longitude is >= 0.018 and <= 0.032);
    }

    [Fact]
    public void Hard_blocks_must_review_cyclone_radius_and_reports_weather_or_cyclone_blockage()
    {
        // Route runs east across a narrow land-walled channel (lat 0.020..0.030) from lon 0.004 to lon 0.046.
        // A storm sits directly in the channel at (0.025, 0.025) with a 0.4 NM (~740 m) 50 kt radius,
        // sealing the channel completely.
        var mask = new FunctionWaterMask(p => p.Latitude is >= 0.020 and <= 0.030 ? WaterMaskClass.Water : WaterMaskClass.Land);
        var depth = new FunctionDepthSource((lat, _) => lat is >= 0.020 and <= 0.030 ? 20f : float.NaN);
        var stormCentre = new GeoPosition(0.025, 0.025);
        var cyclone = new SyntheticCyclone(
            T0,
            T0.AddHours(12),
            stormCentre,
            [
                new RouteCycloneRadii(TropicalCycloneRadius.Knots50, 0.4, 0.4, 0.4, 0.4),
            ]);
        var sources = new RouteCheckSources { WaterMask = mask, Depth = depth, Cyclones = [cyclone] };

        // Default cyclone settings: MustReviewInside = Knots50 -> hard-blocked!
        var blocked = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.025, 0.004), new(0.025, 0.046)], 2)
            {
                CellMeters = 40,
                At = T0,
                Weather = new RoutePlanWeather(),
            },
            TestContext.Current.CancellationToken);

        Assert.Null(blocked.Plan);
        Assert.NotNull(blocked.Failure);
        Assert.Equal("no_navigable_way", blocked.Failure!.Reason);
        Assert.NotNull(blocked.Failure.Blockage);
        Assert.Equal("weather_or_cyclone", blocked.Failure.Blockage!.Kind);

        // Setting MustReviewInside = null ("never") downgrades the 50 kt radius to a soft penalty, so it can cross.
        var soft = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.025, 0.004), new(0.025, 0.046)], 2)
            {
                CellMeters = 40,
                At = T0,
                Weather = new RoutePlanWeather
                {
                    Cyclones = new TropicalCycloneCheckSettings { CheckAgainst = TropicalCycloneRadius.Knots34, MustReviewInside = null },
                },
            },
            TestContext.Current.CancellationToken);

        Assert.NotNull(soft.Plan);
    }

    [Fact]
    public void Detours_around_cyclone_50kt_radius_and_cone_and_keeps_stop_in_berth_reachable()
    {
        var stormCentre = new GeoPosition(0.025, 0.025);
        var cyclone = new SyntheticCyclone(
            T0,
            T0.AddHours(12),
            stormCentre,
            [
                new RouteCycloneRadii(TropicalCycloneRadius.Knots34, 0.6, 0.6, 0.6, 0.6),
                new RouteCycloneRadii(TropicalCycloneRadius.Knots50, 0.35, 0.35, 0.35, 0.35),
            ],
            inCone: p => p.Latitude is >= 0.021 and <= 0.029 && p.Longitude is >= 0.015 and <= 0.035);
        var sources = OpenWaterSources(cyclones: [cyclone]);

        // Open water detour around the storm.
        var detour = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.025, 0.004), new(0.025, 0.046)], 2)
            {
                CellMeters = 40,
                At = T0,
                Weather = new RoutePlanWeather(),
            },
            TestContext.Current.CancellationToken);
        Assert.NotNull(detour.Plan);
        Assert.True(detour.Plan!.Waypoints.Count > 2);
        var radius50Meters = 0.35 * PassageGeodesy.MetersPerNauticalMile;
        Assert.All(SampleTrack(detour.Plan.Waypoints, 80), p =>
            Assert.True(PassageGeodesy.GreatCircleDistanceMeters(stormCentre, p) > radius50Meters * 0.9));

        // Stop inside the 50 kt radius remains reachable because hard blocks downgrade inside berth radius.
        var toInsideStorm = RoutePlanner.Plan(
            sources,
            new RoutePlanRequest([new(0.025, 0.004), new(0.025, 0.0235)], 2)
            {
                CellMeters = 40,
                BerthRadiusMeters = 500,
                At = T0,
                Weather = new RoutePlanWeather(),
            },
            TestContext.Current.CancellationToken);
        Assert.NotNull(toInsideStorm.Plan);
    }

    [Fact]
    public void Validates_weather_limits()
    {
        var sources = OpenWaterSources();
        GeoPosition[] stops = [new(0.01, 0.01), new(0.01, 0.02)];

        Assert.Throws<ArgumentException>(() => RoutePlanner.Plan(
            sources,
            new RoutePlanRequest(stops, 2) { Weather = new RoutePlanWeather { MaxWindKnots = 0 } },
            TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => RoutePlanner.Plan(
            sources,
            new RoutePlanRequest(stops, 2) { Weather = new RoutePlanWeather { MaxWindKnots = double.NaN } },
            TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => RoutePlanner.Plan(
            sources,
            new RoutePlanRequest(stops, 2) { Weather = new RoutePlanWeather { MaxWaveHeightMeters = -1 } },
            TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => RoutePlanner.Plan(
            sources,
            new RoutePlanRequest(stops, 2) { Weather = new RoutePlanWeather { MaxWaveHeightMeters = double.PositiveInfinity } },
            TestContext.Current.CancellationToken));
    }

    private static List<GeoPosition> SampleTrack(IReadOnlyList<GeoPosition> points, double stepMeters)
    {
        var samples = new List<GeoPosition>();
        for (var i = 1; i < points.Count; i++)
        {
            var len = PassageGeodesy.RhumbDistanceMeters(points[i - 1], points[i]);
            var n = Math.Max(1, (int)Math.Ceiling(len / stepMeters));
            for (var s = i == 1 ? 0 : 1; s <= n; s++)
            {
                samples.Add(PassageGeodesy.RhumbInterpolate(points[i - 1], points[i], (double)s / n));
            }
        }

        return samples;
    }

    private sealed class OpenWaterMask : IWaterMask
    {
        public WaterMaskClass Classify(GeoPosition position) => WaterMaskClass.Water;

        public void Classify(WaterMaskGrid grid, Span<WaterMaskClass> result) => result.Fill(WaterMaskClass.Water);
    }

    private sealed class FunctionWaterMask(Func<GeoPosition, WaterMaskClass> classify) : IWaterMask
    {
        public WaterMaskClass Classify(GeoPosition position) => classify(position);

        public void Classify(WaterMaskGrid grid, Span<WaterMaskClass> result)
        {
            for (var r = 0; r < grid.Rows; r++)
            {
                var lat = grid.South + (r * grid.LatitudeStep);
                for (var c = 0; c < grid.Columns; c++)
                {
                    var lon = (((grid.West + (c * grid.LongitudeStep)) + 540) % 360) - 180;
                    result[(r * grid.Columns) + c] = classify(new GeoPosition(lat, lon));
                }
            }
        }
    }

    private sealed class ConstantDepthSource(float depth) : IChartedDepthSource
    {
        public double? FinestGridSpacingMeters(BoundingBox extent) => null;

        public ChartedDepth? Sample(GeoPosition position) => new(depth, ChartedDepthKind.DepthArea);

        public ChartedDepth? SampleBathymetry(GeoPosition position) => null;

        public void Sample(WaterMaskGrid grid, Span<float> depthMeters) => depthMeters.Fill(depth);
    }

    private sealed class FunctionDepthSource(Func<double, double, float> depthAt) : IChartedDepthSource
    {
        public double? FinestGridSpacingMeters(BoundingBox extent) => null;

        public ChartedDepth? Sample(GeoPosition position)
        {
            var d = depthAt(position.Latitude, position.Longitude);
            return float.IsNaN(d) ? null : new ChartedDepth(d, ChartedDepthKind.DepthArea);
        }

        public ChartedDepth? SampleBathymetry(GeoPosition position) => null;

        public void Sample(WaterMaskGrid grid, Span<float> depthMeters)
        {
            for (var r = 0; r < grid.Rows; r++)
            {
                var lat = grid.South + (r * grid.LatitudeStep);
                for (var c = 0; c < grid.Columns; c++)
                {
                    var lon = (((grid.West + (c * grid.LongitudeStep)) + 540) % 360) - 180;
                    depthMeters[(r * grid.Columns) + c] = depthAt(lat, lon);
                }
            }
        }
    }

    private sealed class SyntheticWeatherSource(
        Func<GeoPosition, DateTimeOffset, double>? windAt = null,
        Func<GeoPosition, DateTimeOffset, double>? waveAt = null,
        IReadOnlyList<DateTimeOffset>? steps = null) : IRouteWeatherSource
    {
        private readonly IReadOnlyList<DateTimeOffset> _steps = steps ?? [T0];

        public bool Carries(WeatherQuantity quantity) => quantity switch
        {
            WeatherQuantity.WindSpeed => windAt is not null,
            WeatherQuantity.SignificantWaveHeight => waveAt is not null,
            _ => false,
        };

        public IReadOnlyList<IRouteWeatherSeries> Locate(GeoPosition position, WeatherQuantity quantity)
        {
            var fn = quantity switch
            {
                WeatherQuantity.WindSpeed => windAt,
                WeatherQuantity.SignificantWaveHeight => waveAt,
                _ => null,
            };
            return fn is null ? [] : [new SyntheticSeries(_steps, step => fn(position, step))];
        }

        private sealed class SyntheticSeries(IReadOnlyList<DateTimeOffset> steps, Func<DateTimeOffset, double> valueAt) : IRouteWeatherSeries
        {
            public RouteWeatherSourceInfo Source { get; } = new("wx-synth", steps[0]);

            public IReadOnlyList<DateTimeOffset> Steps => steps;

            public double? ValueAt(int stepIndex) => valueAt(steps[stepIndex]);
        }
    }

    private sealed class SyntheticCyclone(
        DateTimeOffset forecastStart,
        DateTimeOffset forecastEnd,
        GeoPosition centre,
        IReadOnlyList<RouteCycloneRadii> radii,
        Func<GeoPosition, bool>? inCone = null) : IRouteCyclone
    {
        public RouteCycloneInfo Info { get; } = new("tc-synth", "AL992026", "TEST", "01", forecastStart);

        public DateTimeOffset ForecastStart => forecastStart;

        public DateTimeOffset ForecastEnd => forecastEnd;

        public IReadOnlyList<GeoPosition> Track { get; } = [centre];

        public RouteCycloneAt? At(DateTimeOffset time) =>
            time >= forecastStart && time <= forecastEnd
                ? new RouteCycloneAt(time, centre, RouteCycloneBasis.Forecast, radii, "H")
                : null;

        public bool InCone(GeoPosition position) => inCone?.Invoke(position) ?? false;
    }
}
