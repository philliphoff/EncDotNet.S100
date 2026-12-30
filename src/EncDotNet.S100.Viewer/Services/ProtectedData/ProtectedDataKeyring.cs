using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Secrets;

namespace EncDotNet.S100.Viewer.Services.ProtectedData;

/// <summary>
/// The systems SoundCharts opens data-protected datasets as (S-100 Edition 5.2.1
/// Part 15 §15-7.3), and the keys their permits give for an exchange set.
/// </summary>
/// <remarks>
/// Hardware IDs are kept in the platform's secret store; settings hold only a
/// reference to each. The <see cref="HardwareIdVariable"/> environment variable
/// can add one, as it does for <c>s100</c>. Permits come from the exchange set
/// and from <see cref="InstalledPermitStore"/>, and one is used only when it
/// chains to a Scheme Administrator that is on (§15-7.4.5). No hardware ID is
/// ever logged or shown.
/// </remarks>
internal sealed class ProtectedDataKeyring
{
    /// <summary>The environment variable that can hold a hardware ID.</summary>
    public const string HardwareIdVariable = "S100_HARDWARE_ID";

    private const string SecretPrefix = "part15.system.";

    private readonly ViewerSettings _settings;
    private readonly ISecretStore _secrets;
    private readonly SchemeAdministratorStore _schemeAdministrators;
    private readonly InstalledPermitStore? _permits;
    private readonly Func<string, string?> _environment;

    public ProtectedDataKeyring(
        ViewerSettings settings, ISecretStore secrets, SchemeAdministratorStore schemeAdministrators, InstalledPermitStore permits)
        : this(settings, secrets, schemeAdministrators, Environment.GetEnvironmentVariable, permits)
    {
    }

    internal ProtectedDataKeyring(
        ViewerSettings settings,
        ISecretStore secrets,
        SchemeAdministratorStore schemeAdministrators,
        Func<string, string?> environment,
        InstalledPermitStore? permits = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(schemeAdministrators);
        ArgumentNullException.ThrowIfNull(environment);
        _settings = settings;
        _secrets = secrets;
        _schemeAdministrators = schemeAdministrators;
        _environment = environment;
        _permits = permits;
    }

    /// <summary>Raised after a system is added, renamed or removed.</summary>
    public event EventHandler? Changed;

    /// <summary>The saved systems, oldest first.</summary>
    public IReadOnlyList<ProtectedSystemReference> Systems => _settings.ProtectedSystems;

    /// <summary>Whether this computer can keep a hardware ID safely.</summary>
    public bool CanStore => _secrets.IsAvailable;

    /// <summary>The secret store's name, such as "Windows Credential Manager".</summary>
    public string StoreName => _secrets.DisplayName;

    /// <summary>
    /// Whether <see cref="HardwareIdVariable"/> holds a hardware ID:
    /// <see langword="null"/> when it isn't set, <see langword="false"/> when its
    /// value isn't one.
    /// </summary>
    public bool? EnvironmentSystem => _environment(HardwareIdVariable) is { } value && !string.IsNullOrWhiteSpace(value)
        ? TryParse(value) is not null
        : null;

    /// <summary>The saved system with this hardware ID, or <see langword="null"/>. Reads the secret store, which can be slow.</summary>
    /// <param name="hardwareId">The hardware ID.</param>
    public async Task<ProtectedSystemReference?> FindAsync(HardwareId hardwareId)
    {
        ArgumentNullException.ThrowIfNull(hardwareId);
        ProtectedSystemReference[] systems = [.. _settings.ProtectedSystems];
        return await Task.Run(() => systems.FirstOrDefault(s =>
            SecretReference.NameOf(s.HardwareId) is { } secret && hardwareId.Equals(TryParse(_secrets.Read(secret))))).ConfigureAwait(true);
    }

