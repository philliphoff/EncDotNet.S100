using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.ProtectedData;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Opening data-protected exchange sets (S-100 Edition 5.2.1 Part 15), from the
/// File menu and the Library, against the synthetic <c>Protected-*</c> sets.
/// </summary>
public sealed partial class ExchangeSetServiceProtectedTests : IDisposable
{
    private const string Coastal = "S-101/DATASET_FILES/101ZZ00SPIT3.000";
    private const string Plain = "S-102/DATASET_FILES/102ZZ00SPIT.h5";

    private readonly string _root = Directory.CreateTempSubdirectory("s100-protected-viewer-").FullName;
    private readonly ViewerSettings _settings;
    private readonly InMemorySecretStore _secrets = new();
    private readonly Dictionary<string, Exception?> _loads = new(StringComparer.Ordinal);
    private readonly DatasetsViewModel _datasets;
    private InstalledPermitStore? _permits;
    private SchemeAdministratorStore? _schemeAdministrators;
    private ProtectedDataKeyring? _keyring;
    private ProtectedDataGuide? _guide;
    private readonly EncDotNet.S100.Viewer.Services.Notifications.NotificationService _notifications = Notifications.TestNotifications.Create();

    public ExchangeSetServiceProtectedTests()
    {
        _settings = new ViewerSettings { SettingsFilePath = Path.Combine(_root, "settings.json") };
        _datasets = new DatasetsViewModel(new FakeDatasetLoaderService { LoadHook = ReadAsync });
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    [Fact]
    public async Task A_set_opens_with_its_own_permit_and_a_saved_system()
    {
        var folder = Set("Protected-Basic");
        using var service = Service(folder);

        var result = await service.OpenAsync(folder, cancellationToken: Ct);

        Assert.Equal((2, 0), (result.Loaded, result.SkippedUnsupported));
        Assert.Null(_loads[Coastal]);
        Assert.Null(_loads[Plain]);
        var entry = _datasets.Entries.Single(e => e.RelativePath == Coastal);
        Assert.True(entry.Source!.IsDecrypted(Coastal));
        // What reads plain files, such as the stored scenes and the cache warmer, has no key for it.
        Assert.Null(EncDotNet.S100.Viewer.Services.LazyLoading.PortrayalWarmLedger.CellKey(entry));
    }

    [Fact]
    public async Task Signatures_over_unencrypted_content_verify()
    {
        var folder = Set("Protected-Basic");
        using var service = Service(folder);

        await service.OpenAsync(folder, cancellationToken: Ct);

        var header = Assert.Single(_datasets.ExchangeSetHeaders);
        for (var i = 0; i < 500 && header.SignatureStatus is SignatureStatus.Unknown or SignatureStatus.Checking; i++)
            await Task.Delay(20, Ct);
        // The S-102 dataset in the set isn't signed.
        Assert.Equal(SignatureStatus.Mixed, header.SignatureStatus);

        var keys = await KeysAsync(folder);
        var results = await new ExchangeSetVerifier(new Part15SignatureContentResolver(keys.Provider)).VerifyAsync(
            FileSystemAssetSource.Create(folder), await CatalogueAsync(folder), new TrustAnchorOptions { TrustedRoots = [.. Roots(folder)] }, Ct);
        Assert.Equal(VerificationOutcome.Ok, Assert.Single(results.FileResults, r => r.FileName.EndsWith("101ZZ00SPIT3.000", StringComparison.Ordinal)).Outcome);
    }

    [Fact]
    public async Task An_installed_permit_opens_a_set_without_one()
    {
        var folder = Set("Protected-PermitOnly");
        using var service = Service(folder, permits: true);
        await InstallAsync(Set("Protected-Basic"), _permits!);

        var result = await service.OpenAsync(folder, cancellationToken: Ct);

        Assert.Equal(0, result.SkippedUnsupported);
        Assert.Null(_loads[Coastal]);
    }

    [Fact]
    public async Task Without_the_installed_permit_the_same_set_says_there_is_none()
    {
        var folder = Set("Protected-PermitOnly");
        using var service = Service(folder, permits: true);

        var result = await service.OpenAsync(folder, cancellationToken: Ct);

        Assert.Contains(ProtectedDataProblems.Describe(ProtectedDataProblem.PermitMissing), Assert.Single(result.SkipMessages), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_installed_permit_that_is_no_longer_trusted_is_not_used_and_is_the_reason_given()
    {
        var folder = Set("Protected-PermitOnly");
        using var service = Service(folder, permits: true);
        await InstallAsync(Set("Protected-Basic"), _permits!);
        _schemeAdministrators!.Remove(_schemeAdministrators.Entries.Single(a => !a.BuiltIn).Id);

        var result = await service.OpenAsync(folder, cancellationToken: Ct);

        Assert.DoesNotContain(_datasets.Entries, e => e.RelativePath == Coastal);
        Assert.Contains(ProtectedDataProblems.Describe(ProtectedDataProblem.PermitUntrusted), Assert.Single(result.SkipMessages), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData('/')]
    [InlineData('\\')]
    public async Task The_reason_is_the_same_with_either_path_separator(char separator)
    {
        var folder = Set("Protected-PermitOnly");
        using var service = Service(folder, permits: true);
        await InstallAsync(Set("Protected-Basic"), _permits!);
        _schemeAdministrators!.Remove(_schemeAdministrators.Entries.Single(a => !a.BuiltIn).Id);

        var keys = await _keyring!.ReadKeysAsync(FileSystemAssetSource.Create(folder), await CatalogueAsync(folder), Ct);

        Assert.Equal(ProtectedDataProblem.PermitUntrusted, keys.WhyClosed(Coastal.Replace('/', separator)));
    }

    private static async Task InstallAsync(string set, InstalledPermitStore permits)
    {
        var now = DateTimeOffset.UtcNow;
        var candidate = await permits.ReadAsync(Path.Combine(set, "PERMIT.XML"), Path.Combine(set, "PERMIT.SIGN"), now, Ct);
        permits.Add(candidate, "Test", now);
    }

    [Fact]
    public async Task Without_a_system_the_rest_of_the_set_opens()
    {
        var folder = Set("Protected-Basic");
        using var service = Service(folder, addSystem: false);

        var result = await service.OpenAsync(folder, cancellationToken: Ct);

        Assert.Equal(Plain, Assert.Single(_datasets.Entries).RelativePath);
        Assert.Equal((1, 1), (result.Loaded, result.SkippedUnsupported));
        Assert.Contains(ProtectedDataProblems.Describe(ProtectedDataProblem.NoSystem), Assert.Single(result.SkipMessages), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_environment_variable_supplies_a_system()
    {
        var folder = Set("Protected-Basic");
        var hardwareId = HardwareIdText(folder);
        using var service = Service(folder, addSystem: false, environment: name =>
            name == ProtectedDataKeyring.HardwareIdVariable ? hardwareId : null);

        var result = await service.OpenAsync(folder, cancellationToken: Ct);

        Assert.Equal(2, result.Loaded);
    }

    [Fact]
    public async Task An_untrusted_permit_is_not_used()
    {
        var folder = Set("Protected-UntrustedIssuer");
        using var service = Service(folder);

        var result = await service.OpenAsync(folder, cancellationToken: Ct);

        Assert.Equal(1, result.Loaded);
        Assert.Contains(ProtectedDataProblems.Describe(ProtectedDataProblem.PermitUntrusted), Assert.Single(result.SkipMessages), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_wrong_system_id_leaves_the_dataset_out_and_says_so()
    {
        var folder = Set("Protected-WrongHardwareId");
        using var service = Service(folder);

        var result = await service.OpenAsync(folder, cancellationToken: Ct);

        Assert.IsType<DatasetDecryptionException>(_loads[Coastal]);
        Assert.Equal((1, 1), (result.Loaded, result.SkippedUnsupported));
        Assert.Equal(Plain, Assert.Single(_datasets.Entries).RelativePath);
        var message = Assert.Single(result.SkipMessages);
        Assert.Contains(string.Format(Strings.ProtectedData_WrongKeyFormat, "Test"), message, StringComparison.Ordinal);
        Assert.DoesNotContain(HardwareIdText(folder), message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, Assert.Single(_datasets.ExchangeSetHeaders).LoadedCount);
    }

    [Fact]
    public async Task Each_reason_is_reported_once()
    {
        var folder = Set("Protected-Mixed");
        using var service = Service(folder);

        var result = await service.OpenAsync(folder, cancellationToken: Ct);

        Assert.Equal(
            ["101ZZ00MIXSW.000", "101ZZ00SPIT3.000", "104ZZ00SPIT_STN.h5"],
            _datasets.Entries.Select(e => Path.GetFileName(e.RelativePath!)).Order(StringComparer.Ordinal));
        Assert.Equal(4, result.SkippedUnsupported);
        Assert.Equal(3, result.SkipMessages.Count);
        foreach (var reason in new[] { ProtectedDataProblems.Describe(ProtectedDataProblem.PermitMissing), ProtectedDataProblems.Describe(ProtectedDataProblem.PermitNotApplicable), ProtectedDataProblems.Describe(ProtectedDataProblem.PermitExpired) })
            Assert.Single(result.SkipMessages, m => m.Contains(reason, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("S100_ROOT/")]
    public async Task The_Library_opens_a_protected_dataset(string setFolder)
    {
        var folder = Set("Protected-Basic");
        var root = folder;
        if (setFolder.Length > 0)
        {
            root = Path.Combine(_root, "nested");
            CopyDirectory(folder, Path.Combine(root, setFolder));
        }

        using var service = Service(folder);
        var item = new ExchangeSetSubsetItem(setFolder + Coastal, [], "S-101", "Spit");

        var entry = Assert.Single(await service.OpenSubsetAsync(
            new ExchangeSetSubsetRequest(root, setFolder + "CATALOG.XML", [item]), defer: false, Ct));

        Assert.Null(Assert.Single(_loads).Value);
        Assert.True(entry.Source!.IsDecrypted(entry.RelativePath!));
    }

    [Fact]
    public void A_hardware_id_is_kept_in_the_secret_store_and_not_in_settings()
    {
        var folder = Set("Protected-Basic");
        var hardwareId = HardwareIdText(folder);
        var keyring = Keyring(folder, _ => null);

        var system = keyring.Add(HardwareId.Parse(hardwareId), " Bridge ", DateTimeOffset.UnixEpoch);

        Assert.Equal("Bridge", system.Name);
        var secret = SecretReference.NameOf(system.HardwareId);
        Assert.Equal(hardwareId, _secrets.Read(secret!), ignoreCase: true);
        Assert.DoesNotContain(hardwareId, File.ReadAllText(_settings.SettingsFilePath!), StringComparison.OrdinalIgnoreCase);

        keyring.Remove(system.Id);

        Assert.Null(_secrets.Read(secret!));
        Assert.Empty(_settings.ProtectedSystems);
    }

    [Fact]
    public void Every_library_failure_has_its_own_message()
    {
        var messages = Enum.GetValues<ProtectionFailure>()
            .Select(f => ProtectedDataProblems.Describe(ProtectedDataProblems.From(f)))
            .ToArray();

        Assert.All(messages, m => Assert.False(string.IsNullOrWhiteSpace(m)));
        Assert.Equal(messages.Length, messages.Distinct().Count());
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Set(string name) => LibraryTestContext.Datasets("ExchangeSets", name);

    private static string TestOnly(string folder, string file) => Path.Combine(folder, "TEST-ONLY", file);

    private static string HardwareIdText(string folder) => File.ReadAllText(TestOnly(folder, "hardware-id.txt")).Trim();

    private static IReadOnlyList<System.Security.Cryptography.X509Certificates.X509Certificate2> Roots(string folder) =>
        [.. SchemeAdministratorRoots.LoadFile(TestOnly(folder, "scheme-administrator.crt"))];

    private SchemeAdministratorStore SchemeAdministrators(string folder)
    {
        var store = new SchemeAdministratorStore(_settings);
        // The set's own test root, except where the set is about not trusting it.
        if (!folder.EndsWith("UntrustedIssuer", StringComparison.Ordinal))
            store.Add(Roots(folder), "Test SA", DateTimeOffset.UnixEpoch);
        return store;
    }

    private ProtectedDataKeyring Keyring(string folder, Func<string, string?> environment) =>
        new(_settings, _secrets, SchemeAdministrators(folder), environment);

    private ExchangeSetService Service(string folder, bool addSystem = true, Func<string, string?>? environment = null, bool permits = false, DateTimeOffset? now = null)
    {
        var schemeAdministrators = _schemeAdministrators = SchemeAdministrators(folder);
        if (permits)
            _permits = new InstalledPermitStore(_settings, schemeAdministrators, Path.Combine(_root, "permits"));
        var keyring = _keyring = new ProtectedDataKeyring(_settings, _secrets, schemeAdministrators, environment ?? (_ => null), _permits);
        if (addSystem)
            keyring.Add(HardwareId.Parse(HardwareIdText(folder)), "Test", DateTimeOffset.UnixEpoch);
        return new ExchangeSetService(_datasets, _notifications,
            lazyCoordinator: null, metadataReader: null, s57CatalogCache: null, schemeAdministrators: schemeAdministrators, protectedData: keyring,
            permits: _permits, guide: _guide, time: now is { } time ? new Microsoft.Extensions.Time.Testing.FakeTimeProvider(time) : null);
    }

    private static async Task<ExchangeCatalogue> CatalogueAsync(string folder)
    {
        using var set = await ExchangeSet.OpenAsync(FileSystemAssetSource.Create(folder), "CATALOG.XML", Ct);
        return set.Catalogue;
    }

    private async Task<ProtectedDataKeys> KeysAsync(string folder)
    {
        var id = HardwareIdText(folder);
        return await Keyring(folder, _ => id).ReadKeysAsync(FileSystemAssetSource.Create(folder), await CatalogueAsync(folder), Ct);
    }

    /// <summary>Reads the dataset as the loader does, which never throws.</summary>
    private async Task ReadAsync(DatasetEntry entry, CancellationToken cancellationToken)
    {
        // The Library's datasets have the operating system's separators.
        var path = entry.RelativePath!.Replace('\\', '/');
        try
        {
            await using var stream = await entry.Source!.OpenAsync(entry.RelativePath!, cancellationToken);
            _loads[path] = null;
        }
        catch (Exception ex)
        {
            _loads[path] = ex;
        }
    }

    private static void CopyDirectory(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
