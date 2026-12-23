using System.Text;

namespace EncDotNet.S100.ExchangeSets.Tests;

/// <summary>
/// How <c>temporalExtent</c> and <c>optimumDisplayScale</c> are read from
/// dataset discovery metadata (S-100 Part 17).
/// </summary>
public class TemporalExtentReadingTests
{
    [Fact]
    public void Reads_the_datasets_and_each_coverages_period_and_optimum_scale()
    {
        // 24:00:00 is the end of the day, as in Part 17's own second example.
        var dataset = ReadDataset("""
            <XC:temporalExtent>
              <XC:timeInstantBegin>2026-07-03T12:00:00Z</XC:timeInstantBegin>
              <XC:timeInstantEnd>2026-07-10T24:00:00Z</XC:timeInstantEnd>
            </XC:temporalExtent>
            <XC:dataCoverage>
              <XC:temporalExtent><XC:timeInstantBegin>2026-07-03T12:00:00+02:00</XC:timeInstantBegin></XC:temporalExtent>
              <XC:optimumDisplayScale>25000</XC:optimumDisplayScale>
              <XC:maximumDisplayScale>12000</XC:maximumDisplayScale>
              <XC:minimumDisplayScale>45000</XC:minimumDisplayScale>
            </XC:dataCoverage>
            """);

        Assert.Equal(new TemporalExtent(Utc(3, 12), Utc(11, 0)), dataset.TemporalExtent);
        var coverage = Assert.Single(dataset.DataCoverages);
        Assert.Equal(new TemporalExtent(Utc(3, 10), null), coverage.TemporalExtent);
        Assert.Equal(25000, coverage.OptimumDisplayScale);
        Assert.Equal(12000, coverage.MaximumDisplayScale);
        Assert.Equal(45000, coverage.MinimumDisplayScale);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<XC:temporalExtent/>")]
    [InlineData("<XC:temporalExtent><XC:timeInstantBegin>soon</XC:timeInstantBegin></XC:temporalExtent>")]
    public void An_absent_or_unusable_period_is_null(string body)
    {
        var dataset = ReadDataset(body + "<XC:dataCoverage><XC:optimumDisplayScale>large</XC:optimumDisplayScale></XC:dataCoverage>");

        Assert.Null(dataset.TemporalExtent);
        Assert.Null(Assert.Single(dataset.DataCoverages).OptimumDisplayScale);
    }

    private static DateTime Utc(int day, int hour) => new(2026, 7, day, hour, 0, 0, DateTimeKind.Utc);

    private static DatasetDiscoveryMetadata ReadDataset(string body)
    {
        var xml = $"""
            <XC:S100_ExchangeCatalogue xmlns:XC="http://www.iho.int/s100/xc/5.2">
              <XC:datasetDiscoveryMetadata>
                <XC:S100_DatasetDiscoveryMetadata>
                  <XC:fileName>file:/S-104/DATASET_FILES/104XX00TEST.h5</XC:fileName>
                  {body}
                </XC:S100_DatasetDiscoveryMetadata>
              </XC:datasetDiscoveryMetadata>
            </XC:S100_ExchangeCatalogue>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        return Assert.Single(ExchangeCatalogueReader.Read(stream, ExchangeCatalogueReadOptions.DiscoveryOnly).DatasetDiscoveryMetadata);
    }
}
