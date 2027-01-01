using EncDotNet.S100.Viewer.Diagnostics;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>What a feedback report must never carry (<see cref="FeedbackRedactor"/>).</summary>
public class FeedbackRedactorTests
{
    [Theory]
    // Folders go; the file's own name stays.
    [InlineData("Could not open /Users/alice/Charts/US5MA1BO.000: damaged", "Could not open US5MA1BO.000: damaged")]
    [InlineData("Could not open '/Volumes/Client Name/My Charts/US5MA1BO.000'.", "Could not open 'US5MA1BO.000'.")]
    [InlineData("Could not open /Volumes/Client Name/US5MA1BO.000 now", "Could not open US5MA1BO.000 now")]
    [InlineData("Could not read ~/Charts/a.gml", "Could not read a.gml")]
    [InlineData(@"Could not open C:\Users\Alice B\Charts\US5MA1BO.000: damaged", "Could not open US5MA1BO.000: damaged")]
    [InlineData(@"Could not open \\server\share\x.h5", "Could not open x.h5")]
    [InlineData("Folder /Users/alice/Charts is missing", "Folder <path> is missing")]
    [InlineData("   at A.B() in /_/src/EncDotNet.S100.Core/X.cs:line 12", "   at A.B() in X.cs:line 12")]
    [InlineData("from file:///Users/alice/My%20Charts/a.xml!", "from <path>")]
    // Addresses.
    [InlineData("GET https://user:pw@charts.example.com/v1?token=abc failed", "GET <address> failed")]
    [InlineData("Connected to wss://stream.example.com/v0/stream.", "Connected to <address>")]
    [InlineData("No such host is known. (ais.example.com:443)", "No such host is known. (<address>)")]
    [InlineData("Connection refused (myserver:5000)", "Connection refused (<address>)")]
    [InlineData("Connection refused 192.168.1.20:10110", "Connection refused <address>")]
    [InlineData("Connection refused [fe80::1c2b:3aff:fe4d:5e6f]:10110", "Connection refused <address>")]
    [InlineData("Listening on ::1", "Listening on <address>")]
    [InlineData("Mail alice@example.com", "Mail <email>")]
    // Credentials.
    [InlineData("Authorization: Bearer abcdef123456", "Authorization: Bearer <removed>")]
    [InlineData("apiKey=abc123, retry", "apiKey=<removed>, retry")]
    [InlineData("\"password\": \"hun ter2\"", "\"password\": <removed>")]
    // Positions and ships.
    [InlineData("Ship 244670316 at 52.12345, 4.54321", "Ship <MMSI> at <position>")]
    [InlineData("lat=52.1 lon=-4.5", "lat=<position> lon=<position>")]
    public void Removes_what_a_public_report_must_not_carry(string text, string expected) =>
        Assert.Equal(expected, FeedbackRedactor.Redact(text));

    [Theory]
    [InlineData("System.InvalidOperationException: The S-101 feature DepthArea/depthRangeMinimumValue has no value.")]
    [InlineData("   at EncDotNet.S100.Viewer.X.<>c.<Run>b__0(String key, CancellationToken token)")]
    [InlineData("Could not load file or assembly 'A, Version=10.0.0.0, Culture=neutral, PublicKeyToken=null'")]
    [InlineData("SND2106: Protected dataset '101ZZ00MIXNW.000' is edition 2, but its permit is for edition 1.")]
    [InlineData("2027-01-01T10:20:30.1234567+01:00 took 12.50 ms, 1234 items, 50% and/or 3 / 4")]
    [InlineData("HRESULT 0x80131500, type application/json")]
    public void Keeps_what_helps_to_find_the_problem(string text) =>
        Assert.Equal(text, FeedbackRedactor.Redact(text));

    [Fact]
    public void Is_quick_on_long_text()
    {
        var text = string.Concat(Enumerable.Repeat("a b/c d:e.f ", 20_000)) + new string('/', 5_000) + new string('1', 5_000);
        var started = System.Diagnostics.Stopwatch.StartNew();

        FeedbackRedactor.Redact(text);

        Assert.True(started.Elapsed < TimeSpan.FromSeconds(5), $"Took {started.Elapsed}");
    }
}
