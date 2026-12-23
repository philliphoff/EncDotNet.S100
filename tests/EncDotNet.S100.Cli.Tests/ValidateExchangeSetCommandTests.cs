using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Datasets.Pipelines.Validation;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.ExchangeSets.Validation;
using EncDotNet.S100.Testing;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// End-to-end tests for <c>s100 validate &lt;exchange-set&gt;</c>, which
/// integrity-verifies an exchange set (S-100 Edition 5.2.1 Part 15) rather than
/// running a single-dataset rule pack. Synthetic exchange sets are built in a
/// temp directory — no real ENC data is committed.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ValidateExchangeSetCommandTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("s100-xs-validate-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void Validate_unsigned_intact_exchange_set_fails_the_critical_signature_checks()
    {
        WriteFile("data.000", "hello"u8.ToArray());
        WriteCatalogue(DatasetEntry("data.000"));

        var (exit, stdout) = RunCapturingStdout(["validate", _root, "--format", "json"]);

        Assert.Equal(6, exit);
        using var doc = JsonDocument.Parse(stdout);
        // Verification has nothing to fail; S-158:100 100_0268 and 100_0275 do.
        Assert.True(doc.RootElement.GetProperty("valid").GetBoolean());
        var rules = RuleIds(doc);
        Assert.Contains("S158-100-100_0268", rules);
        Assert.Contains("S158-100-100_0275", rules);
    }

    [Theory]
    [InlineData("S100_ROOT", "folder")]
    [InlineData("S100_ROOT", "parent")]
    [InlineData("S100_ROOT", "catalogue")]
    [InlineData("S100_ROOT", "zip")]
    public void Validate_a_conformant_exchange_set_returns_success(string folder, string input)
    {
        var path = WriteConformantSet(folder, input);

        var (exit, stdout) = RunCapturingStdout(["validate", path, "--format", "json"]);

        using var doc = JsonDocument.Parse(stdout);
        Assert.Empty(RuleIds(doc));
        Assert.Equal(0, exit);
        // The placeholder S-102 file can't be read.
        Assert.Equal("S158-98-98_3004", Assert.Single(doc.RootElement.GetProperty("validation").GetProperty("notChecked").EnumerateArray()).GetProperty("ruleId").GetString());
        Assert.Equal(
            S158Part100ExchangeSetRules.Default.Rules.Count + S158Part98ExchangeSetRules.Default.Rules.Count + S158Part98Rules.Default.Rules.Count,
            doc.RootElement.GetProperty("validation").GetProperty("rulesEvaluated").GetInt32());
    }

    [Fact]
    public void Validate_an_exchange_set_compares_its_datasets_unless_suppressed()
    {
        // Two S-102 datasets for the same water and scale. The files are
        // placeholders, so only the catalogue's coverages can be compared.
        var set = new ConformantExchangeSet();
        var other = set.AddDataset("S-102/DATASET_FILES/102ZZ00TEST3.h5", "S-102", "newDataset", 1, 0, "2026-11-02");
        foreach (var file in new[] { ConformantExchangeSet.Base, ConformantExchangeSet.Update, ConformantExchangeSet.Note })
        {
            set.Record(file).Remove();
            set.Files.Remove(file);
        }

        foreach (var record in new[] { set.Record(ConformantExchangeSet.Grid), other })
            record.Element(ConformantExchangeSet.Xc + "dataCoverage")?.Add(ConformantExchangeSet.E("maximumDisplayScale", "10000"));
        var path = WriteSet(set, "S100_ROOT", "folder");

        var (exit, stdout) = RunCapturingStdout(["validate", path, "--format", "json"]);

        Assert.Equal(6, exit);
        using (var doc = JsonDocument.Parse(stdout))
        {
            var validation = doc.RootElement.GetProperty("validation");
            var finding = Assert.Single(validation.GetProperty("findings").EnumerateArray());
            Assert.Equal("S158-98-98_3002", finding.GetProperty("ruleId").GetString());
            Assert.Equal("102ZZ00TEST3.h5", finding.GetProperty("datasetId").GetString());
            Assert.Equal("102ZZ00TEST2.h5", Assert.Single(finding.GetProperty("relatedDatasets").EnumerateArray()).GetProperty("datasetId").GetString());
            var notChecked = validation.GetProperty("notChecked").EnumerateArray().ToList();
            Assert.Contains(notChecked, n => n.GetProperty("ruleId").GetString() == "S158-98-98_3001"
                && n.GetProperty("datasetIds")[0].GetString() == "102ZZ00TEST2.h5"
                && n.GetProperty("reason").GetString()?.Contains("can't be read", StringComparison.Ordinal) == true);
        }

        (exit, stdout) = RunCapturingStdout(["validate", path, "--format", "json", "--suppress", "S158-98-*"]);

        Assert.Equal(0, exit);
        using (var doc = JsonDocument.Parse(stdout))
        {
            Assert.Empty(RuleIds(doc));
            Assert.Equal(0, doc.RootElement.GetProperty("validation").GetProperty("notChecked").GetArrayLength());
        }
    }

    [Theory]
    [InlineData("S-104", 179.95, true)] // Grid points past 180°
    [InlineData("S-104", 179.904, true)] // Only the edge of the last cells
    [InlineData("S-104", 179.9, false)] // Up to 180°
    [InlineData("S-111", 179.95, true)]
    [InlineData("S-111", 179.9, false)]
    public void Validate_reports_a_grid_past_180_degrees_in_an_exchange_set(string product, double west, bool reported)
    {
        var set = new ConformantExchangeSet();
        var path = $"{product}/DATASET_FILES/{product[2..]}ZZ00_GRID.h5";
        set.Files[path] = OutOfRangeGrids.Write(product, west);
        set.AddDataset(path, product, "newDataset", 1, 0, "2026-11-02");

        var (_, stdout) = RunCapturingStdout(["validate", WriteSet(set, "S100_ROOT", "folder"), "--format", "json"]);

        // An exchange set's grids aren't checked with their own rule packs, so nothing else says it.
        using var doc = JsonDocument.Parse(stdout);
        var findings = doc.RootElement.GetProperty("validation").GetProperty("findings").EnumerateArray()
            .Where(f => f.GetProperty("ruleId").GetString() == "S158-98-98_4001").ToList();
        Assert.Equal(reported ? 1 : 0, findings.Count);
        Assert.All(findings, f => Assert.Equal($"{product[2..]}ZZ00_GRID.h5", f.GetProperty("datasetId").GetString()));
        Assert.DoesNotContain(
            doc.RootElement.GetProperty("validation").GetProperty("notChecked").EnumerateArray(),
            n => n.GetProperty("ruleId").GetString() == "S158-98-98_4001"
                && n.GetProperty("datasetIds").EnumerateArray().Any(d => d.GetString() == $"{product[2..]}ZZ00_GRID.h5"));
    }

    [Fact]
    public void Validate_reports_the_name_of_the_folder_that_should_be_S100_ROOT()
    {
        var path = WriteConformantSet("DATA", "folder");

        var (exit, stdout) = RunCapturingStdout(["validate", path, "--format", "json"]);

        using var doc = JsonDocument.Parse(stdout);
        Assert.Equal(["S158-100-100_0269"], RuleIds(doc));
        Assert.Equal(6, exit);
    }

    [Fact]
    public void Validate_a_set_of_two_products_reports_both_and_each_fault_once()
    {
        // The S-101 update is dated before its base, which S-158:101 101_2005
        // and S-158:100 100_0289 both check. The cells here are placeholders,
        // so only the exchange-set check can say so.
        var set = new ConformantExchangeSet();
        set.Record(ConformantExchangeSet.Update).Element(ConformantExchangeSet.Xc + "issueDate")?.SetValue("2026-10-01");
        set.Record(ConformantExchangeSet.Grid).Element(ConformantExchangeSet.Xc + "purpose")?.SetValue("reissue");
        var path = WriteSet(set, "S100_ROOT", "folder");

        var (_, stdout) = RunCapturingStdout(["validate", path, "--format", "json"]);

        using var doc = JsonDocument.Parse(stdout);
        var rules = RuleIds(doc);
        Assert.Single(rules, "S158-100-100_0289");
        Assert.Single(rules, "S158-100-100_0288");
        Assert.Contains("S101-READ", rules);
    }

    [Fact]
    public void Validate_text_reports_the_findings_and_their_files()
    {
        var path = WriteConformantSet("DATA", "folder");
        var report = Path.Combine(_root, "report.txt");

        int exit = CliApp.Build().Run(["validate", path, "--output", report], TestContext.Current.CancellationToken);

        Assert.Equal(6, exit);
        Assert.Contains("100_0269", File.ReadAllText(report));

        exit = CliApp.Build().Run(["validate", path, "--output", report, "--suppress", "S158-100-100_0269"], TestContext.Current.CancellationToken);
        Assert.Equal(0, exit);
        Assert.Contains("S-100 exchange set", File.ReadAllText(report));
    }

    [Fact]
    public void Validate_reports_a_catalogue_that_cannot_be_read()
    {
        File.WriteAllText(Path.Combine(_root, "CATALOG.XML"), "<S100_ExchangeCatalogue");

        var (exit, stdout) = RunCapturingStdout(["validate", _root, "--format", "json"]);

        Assert.Equal(6, exit);
        using var doc = JsonDocument.Parse(stdout);
        Assert.False(doc.RootElement.GetProperty("valid").GetBoolean());
        Assert.Contains("S158-100-100_0300", RuleIds(doc));
        Assert.Equal(6, CliApp.Build().Run(["validate", _root], TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Validate_exchange_set_via_catalogue_path_verifies_it()
    {
        WriteFile("data.000", "hello"u8.ToArray());
        WriteCatalogue(DatasetEntry("data.000"));

        var (_, stdout) = RunCapturingStdout(["validate", Path.Combine(_root, "CATALOG.XML"), "--format", "json"]);

        using var doc = JsonDocument.Parse(stdout);
        Assert.Equal(1, doc.RootElement.GetProperty("fileCount").GetInt32());
        Assert.True(doc.RootElement.GetProperty("valid").GetBoolean());
    }

    [Fact]
    public void Validate_missing_file_fails_with_findings_exit_code()
    {
        // Catalogue references a file that is not present on disk.
        WriteCatalogue(DatasetEntry("missing.000"));

        var (exit, stdout) = RunCapturingStdout(["validate", _root, "--format", "json"]);

        Assert.Equal(6, exit);
        using var doc = JsonDocument.Parse(stdout);
        var root = doc.RootElement;
        Assert.Equal("exchange-set", root.GetProperty("kind").GetString());
        Assert.False(root.GetProperty("valid").GetBoolean());
        Assert.True(root.GetProperty("hasMissingFiles").GetBoolean());
        var file = root.GetProperty("files")[0];
        Assert.Equal("FileMissing", file.GetProperty("checksumOutcome").GetString());
        Assert.Empty(file.GetProperty("signatures").EnumerateArray());
    }

    [Fact]
    public void Validate_checksum_mismatch_fails_with_findings_exit_code()
    {
        WriteFile("data.000", "actual content"u8.ToArray());
        var wrongHash = "urn:mrn:iho:s100:hash:sha256:" + Sha256Hex("different content"u8.ToArray());
        WriteCatalogue(DatasetEntry("data.000", wrongHash));

        var (exit, stdout) = RunCapturingStdout(["validate", _root, "--format", "json"]);

        Assert.Equal(6, exit);
        using var doc = JsonDocument.Parse(stdout);
        var root = doc.RootElement;
        Assert.True(root.GetProperty("hasChecksumMismatches").GetBoolean());
        var file = root.GetProperty("files")[0];
        Assert.Equal("ChecksumMismatch", file.GetProperty("checksumOutcome").GetString());
        Assert.Equal(Sha256Hex("actual content"u8.ToArray()), file.GetProperty("computedSha256").GetString());
    }

    [Fact]
    public void Validate_matching_checksum_is_verified()
    {
        var content = "verified content"u8.ToArray();
        WriteFile("data.000", content);
        WriteCatalogue(DatasetEntry("data.000", "urn:mrn:iho:s100:hash:sha256:" + Sha256Hex(content)));

        var (_, stdout) = RunCapturingStdout(["validate", _root, "--format", "json"]);

        using var doc = JsonDocument.Parse(stdout);
        Assert.True(doc.RootElement.GetProperty("valid").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("integrityVerified").GetBoolean());
        Assert.Equal("Ok", doc.RootElement.GetProperty("files")[0].GetProperty("checksumOutcome").GetString());
    }

    [Fact]
    public void Validate_unsigned_set_in_strict_mode_fails()
    {
        WriteFile("data.000", "hello"u8.ToArray());
        WriteCatalogue(DatasetEntry("data.000"));

        // Strict treats unsigned / no-checksum files as failures.
        int exit = CliApp.Build().Run(["validate", _root, "--strict"], TestContext.Current.CancellationToken);

        Assert.Equal(6, exit);
    }

    [Fact]
    public void ExchangeSetInput_does_not_flag_a_plain_dataset_file()
    {
        var dataset = Path.Combine(_root, "data.000");
        File.WriteAllText(dataset, "not a catalogue");

        Assert.False(ExchangeSetInput.LooksLikeExchangeSet(dataset));
    }

    [Fact]
    public void Validate_signed_set_without_trust_root_reports_unverified_signer()
    {
        var path = WriteConformantSet("S100_ROOT", "folder");

        var (exit, stdout) = RunCapturingStdout(["validate", path, "--format", "json"]);

        Assert.Equal(0, exit);
        using var doc = JsonDocument.Parse(stdout);
        Assert.True(doc.RootElement.GetProperty("hasUnverifiedSigners").GetBoolean());
        Assert.Equal("SignatureValidUntrusted", SignatureOutcome(doc));
    }

    [Fact]
    public void Validate_signed_set_with_its_trust_root_reports_verified()
    {
        var path = WriteConformantSet("S100_ROOT", "folder");
        var rootPath = Path.Combine(_root, "..", Path.GetFileName(_root) + "-sa.pem");
        File.WriteAllText(rootPath, TestSigningScheme.Shared.Root.ExportCertificatePem());

        try
        {
            // Not --strict, which fails a file with no declared hash.
            var (exit, stdout) = RunCapturingStdout(["validate", path, "--format", "json", "--trust-root", rootPath]);

            Assert.Equal(0, exit);
            using var doc = JsonDocument.Parse(stdout);
            Assert.False(doc.RootElement.GetProperty("hasUnverifiedSigners").GetBoolean());
            Assert.Equal("Ok", SignatureOutcome(doc));
        }
        finally
        {
            File.Delete(rootPath);
        }
    }

    [Fact]
    public void Validate_signed_set_with_another_trust_root_fails_in_strict_mode()
    {
        using var scheme = WriteSignedExchangeSet();
        using var other = new SignedScheme();
        var rootPath = Path.Combine(_root, "..", Path.GetFileName(_root) + "-other.pem");
        File.WriteAllText(rootPath, other.Root.ExportCertificatePem());

        try
        {
            var (exit, stdout) = RunCapturingStdout(["validate", _root, "--format", "json", "--strict", "--trust-root", rootPath]);

            Assert.Equal(6, exit);
            using var doc = JsonDocument.Parse(stdout);
            Assert.Equal("SignatureValidUntrusted", SignatureOutcome(doc));
        }
        finally
        {
            File.Delete(rootPath);
        }
    }

    [Fact]
    public void Validate_rejects_a_missing_trust_root_file()
    {
        WriteFile("data.000", "hello"u8.ToArray());
        WriteCatalogue(DatasetEntry("data.000"));

        int exit = CliApp.Build().Run(
            ["validate", _root, "--trust-root", Path.Combine(_root, "missing.pem")],
            TestContext.Current.CancellationToken);

        Assert.NotEqual(0, exit);
    }

    [Fact]
    public void Validate_rejects_a_trust_root_that_is_not_a_certificate_authority()
    {
        using var scheme = WriteSignedExchangeSet();
        var rootPath = Path.Combine(_root, "..", Path.GetFileName(_root) + "-leaf.pem");
        File.WriteAllText(rootPath, scheme.DataServer.ExportCertificatePem());

        try
        {
            var (exit, _) = RunCapturingStdout(["validate", _root, "--trust-root", rootPath]);

            Assert.Equal(1, exit);
        }
        finally
        {
            File.Delete(rootPath);
        }
    }

    private static List<string?> RuleIds(JsonDocument doc) =>
        [.. doc.RootElement.GetProperty("validation").GetProperty("findings").EnumerateArray().Select(f => f.GetProperty("ruleId").GetString())];

    /// <summary>Writes the S-102 half of a <see cref="ConformantExchangeSet"/>, which has no cell to read.</summary>
    private string WriteConformantSet(string folder, string input)
    {
        var set = new ConformantExchangeSet();
        foreach (var path in new[] { ConformantExchangeSet.Base, ConformantExchangeSet.Update, ConformantExchangeSet.Note })
        {
            set.Record(path).Remove();
            set.Files.Remove(path);
        }

        return WriteSet(set, folder, input);
    }

    /// <summary>Writes the exchange set and returns the path to validate it by.</summary>
    private string WriteSet(ConformantExchangeSet set, string folder, string input)
    {
        set.Seal();
        var media = Path.Combine(_root, "media");
        foreach (var (path, content) in set.Files)
        {
            var file = Path.Combine(media, folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file) ?? media);
            File.WriteAllBytes(file, content);
        }

        switch (input)
        {
            case "parent":
                return media;
            case "catalogue":
                return Path.Combine(media, folder, "CATALOG.XML");
            case "zip":
                var archive = Path.Combine(_root, "set.zip");
                ZipFile.CreateFromDirectory(media, archive);
                return archive;
            default:
                return Path.Combine(media, folder);
        }
    }

    private static string? SignatureOutcome(JsonDocument doc) =>
        doc.RootElement.GetProperty("files")[0].GetProperty("signatureOutcome").GetString();

    /// <summary>
    /// Writes a one-dataset S-100 5.2 exchange set signed by a fresh,
    /// throwaway Scheme Administrator, and returns that scheme.
    /// </summary>
    private SignedScheme WriteSignedExchangeSet()
    {
        var content = "signed dataset"u8.ToArray();
        WriteFile("data.000", content);

        var scheme = new SignedScheme();
        using var signer = new Part15Signer(scheme.DataServer, "TEST-DS", "TEST-SA");
        var signature = signer.SignData(content, "sig-1");

        var xml = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <S100XC:S100_ExchangeCatalogue xmlns:S100XC="http://www.iho.int/s100/xc/5.2" xmlns:S100SE="http://www.iho.int/s100/se/5.2">
                <S100XC:identifier>
                    <S100XC:identifier>TEST</S100XC:identifier>
                    <S100XC:dateTime>2026-01-01</S100XC:dateTime>
                </S100XC:identifier>
                <S100XC:certificates>
                    <S100SE:schemeAdministrator id="TEST-SA"/>
                    <S100SE:certificate id="TEST-DS" issuer="TEST-SA">{Convert.ToBase64String(scheme.DataServer.RawData)}</S100SE:certificate>
                </S100XC:certificates>
                <S100XC:datasetDiscoveryMetadata>
                    <S100XC:S100_DatasetDiscoveryMetadata>
                        <S100XC:fileName>data.000</S100XC:fileName>
                        <S100XC:resourceHash>urn:mrn:iho:s100:hash:sha256:{Sha256Hex(content)}</S100XC:resourceHash>
                        <S100XC:digitalSignatureReference>ECDSA-384-SHA2</S100XC:digitalSignatureReference>
                        <S100XC:digitalSignatureValue>
                            <S100SE:S100_SE_SignatureOnData id="{signature.Id}" certificateRef="{signature.CertificateRef}" dataStatus="unencrypted">{Convert.ToBase64String(signature.Value)}</S100SE:S100_SE_SignatureOnData>
                        </S100XC:digitalSignatureValue>
                    </S100XC:S100_DatasetDiscoveryMetadata>
                </S100XC:datasetDiscoveryMetadata>
            </S100XC:S100_ExchangeCatalogue>
            """;

        File.WriteAllText(Path.Combine(_root, "CATALOG.XML"), xml, Encoding.UTF8);
        return scheme;
    }

    /// <summary>A throwaway Scheme Administrator root and the data server it issued.</summary>
    private sealed class SignedScheme : IDisposable
    {
        public SignedScheme()
        {
            var now = DateTimeOffset.UtcNow;
            using var rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP384);
            var rootRequest = new CertificateRequest("CN=Test Scheme Administrator", rootKey, HashAlgorithmName.SHA384);
            rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(
                X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.DigitalSignature, true));
            Root = rootRequest.CreateSelfSigned(now.AddDays(-1), now.AddYears(1));

            using var serverKey = ECDsa.Create(ECCurve.NamedCurves.nistP384);
            var serverRequest = new CertificateRequest("CN=Test Data Server", serverKey, HashAlgorithmName.SHA384);
            serverRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            serverRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            using var serverPublic = serverRequest.Create(Root, now.AddDays(-1), now.AddDays(30), RandomNumberGenerator.GetBytes(8));
            DataServer = serverPublic.CopyWithPrivateKey(serverKey);
        }

        public X509Certificate2 Root { get; }

        public X509Certificate2 DataServer { get; }

        public void Dispose()
        {
            Root.Dispose();
            DataServer.Dispose();
        }
    }

    private static string Sha256Hex(byte[] content) =>
        Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    private void WriteFile(string name, byte[] content) =>
        File.WriteAllBytes(Path.Combine(_root, name), content);

    private static string DatasetEntry(string fileName, string? hashMrn = null)
    {
        var hashElement = hashMrn is null
            ? string.Empty
            : $"\n            <S100XC:resourceHash>{hashMrn}</S100XC:resourceHash>";

        return $"""
                    <S100XC:S100_DatasetDiscoveryMetadata>
                        <S100XC:fileName>{fileName}</S100XC:fileName>{hashElement}
                    </S100XC:S100_DatasetDiscoveryMetadata>
            """;
    }

    private void WriteCatalogue(string datasetEntries)
    {
        var xml = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <S100XC:S100_ExchangeCatalogue xmlns:S100XC="http://www.iho.int/s100/xc/5.0">
                <S100XC:identifier>
                    <S100XC:identifier>TEST</S100XC:identifier>
                    <S100XC:dateTime>2024-01-01</S100XC:dateTime>
                </S100XC:identifier>
                <S100XC:datasetDiscoveryMetadata>
            {datasetEntries}
                </S100XC:datasetDiscoveryMetadata>
            </S100XC:S100_ExchangeCatalogue>
            """;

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
