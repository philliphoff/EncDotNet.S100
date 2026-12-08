using EncDotNet.S100.TestSupport;

namespace EncDotNet.S100.Tracking.Tests;

public sealed class PublicApiTests
{
    [Fact]
    public void Public_api_matches_baseline() =>
        PublicApiBaseline.Verify(typeof(TargetTracker).Assembly);
}
