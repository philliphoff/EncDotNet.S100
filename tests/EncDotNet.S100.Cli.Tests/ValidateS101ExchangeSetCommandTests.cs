using System.Globalization;
using System.Text;
using System.Text.Json;
using EncDotNet.S100.Cli.Infrastructure;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// <c>s100 validate</c> on an S-100 exchange set holding an S-101 cell: the
/// cell is checked against S-158:101 with its catalogue metadata, so check
/// <c>101_0008</c> compares the catalogue's bounding box with the cell's
/// DataCoverage. The cell is synthetic (<see cref="SyntheticS101Cell"/>).
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ValidateS101ExchangeSetCommandTests : IDisposable
{
    private static readonly SyntheticS101Cell.Box Coverage = new(West: 1.0, South: 50.0, East: 1.1, North: 50.1);

    private readonly string _root = Directory.CreateTempSubdirectory("s100-validate-s101-set-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void Catalogue_bounding_box_that_isnt_the_coverage_is_reported()
    {
        WriteExchangeSet(north: 50.5);

        var (exit, stdout) = RunCapturingStdout(["validate", _root, "--format", "json"]);

        using var doc = JsonDocument.Parse(stdout);
        var validation = doc.RootElement.GetProperty("validation");
        var finding = Assert.Single(validation.GetProperty("findings").EnumerateArray(), f => f.GetProperty("ruleId").GetString() == "S158-101-101_0008");
        Assert.Equal("101AA00TEST.000", finding.GetProperty("datasetId").GetString());
        Assert.Equal(6, exit);
    }

    [Fact]
    public void Catalogue_bounding_box_that_is_the_coverage_passes_0008()
    {
        WriteExchangeSet(north: Coverage.North);

        var (_, stdout) = RunCapturingStdout(["validate", _root, "--format", "json"]);

        using var doc = JsonDocument.Parse(stdout);
        var validation = doc.RootElement.GetProperty("validation");
        Assert.True(validation.GetProperty("rulesEvaluated").GetInt32() > 100);
        Assert.DoesNotContain(validation.GetProperty("findings").EnumerateArray(), f => f.GetProperty("ruleId").GetString() == "S158-101-101_0008");
    }

    private void WriteExchangeSet(double north)
    {
        SyntheticS101Cell.Write(_root, "101AA00TEST.000", Coverage, minimumDisplayScale: 90_000, land: null);
        var xml = string.Create(CultureInfo.InvariantCulture, $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <S100XC:S100_ExchangeCatalogue xmlns:S100XC="http://www.iho.int/s100/xc/5.0">
                <S100XC:identifier>
                    <S100XC:identifier>TEST</S100XC:identifier>
                    <S100XC:dateTime>2026-12-01</S100XC:dateTime>
                </S100XC:identifier>
                <S100XC:datasetDiscoveryMetadata>
                    <S100XC:S100_DatasetDiscoveryMetadata>
                        <S100XC:fileName>101AA00TEST.000</S100XC:fileName>
                        <S100XC:productSpecification>
                            <S100XC:productIdentifier>S-101</S100XC:productIdentifier>
                        </S100XC:productSpecification>
                        <S100XC:boundingBox>
                            <S100XC:westBoundLongitude>{Coverage.West}</S100XC:westBoundLongitude>
                            <S100XC:eastBoundLongitude>{Coverage.East}</S100XC:eastBoundLongitude>
                            <S100XC:southBoundLatitude>{Coverage.South}</S100XC:southBoundLatitude>
                            <S100XC:northBoundLatitude>{north}</S100XC:northBoundLatitude>
                        </S100XC:boundingBox>
                    </S100XC:S100_DatasetDiscoveryMetadata>
                </S100XC:datasetDiscoveryMetadata>
            </S100XC:S100_ExchangeCatalogue>
            """);
        File.WriteAllText(Path.Combine(_root, "CATALOG.XML"), xml, Encoding.UTF8);
    }

    private static (int Exit, string Stdout) RunCapturingStdout(string[] args)
    {
        var original = Console.Out;
        var buffer = new StringWriter();
        Console.SetOut(buffer);
        try
        {
            int exit = CliApp.Build().Run(args);
            return (exit, buffer.ToString());
        }
        finally
        {
            Console.SetOut(original);
        }
    }
}
