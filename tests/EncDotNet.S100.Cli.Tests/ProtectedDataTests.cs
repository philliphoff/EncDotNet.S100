using System.IO.Compression;
using System.Text.Json;
using EncDotNet.S100.Cli.Commands;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Tiles;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines.Catalog;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// The options that open data-protected datasets (S-100 Edition 5.2.1 Part 15,
/// issue #518), against the synthetic sets in
/// <c>tests/datasets/ExchangeSets/Protected-*</c>.
/// </summary>
public sealed class ProtectedDataTests : IDisposable
{
    private const string Cell = "101ZZ00SPIT3.000";

    private readonly string _root = Directory.CreateTempSubdirectory("protected-data-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Set(string name)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var set = Path.Combine(folder.FullName, "tests", "datasets", "ExchangeSets", "Protected-" + name);
            if (File.Exists(Path.Combine(set, "CATALOG.XML")))
                return set;
        }

        Assert.Skip($"Protected-{name} exchange set not present.");
        return string.Empty;
    }

    private static string TestOnly(string set, string file) => Path.Combine(set, "TEST-ONLY", file);

    private static Options For(string set) => new()
    {
        HardwareIdFiles = [TestOnly(set, "hardware-id.txt")],
        TrustRoots = [TestOnly(set, "scheme-administrator.crt")],
    };

    private static TilesServeCommand.Settings TilesFor(string set) => new()
    {
        ExchangeSet = set,
        HardwareIdFiles = [TestOnly(set, "hardware-id.txt")],
        TrustRoots = [TestOnly(set, "scheme-administrator.crt")],
    };

    private string WriteFile(string name, string text)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static string ManufacturerKey(string set) =>
        File.ReadLines(TestOnly(set, "manufacturer.txt")).Single(l => l.StartsWith("M_KEY ", StringComparison.Ordinal))["M_KEY ".Length..];

    private static string? NoEnvironment(string name) => null;

    private static (IReadOnlyList<string> Loaded, IReadOnlyList<string> Warnings) Load(string path, IProtectedDataOptions options, Func<string, string?>? environment = null)
    {
        using var keys = ProtectedDataKeys.Load(options, environment ?? NoEnvironment);
        var warnings = new List<string>();
        var inputs = DatasetInputResolver.Resolve(path, [], null, null, warnings, out var resolution, keys: keys);
        using (resolution)
        {
            var catalog = FileDatasetCatalog.Build(inputs, new ProjNetCrsTransformFactory());
            warnings.AddRange(catalog.Warnings);
            return ([.. catalog.Datasets.Select(d => Path.GetFileName(d.Id.Value))], warnings);
        }
    }

    [Fact]
    public void Without_a_hardware_id_protected_datasets_are_skipped()
    {
        var (loaded, warnings) = Load(Set("Basic"), new Options());

        Assert.DoesNotContain(Cell, loaded);
        Assert.Contains(warnings, w => w.Contains(Cell, StringComparison.Ordinal) && w.Contains("SND2101", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_sets_own_permit_opens_its_datasets(bool zipped)
    {
        var set = Set("Basic");
        var path = set;
        if (zipped)
        {
            path = Path.Combine(_root, "set.zip");
            ZipFile.CreateFromDirectory(set, path);
        }

        var (loaded, warnings) = Load(path, For(set));

        Assert.Contains(Cell, loaded);
        Assert.Empty(warnings);
    }

    [Theory]
    [InlineData("")]
    [InlineData("PERMIT.XML")]
    public void A_separate_permit_opens_the_datasets(string file)
    {
        var set = Set("PermitOnly");

        var (loaded, warnings) = Load(set, For(set) with { Permits = [Path.Combine(TestOnly(set, "separate-permit"), file)] });

        Assert.Contains(Cell, loaded);
        Assert.Empty(warnings);
    }

    [Fact]
    public void A_user_permit_and_manufacturer_key_give_the_hardware_id()
    {
        var set = Set("Basic");
        var options = For(set) with
        {
            HardwareIdFiles = [],
            UserPermitFile = TestOnly(set, "user-permit.txt"),
            ManufacturerKeyFile = WriteFile("m-key.txt", ManufacturerKey(set) + "\n"),
        };

        Assert.Contains(Cell, Load(set, options).Loaded);
    }

    [Fact]
    public void The_environment_variable_holds_the_hardware_id_when_no_file_is_given()
    {
        var set = Set("Basic");
        var hardwareId = File.ReadAllText(TestOnly(set, "hardware-id.txt"));
        string? Environment(string name) => name == "S100_HARDWARE_ID" ? hardwareId : null;

        Assert.Contains(Cell, Load(set, For(set) with { HardwareIdFiles = [] }, Environment).Loaded);

        // A file wins, even one that holds something else.
        Assert.Contains(Cell, Load(set, For(set), _ => "not a hardware ID").Loaded);
    }

    [Fact]
    public void Each_refused_dataset_says_why()
    {
        var set = Set("Mixed");

        var (loaded, warnings) = Load(set, For(set));

        Assert.Equal(["101ZZ00MIXSW.000", Cell, "104ZZ00SPIT_STN.h5"], loaded.Order(StringComparer.Ordinal));
        void Refused(string file, string why) => Assert.Contains(
            warnings, w => w.Contains(file, StringComparison.Ordinal) && w.Contains(why, StringComparison.Ordinal));
        Refused("101ZZ00MIXSE.000", "SND2102: No dataset permit");
        Refused("101ZZ00MIXNW.000", "SND2106: ");
        Refused("101ZZ00MIXNE.000", "SND2105: ");
        Refused("102ZZ00SPIT.h5", "issued on");
    }

    [Fact]
    public void A_wrong_hardware_id_skips_the_dataset()
    {
        var set = Set("WrongHardwareId");

        var (loaded, warnings) = Load(set, For(set));

        Assert.Equal(["102ZZ00SPIT.h5"], loaded);
        Assert.Contains("SND2108: ", Assert.Single(warnings), StringComparison.Ordinal);
        Assert.Contains("hardware id", warnings[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void An_untrusted_permit_inside_the_set_opens_nothing()
    {
        var set = Set("UntrustedIssuer");

        var (loaded, warnings) = Load(set, For(set));

        Assert.DoesNotContain(Cell, loaded);
        Assert.Contains("SND2104: ", Assert.Single(warnings), StringComparison.Ordinal);
        Assert.Contains("--trust-root", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void A_permit_given_that_is_not_authentic_is_an_error()
    {
        var set = Set("PermitOnly");
        var folder = Directory.CreateDirectory(Path.Combine(_root, "permit")).FullName;
        foreach (var file in Directory.EnumerateFiles(TestOnly(set, "separate-permit")))
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        var options = For(set) with { Permits = [folder] };

        // The synthetic Scheme Administrator is trusted only when it's named.
        var untrusted = Assert.Throws<ProtectedDataException>(() => ProtectedDataKeys.Load(options with { TrustRoots = [] }, NoEnvironment));
        Assert.Contains("--trust-root", untrusted.Message, StringComparison.Ordinal);

        File.AppendAllText(Path.Combine(folder, "PERMIT.XML"), "\n");
        Assert.Throws<ProtectedDataException>(() => ProtectedDataKeys.Load(options, NoEnvironment));

        File.Delete(Path.Combine(folder, "PERMIT.SIGN"));
        var unsigned = Assert.Throws<ProtectedDataException>(() => ProtectedDataKeys.Load(options, NoEnvironment));
        Assert.Contains("signature", unsigned.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Error_messages_never_show_a_secret()
    {
        const string secret = "0123456789ABCDEF0123456789ABCDEX";
        var set = Set("Basic");
        var file = WriteFile("secret.txt", secret);
        Func<string, string?> environment = _ => secret;

        foreach (var (options, lookup) in new (Options, Func<string, string?>)[]
        {
            (new() { HardwareIdFiles = [file] }, NoEnvironment),
            (new() { UserPermitFile = file, ManufacturerKeyFile = file }, NoEnvironment),
            (new() { UserPermitFile = TestOnly(set, "user-permit.txt"), ManufacturerKeyFile = file }, NoEnvironment),
            (new(), environment),
        })
        {
            var error = Assert.Throws<ProtectedDataException>(() => ProtectedDataKeys.Load(options, lookup));
            Assert.DoesNotContain("0123456789", error.ToString(), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Options_that_do_not_belong_together_or_name_no_file_are_refused()
    {
        var file = WriteFile("file.txt", "x");
        void Refused(Options options, string part)
        {
            var result = ProtectedDataOptions.Validate(options, NoEnvironment);
            Assert.False(result.Successful);
            Assert.Contains(part, result.Message, StringComparison.Ordinal);
        }

        Assert.True(ProtectedDataOptions.Validate(new Options(), NoEnvironment).Successful);
        Assert.True(ProtectedDataOptions.Validate(new Options { Permits = [file] }, _ => "id").Successful);
        Refused(new() { Permits = [file] }, "--hardware-id-file");
        Refused(new() { UserPermitFile = file }, "--manufacturer-key-file");
        Refused(new() { ManufacturerKeyFile = file }, "--user-permit-file");
        Refused(new() { HardwareIdFiles = [file + ".missing"] }, "Hardware ID file not found");
        Refused(new() { HardwareIdFiles = [file], Permits = [file + ".missing"] }, "Permit not found");
        Refused(new() { TrustRoots = [file + ".missing"] }, "Trust root not found");
    }

    [Fact]
    public void Render_draws_a_protected_set()
    {
        var set = Set("Basic");
        var locked = Path.Combine(_root, "locked.png");
        var open = Path.Combine(_root, "open.png");
        string[] size = ["--width", "200", "--height", "200"];

        Assert.Equal(0, CliApp.Build().Run(["render", set, locked, .. size], TestContext.Current.CancellationToken));
        Assert.Equal(0, CliApp.Build().Run(
            ["render", set, open, .. size, "--hardware-id-file", TestOnly(set, "hardware-id.txt"), "--trust-root", TestOnly(set, "scheme-administrator.crt")],
            TestContext.Current.CancellationToken));

        Assert.NotEqual(File.ReadAllBytes(locked), File.ReadAllBytes(open));
    }

    [Fact]
    public void Render_says_so_when_a_wrong_hardware_id_opens_nothing()
    {
        var set = Set("WrongHardwareId");

        int exit = CliApp.Build().Run(
            ["render", set, Path.Combine(_root, "out.png"), "--only", "S101", "--hardware-id-file", TestOnly(set, "hardware-id.txt"), "--trust-root", TestOnly(set, "scheme-administrator.crt")],
            TestContext.Current.CancellationToken);

        Assert.Equal(2, exit);
        Assert.False(File.Exists(Path.Combine(_root, "out.png")));
    }

    [Fact]
    public void Validate_verifies_a_signature_over_the_unencrypted_dataset()
    {
        var set = Set("Basic");
        string Outcome(params string[] options)
        {
            var report = Path.Combine(_root, $"{options.Length}.json");
            CliApp.Build().Run(
                ["validate", set, "--format", "json", "-o", report, "--trust-root", TestOnly(set, "scheme-administrator.crt"), .. options],
                TestContext.Current.CancellationToken);
            using var json = JsonDocument.Parse(File.ReadAllText(report));
            return json.RootElement.GetProperty("files").EnumerateArray()
                .Single(f => f.GetProperty("fileName").GetString()!.EndsWith(Cell, StringComparison.Ordinal))
                .GetProperty("signatureOutcome").GetString()!;
        }

        Assert.Equal("Error", Outcome());
        Assert.Equal("Ok", Outcome("--hardware-id-file", TestOnly(set, "hardware-id.txt")));
    }

    [Theory]
    [InlineData("Mixed")]
    [InlineData("WrongHardwareId")]
    [InlineData("UntrustedIssuer")]
    public void Validate_reports_on_a_set_it_can_not_fully_open(string name)
    {
        var set = Set(name);
        var report = Path.Combine(_root, "report.json");

        int exit = CliApp.Build().Run(
            ["validate", set, "--format", "json", "-o", report, "--hardware-id-file", TestOnly(set, "hardware-id.txt"), "--trust-root", TestOnly(set, "scheme-administrator.crt")],
            TestContext.Current.CancellationToken);

        Assert.NotEqual(1, exit);
        using var json = JsonDocument.Parse(File.ReadAllText(report));
        Assert.True(json.RootElement.TryGetProperty("files", out _));
    }

    [Fact]
    public async Task An_mcp_session_opens_protected_sets_loaded_later()
    {
        var set = Set("Basic");
        using var factory = BundledDatasetProcessorFactory.Create();
        using var keys = ProtectedDataKeys.Load(For(set), NoEnvironment);
        using var catalog = new HeadlessMutableCatalog(new ProjNetCrsTransformFactory(), factory, keys);

        var outcome = await catalog.LoadAsync(set, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(2, outcome.Added.Count);

        var wrong = await catalog.LoadAsync(Set("WrongHardwareId"), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Single(wrong.Added);
        Assert.Contains(wrong.Problems!, w => w.Contains("hardware id", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Tiles_are_cached_apart_for_datasets_that_stayed_closed()
    {
        var set = Set("Basic");
        var closed = new TilesServeCommand.Settings { ExchangeSet = set };
        var open = TilesFor(set);

        Assert.Equal(0, TileRenderSession.TryOpen(closed, out var closedSession));
        Assert.Equal(0, TileRenderSession.TryOpen(open, out var openSession));
        using (closedSession)
        using (openSession)
        {
            Assert.Contains(openSession!.Paths, p => p.EndsWith(Cell, StringComparison.Ordinal));
            Assert.Empty(openSession.Skipped);
            Assert.Equal(TileRenderSession.Fingerprint(open), openSession.Fingerprint());

            // The environment variable could unlock them with the same settings.
            Assert.NotEqual(TileRenderSession.Fingerprint(closed), closedSession!.Fingerprint());
        }
    }

    [Fact]
    public void A_wrong_hardware_id_leaves_the_other_tiles_served()
    {
        Assert.Equal(0, TileRenderSession.TryOpen(TilesFor(Set("WrongHardwareId")), out var session));
        using (session)
        {
            Assert.Equal(["S-102"], session!.Specs);
            Assert.Equal(SkippedDatasetKind.Protected, Assert.Single(session.Skipped).Kind);
        }
    }

    [Fact]
    public void A_renewed_permit_changes_the_served_data()
    {
        var set = Set("PermitOnly");
        var folder = Directory.CreateDirectory(Path.Combine(_root, "permit")).FullName;
        foreach (var file in Directory.EnumerateFiles(TestOnly(set, "separate-permit")))
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        var settings = new TilesServeCommand.Settings
        {
            ExchangeSet = set,
            Permits = [folder],
            HardwareIdFiles = [TestOnly(set, "hardware-id.txt")],
        };
        var before = TileRenderSession.Fingerprint(settings);

        File.SetLastWriteTimeUtc(Path.Combine(folder, "PERMIT.XML"), DateTime.UtcNow.AddHours(1));

        Assert.NotEqual(before, TileRenderSession.Fingerprint(settings));
    }

    private sealed record Options : IProtectedDataOptions
    {
        public string[] Permits { get; init; } = [];

        public string[] HardwareIdFiles { get; init; } = [];

        public string? UserPermitFile { get; init; }

        public string? ManufacturerKeyFile { get; init; }

        public string[] TrustRoots { get; init; } = [];
    }
}
