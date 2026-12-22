using System.Text.Json;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.TestSupport;
using EncDotNet.S57.ExchangeSets;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// <c>s100 validate</c> on an S-57 exchange set (<c>ENC_ROOT/CATALOG.031</c>):
/// integrity verification plus the IHO S-58 checks, the §3.3 exchange-set
/// checks among them. The cell is the committed NOAA fixture, catalogued in a
/// temporary <c>ENC_ROOT</c>.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ValidateS57ExchangeSetCommandTests : IDisposable
{
    private readonly string _volume = Directory.CreateTempSubdirectory("s100-validate-s57-set-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_volume, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void Json_report_carries_the_s58_exchange_set_checks()
    {
        var root = WriteExchangeSet(volume: "V01X01");

        var (_, stdout) = RunCapturingStdout(["validate", root, "--format", "json"]);

        using var doc = JsonDocument.Parse(stdout);
        var payload = doc.RootElement;
        Assert.Equal("S-57", payload.GetProperty("product").GetString());
        Assert.True(payload.GetProperty("integrityVerified").GetBoolean());
        var validation = payload.GetProperty("validation");
        Assert.True(validation.GetProperty("rulesEvaluated").GetInt32() > 18);
        Assert.DoesNotContain(
            validation.GetProperty("findings").EnumerateArray(),
            f => f.GetProperty("ruleId").GetString() is "S58-1012" or "S58-1013" or "S58-1014" or "S58-1016" or "S58-1017");
    }

    [Fact]
    public void Text_report_with_every_finding_suppressed_names_the_exchange_set()
    {
        var root = WriteExchangeSet(volume: "V01X01");
        var report = Path.Combine(_volume, "report.txt");

        int exit = CliApp.Build().Run(["validate", root, "--suppress", "*", "--output", report], TestContext.Current.CancellationToken);

        Assert.Equal(0, exit);
        Assert.Contains("S-57 exchange set", File.ReadAllText(report));
    }

    [Fact]
    public void A_wrong_volume_name_is_reported_and_fails()
    {
        var root = WriteExchangeSet(volume: "W01X01");

        var (exit, stdout) = RunCapturingStdout(["validate", root, "--format", "json"]);

        using var doc = JsonDocument.Parse(stdout);
        var findings = doc.RootElement.GetProperty("validation").GetProperty("findings").EnumerateArray().ToList();
        var volume = Assert.Single(findings, f => f.GetProperty("ruleId").GetString() == "S58-1013");
        Assert.Equal("Critical", volume.GetProperty("severity").GetString());
        Assert.Equal(6, exit);
    }

    [Fact]
    public void Suppressing_a_check_drops_it_from_the_exchange_set_report()
    {
        var root = WriteExchangeSet(volume: "W01X01");

        var (_, stdout) = RunCapturingStdout(["validate", root, "--format", "json", "--suppress", "S58-1013"]);

        using var doc = JsonDocument.Parse(stdout);
        var validation = doc.RootElement.GetProperty("validation");
        Assert.DoesNotContain(validation.GetProperty("findings").EnumerateArray(), f => f.GetProperty("ruleId").GetString() == "S58-1013");
        Assert.True(validation.GetProperty("suppressedCount").GetInt32() > 0);
    }

    private string WriteExchangeSet(string volume)
    {
        var root = Directory.CreateDirectory(Path.Combine(_volume, "ENC_ROOT")).FullName;
        var cell = SyntheticS57Cell.Write(root, "US5MA1BO.000", productSpecification: 1);
        S57CatalogWriter.WriteToFile(Path.Combine(root, "CATALOG.031"), new S57Catalog
        {
            Entries =
            [
                new S57CatalogEntry { RecordName = "CD", RecordId = 1, FileName = "CATALOG.031", Volume = "V01X01", Implementation = "ASC" },
                new S57CatalogEntry
                {
                    RecordName = "CD",
                    RecordId = 2,
                    FileName = "US5MA1BO.000",
                    Volume = volume,
                    Implementation = "BIN",
                    CrcChecksum = S57CatalogWriter.ComputeCrc(File.ReadAllBytes(cell)),
                },
            ],
        });
        return root;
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
