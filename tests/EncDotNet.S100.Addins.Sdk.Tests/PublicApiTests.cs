using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Addins.Sdk.Tests;

public sealed class PublicApiTests
{
    [Fact]
    public void Public_api_matches_baseline() =>
        PublicApiBaseline.Verify(typeof(AddinApplication).Assembly);

    [Fact]
    public void Ais_public_api_matches_baseline() =>
        PublicApiBaseline.Verify(typeof(Ais.AisProvider).Assembly);

    [Fact]
    public void Alerts_public_api_matches_baseline() =>
        PublicApiBaseline.Verify(typeof(Alerts.AlertProvider).Assembly);

    [Fact]
    public void Fleet_public_api_matches_baseline() =>
        PublicApiBaseline.Verify(typeof(Fleet.FleetProvider).Assembly);

    [Fact]
    public void Position_public_api_matches_baseline() =>
        PublicApiBaseline.Verify(typeof(Position.PositionProvider).Assembly);

    [Fact]
    public void Routes_public_api_matches_baseline() =>
        PublicApiBaseline.Verify(typeof(Routes.RouteProvider).Assembly);

    [Fact]
    public void Sonar_public_api_matches_baseline() =>
        PublicApiBaseline.Verify(typeof(Sonar.SonarProvider).Assembly);

    [Fact]
    public void Testing_public_api_matches_baseline() =>
        PublicApiBaseline.Verify(typeof(Testing.AddinTestHost).Assembly);
}