    /// <summary>Saves a system's hardware ID in the secret store and lists the system in settings.</summary>
    /// <param name="hardwareId">The hardware ID.</param>
    /// <param name="name">What to call the system.</param>
    /// <param name="now">The time to record.</param>
    /// <param name="userPermit">The user permit made for it, if known.</param>
    /// <returns>The system's settings entry.</returns>
    /// <exception cref="SecretStoreException">The store refused it; nothing is saved.</exception>
    public ProtectedSystemReference Add(HardwareId hardwareId, string name, DateTimeOffset now, UserPermit? userPermit = null)
    {
        ArgumentNullException.ThrowIfNull(hardwareId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var id = Guid.NewGuid().ToString("N");
        var secret = SecretPrefix + id;
        _secrets.Write(secret, hardwareId.ToString());
        var system = new ProtectedSystemReference
        {
            Id = id,
            Name = name.Trim(),
            HardwareId = SecretReference.For(secret),
            UserPermit = userPermit?.ToString(),
            AddedAt = now,
        };
        _settings.ProtectedSystems.Add(system);
        Commit();
        return system;
    }

    /// <summary>Renames a system.</summary>
    /// <param name="id">The <see cref="ProtectedSystemReference.Id"/>.</param>
    /// <param name="name">The new name.</param>
    public void Rename(string id, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_settings.ProtectedSystems.FirstOrDefault(s => s.Id == id) is not { } system)
            return;
        system.Name = name.Trim();
        Commit();
    }

    /// <summary>Forgets a system and deletes its hardware ID.</summary>
    /// <param name="id">The <see cref="ProtectedSystemReference.Id"/>.</param>
    public void Remove(string id)
    {
        if (_settings.ProtectedSystems.FirstOrDefault(s => s.Id == id) is not { } system)
            return;
        DeleteSecret(system);
        _settings.ProtectedSystems.Remove(system);
        Commit();
    }

    /// <summary>Forgets every system and deletes its hardware ID, before all settings are reset.</summary>
    public void RemoveAll()
    {
        if (_settings.ProtectedSystems.Count == 0)
            return;
        foreach (var system in _settings.ProtectedSystems)
            DeleteSecret(system);
        _settings.ProtectedSystems.Clear();
        Commit();
    }

    /// <summary>
    /// The keys of an exchange set's protected datasets, from the permit it
    /// carries and those installed. Without a system or a permit that can be used, every protected
    /// dataset stays closed and <see cref="ProtectedDataKeys"/> says why.
    /// </summary>
    /// <param name="source">The exchange set's files as stored, rooted where its catalogue is.</param>
    /// <param name="catalogue">Its catalogue.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    public async Task<ProtectedDataKeys> ReadKeysAsync(
        IAssetSource source, ExchangeCatalogue catalogue, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(catalogue);

        // Read before leaving the UI thread; a secret store can be slow, so its reads come after.
        var references = _settings.ProtectedSystems.Select(s => (s.Name, Secret: SecretReference.NameOf(s.HardwareId), s.UserPermit)).ToArray();
        var anchors = new TrustAnchorOptions { TrustedRoots = _schemeAdministrators.TrustAnchors().TrustedRoots };
        var installed = _permits is null ? [] : await _permits.LoadAsync(cancellationToken).ConfigureAwait(true);
        return await Task.Run(async () =>
        {
            var systems = references
                .Select(r => (r.Name, HardwareId: TryParse(r.Secret is null ? null : _secrets.Read(r.Secret)), UserPermit: TryParseUserPermit(r.UserPermit)))
                .Append((Name: HardwareIdVariable, HardwareId: TryParse(_environment(HardwareIdVariable)), UserPermit: (UserPermit?)null))
                .Where(s => s.HardwareId is not null)
                .Select(s => (s.Name, System: new DataClientSystem(s.HardwareId!, s.UserPermit)))
                // An ID saved with its user permit comes before the same ID from the environment.
                .DistinctBy(s => s.System.HardwareId)
                .ToArray();
            var permit = await PermitSignatureVerifier.AuthenticateExchangeSetAsync(source, anchors, cancellationToken).ConfigureAwait(false);
            PermitFile?[] permits = [permit?.PermitFile, .. installed.Select(p => p.File)];
            return new ProtectedDataKeys(
                new PermitKeyProvider(new PermitStore(systems.Select(s => s.System), permits.OfType<PermitFile>()), catalogue),
                HasSystem: systems.Length > 0,
                PermitFailure: permit?.Failure)
            {
                Unusable = [.. installed.Where(p => p.Unverified is not null && p.Failure is not null)],
                Systems = [.. systems.Select(s => (s.Name, s.System.UserPermit?.ToString()))],
            };
        }, cancellationToken).ConfigureAwait(true);
    }

    private void DeleteSecret(ProtectedSystemReference system)
    {
        if (SecretReference.NameOf(system.HardwareId) is { } secret)
            _secrets.Delete(secret);
    }

    private void Commit()
    {
        _settings.Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static UserPermit? TryParseUserPermit(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        try
        {
            return UserPermit.Parse(text.Trim());
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static HardwareId? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        try
        {
            return HardwareId.Parse(text.Trim());
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

/// <summary>The keys of one exchange set's protected datasets.</summary>
/// <param name="Provider">Evaluates the permit and unwraps the cell keys.</param>
/// <param name="HasSystem">Whether SoundCharts has a hardware ID to open them with.</param>
/// <param name="PermitFailure">Why the set's own permit isn't used, or <see langword="null"/>.</param>
internal sealed record ProtectedDataKeys(PermitKeyProvider Provider, bool HasSystem, ProtectionFailure? PermitFailure)
{
    /// <summary>Installed permits that can't be used, to explain a dataset only they cover.</summary>
    public IReadOnlyList<InstalledPermit> Unusable { get; init; } = [];

    /// <summary>The systems' names and user permits, to say which one a permit was tried with.</summary>
    public IReadOnlyList<(string Name, string? UserPermit)> Systems { get; init; } = [];

    /// <summary>The permit a protected dataset is opened with, or <see langword="null"/> when none allows it.</summary>
    /// <param name="datasetPath">The dataset's path in the exchange set.</param>
    public StoredPermit? PermitFor(string datasetPath) =>
        Provider.Evaluate(datasetPath) is { IsAllowed: true } evaluation ? evaluation.StoredPermit : null;

    /// <summary>
    /// A sentence saying why a dataset stays closed. For a wrong key it names
    /// the system the permit was tried with, when that's certain.
    /// </summary>
    /// <param name="problem">The problem.</param>
    /// <param name="datasetPath">The dataset's path in the exchange set.</param>
    public string Describe(ProtectedDataProblem problem, string datasetPath)
    {
        if (problem == ProtectedDataProblem.WrongKey && PermitFor(datasetPath) is { } permit)
        {
            // As PermitStore picks them (§15-7.4.2): the system named, else those without a user permit.
            var addressee = permit.Header.UserPermit?.Trim();
            var tried = string.IsNullOrEmpty(addressee) ? [.. Systems]
                : Systems.Where(s => string.Equals(s.UserPermit, addressee, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (tried.Length == 0)
                tried = [.. Systems.Where(s => s.UserPermit is null)];
            if (tried.Length == 1)
                return string.Format(CultureInfo.CurrentCulture, Strings.ProtectedData_WrongKeyFormat, tried[0].Name);
        }

        return ProtectedDataProblems.Describe(problem);
    }

    /// <summary>
    /// Whether these keys may open a dataset that stayed closed with
    /// <paramref name="earlier"/> ones: a permit allows it now, or allows it
    /// with a key that hasn't been tried.
    /// </summary>
    /// <param name="earlier">The keys it stayed closed with.</param>
    /// <param name="problem">Why it did.</param>
    /// <param name="datasetPath">The dataset's path in the exchange set.</param>
    public bool MayOpen(ProtectedDataKeys earlier, ProtectedDataProblem problem, string datasetPath)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        if (problem == ProtectedDataProblem.DataCorrupt || WhyClosed(datasetPath) is not null)
            return false;
        if (earlier.WhyClosed(datasetPath) is not null)
            return true;
        var tried = earlier.Provider.GetCellKeys(datasetPath);
        return Provider.GetCellKeys(datasetPath).Any(k => !tried.Any(t => t.AsSpan().SequenceEqual(k)));
    }

    /// <summary>Why a protected dataset can't be opened, or <see langword="null"/> when a permit allows it.</summary>
    /// <param name="datasetPath">The dataset's path in the exchange set.</param>
    public ProtectedDataProblem? WhyClosed(string datasetPath)
    {
        if (Provider.Evaluate(datasetPath).Failure is not { } failure)
            return null;
        // Without a system no permit can help, so that comes first.
        if (!HasSystem)
            return ProtectedDataProblem.NoSystem;
        if (failure == ProtectionFailure.PermitMissing)
        {
            var name = datasetPath[(datasetPath.LastIndexOfAny(['/', '\\']) + 1)..];
            failure = Unusable.FirstOrDefault(p => p.Unverified!.TryGetPermit(name, out _))?.Failure ?? PermitFailure ?? failure;
        }

        return ProtectedDataProblems.From(failure);
    }
}
